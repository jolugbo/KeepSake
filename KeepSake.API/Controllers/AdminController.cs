using System.Security.Claims;
using KeepSake.API.Services;
using KeepSake.Domain;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace KeepSake.API.Controllers;

[ApiController]
[Route("api/v1/admin")]
[Authorize(Roles = "SuperAdmin,Admin")]
public sealed class AdminController(
    KeepSakeDbContext db,
    UserManager<ApplicationUser> users,
    RoleManager<IdentityRole> roles,
    IEmailNotificationService email) : ControllerBase
{
    public sealed record RoleRequest(string Role);
    public sealed record EventRequest(string Name, string? Description, DateTime EventDate,
        DateTime? ContentDeadline, DateTime? ProofDeadline, EventStatus Status = EventStatus.Draft);
    public sealed record ProductRequest(string Name, string? Description, decimal BasePrice, bool IsActive);
    public sealed record PriceRuleRequest(string Name, string Parameter, decimal PriceAdjustment, bool IsActive);
    public sealed record SiteSettingsRequest(string Template, string Theme);

    [HttpGet("dashboard")]
    public async Task<IActionResult> Dashboard(CancellationToken cancellationToken)
    {
        var successfulPayments = await db.Payments.AsNoTracking()
            .Where(x => x.Status == PaymentStatus.Successful)
            .SumAsync(x => (decimal?)x.Amount, cancellationToken) ?? 0;
        var result = new
        {
            recordedRevenue = successfulPayments,
            totalUsers = await users.Users.CountAsync(cancellationToken),
            totalOrders = await db.Orders.CountAsync(cancellationToken),
            completedOrders = await db.Orders.CountAsync(x => x.Status == OrderStatus.Completed, cancellationToken),
            pendingOrders = await db.Orders.CountAsync(
                x => x.Status == OrderStatus.PendingDeposit || x.Status == OrderStatus.DepositPaid || x.Status == OrderStatus.BalancePending,
                cancellationToken),
            cancelledOrders = await db.Orders.CountAsync(x => x.Status == OrderStatus.Cancelled, cancellationToken),
            activeEvents = await db.Events.CountAsync(x => x.Status == EventStatus.Published, cancellationToken),
            recentOrders = await db.Orders.AsNoTracking().OrderByDescending(x => x.CreatedAt).Take(6)
                .Select(x => new { x.Id, x.OrderNumber, x.Status, x.TotalAmount, x.CreatedAt, x.CustomerId })
                .ToListAsync(cancellationToken),
            emailNotificationsConfigured = email.IsConfigured
        };
        return Ok(result);
    }

    [HttpGet("orders")]
    public async Task<IActionResult> GetOrders(
        [FromQuery] string? search,
        [FromQuery] OrderStatus? status,
        [FromQuery] DateTime? from,
        [FromQuery] DateTime? to,
        CancellationToken cancellationToken)
    {
        var query = db.Orders.AsNoTracking().Include(x => x.Items).Include(x => x.Payments).AsQueryable();
        if (status.HasValue) query = query.Where(x => x.Status == status);
        if (from.HasValue) query = query.Where(x => x.CreatedAt >= from.Value);
        if (to.HasValue) query = query.Where(x => x.CreatedAt < to.Value.Date.AddDays(1));
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            query = query.Where(x => x.OrderNumber.Contains(term) || x.CustomerId.Contains(term) ||
                x.CustomerName.Contains(term) || x.CustomerEmail.Contains(term));
        }

        var orders = await query.OrderByDescending(x => x.CreatedAt).Take(500).ToListAsync(cancellationToken);
        return Ok(orders.Select(order => new
        {
            order.Id,
            order.OrderNumber,
            order.CustomerId,
            customerName = order.CustomerName,
            customerEmail = order.CustomerEmail,
            order.CustomerPhone,
            order.EventName,
            order.EventDate,
            order.DeliveryAddress,
            order.DeliveryCity,
            order.DeliveryState,
            order.DeliveryPostalCode,
            order.DeliveryCountry,
            order.EventId,
            order.Status,
            order.Subtotal,
            order.DiscountAmount,
            order.TotalAmount,
            order.DepositAmount,
            order.BalanceAmount,
            order.GuestOrder,
            order.CreatedAt,
            items = order.Items.Select(item => new
            {
                item.Id,
                item.ProductName,
                item.Quantity,
                item.UnitPrice,
                item.LineTotal,
                options = item.OptionsJson
            }),
            payments = order.Payments.Select(payment => new
            {
                payment.Id,
                payment.Reference,
                payment.Amount,
                payment.Currency,
                payment.Status,
                payment.Purpose,
                payment.CreatedAt
            })
        }));
    }

    [HttpGet("events")]
    public async Task<IActionResult> GetEvents([FromQuery] string? search, CancellationToken cancellationToken)
    {
        var query = db.Events.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(search))
            query = query.Where(x => x.Name.Contains(search.Trim()) || x.GuestCode.Contains(search.Trim()));
        var events = await query.OrderByDescending(x => x.EventDate).Take(500).ToListAsync(cancellationToken);
        var ownerIds = events.Select(x => x.OwnerId).Distinct().ToArray();
        var ownerLookup = await users.Users.AsNoTracking().Where(x => ownerIds.Contains(x.Id))
            .Select(x => new { x.Id, x.FullName, x.Email })
            .ToDictionaryAsync(x => x.Id, cancellationToken);
        var eventIds = events.Select(x => x.Id).ToArray();
        var orderCounts = await db.Orders.AsNoTracking().Where(x => x.EventId.HasValue && eventIds.Contains(x.EventId.Value))
            .GroupBy(x => x.EventId!.Value).Select(x => new { EventId = x.Key, Count = x.Count() })
            .ToDictionaryAsync(x => x.EventId, x => x.Count, cancellationToken);
        var photoCounts = await db.Photos.AsNoTracking().Where(x => eventIds.Contains(x.EventId))
            .GroupBy(x => x.EventId).Select(x => new { EventId = x.Key, Count = x.Count() })
            .ToDictionaryAsync(x => x.EventId, x => x.Count, cancellationToken);
        return Ok(events.Select(item => new
        {
            item.Id,
            item.Name,
            item.Description,
            item.EventDate,
            item.ContentDeadline,
            item.ProofDeadline,
            item.Status,
            item.OwnerId,
            ownerName = ownerLookup.TryGetValue(item.OwnerId, out var owner) ? owner.FullName : "Unknown owner",
            ownerEmail = ownerLookup.TryGetValue(item.OwnerId, out owner) ? owner.Email : null,
            item.GuestCode,
            orderCount = orderCounts.GetValueOrDefault(item.Id),
            photoCount = photoCounts.GetValueOrDefault(item.Id)
        }));
    }

    [HttpPost("events")]
    public async Task<IActionResult> CreateEvent(EventRequest request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.Name)) return BadRequest("Event name is required.");
        var item = new Event
        {
            Name = request.Name.Trim(),
            Description = request.Description?.Trim(),
            EventDate = AsUtc(request.EventDate),
            ContentDeadline = request.ContentDeadline.HasValue ? AsUtc(request.ContentDeadline.Value) : null,
            ProofDeadline = request.ProofDeadline.HasValue ? AsUtc(request.ProofDeadline.Value) : null,
            Status = request.Status,
            OwnerId = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? ""
        };
        db.Events.Add(item);
        await db.SaveChangesAsync(cancellationToken);
        return Created($"/api/v1/admin/events/{item.Id}", item);
    }

    [HttpPut("events/{id:guid}")]
    public async Task<IActionResult> UpdateEvent(Guid id, EventRequest request, CancellationToken cancellationToken)
    {
        var item = await db.Events.FindAsync([id], cancellationToken);
        if (item is null) return NotFound();
        if (string.IsNullOrWhiteSpace(request.Name)) return BadRequest("Event name is required.");
        item.Name = request.Name.Trim();
        item.Description = request.Description?.Trim();
        item.EventDate = AsUtc(request.EventDate);
        item.ContentDeadline = request.ContentDeadline.HasValue ? AsUtc(request.ContentDeadline.Value) : null;
        item.ProofDeadline = request.ProofDeadline.HasValue ? AsUtc(request.ProofDeadline.Value) : null;
        item.Status = request.Status;
        item.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(cancellationToken);
        return Ok(item);
    }

    [HttpGet("users")]
    public async Task<IActionResult> GetUsers([FromQuery] string? search, CancellationToken cancellationToken)
    {
        var query = users.Users.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            query = query.Where(x => (x.FullName ?? "").Contains(term) || (x.Email ?? "").Contains(term));
        }
        var rows = await query.OrderBy(x => x.FullName).Take(500)
            .Select(x => new { x.Id, x.FullName, x.Email })
            .ToListAsync(cancellationToken);
        var result = new List<object>(rows.Count);
        foreach (var user in rows)
            result.Add(new { user.Id, user.FullName, user.Email, roles = await users.GetRolesAsync(new ApplicationUser { Id = user.Id }) });
        return Ok(result);
    }

    [HttpPost("users/{userId}/roles")]
    public async Task<IActionResult> SetRole(string userId, RoleRequest request)
    {
        if (request.Role is not ("SuperAdmin" or "Admin" or "Owner" or "Designer" or "Guest"))
            return BadRequest("Unknown role.");
        var actorIsSuperAdmin = User.IsInRole("SuperAdmin");
        if (!actorIsSuperAdmin && (request.Role is "SuperAdmin" or "Admin"))
            return Forbid();
        if (!actorIsSuperAdmin && userId == User.FindFirstValue(ClaimTypes.NameIdentifier))
            return BadRequest("Admins cannot change their own role.");
        var user = await users.FindByIdAsync(userId);
        if (user is null) return NotFound();
        if (!await roles.RoleExistsAsync(request.Role)) return BadRequest("The requested role has not been configured.");

        var existingRoles = await users.GetRolesAsync(user);
        var removeResult = await users.RemoveFromRolesAsync(user, existingRoles);
        if (!removeResult.Succeeded) return BadRequest(removeResult.Errors.Select(x => x.Description));
        var addResult = await users.AddToRoleAsync(user, request.Role);
        if (!addResult.Succeeded) return BadRequest(addResult.Errors.Select(x => x.Description));
        return Ok(new { userId, role = request.Role });
    }

    [HttpGet("pricing")]
    public async Task<IActionResult> GetPricing(CancellationToken cancellationToken) =>
        Ok(await db.Products.AsNoTracking().OrderBy(x => x.Type).Select(product => new
        {
            product.Id,
            product.Type,
            product.Name,
            product.Description,
            product.IsActive,
            product.BasePrice,
            product.CreatedAt,
            product.UpdatedAt,
            priceRules = product.PriceRules.OrderBy(rule => rule.Name).Select(rule => new
            {
                rule.Id,
                rule.ProductId,
                rule.Name,
                rule.Parameter,
                rule.PriceAdjustment,
                rule.IsActive,
                rule.CreatedAt,
                rule.UpdatedAt
            }).ToList()
        }).ToListAsync(cancellationToken));

    [HttpPut("pricing/{id:guid}")]
    public async Task<IActionResult> UpdateProduct(Guid id, ProductRequest request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.Name)) return BadRequest("Product name is required.");
        if (request.BasePrice < 0) return BadRequest("Base price cannot be negative.");
        var product = await db.Products.FindAsync([id], cancellationToken);
        if (product is null) return NotFound();
        product.Name = request.Name.Trim();
        product.Description = request.Description?.Trim();
        product.BasePrice = request.BasePrice;
        product.IsActive = request.IsActive;
        product.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(cancellationToken);
        return Ok(product);
    }

    [HttpPost("pricing/{productId:guid}/rules")]
    public async Task<IActionResult> AddPriceRule(Guid productId, PriceRuleRequest request, CancellationToken cancellationToken)
    {
        if (!await db.Products.AnyAsync(x => x.Id == productId, cancellationToken)) return NotFound("Product not found.");
        if (string.IsNullOrWhiteSpace(request.Name) || string.IsNullOrWhiteSpace(request.Parameter))
            return BadRequest("Rule name and parameter are required.");
        var rule = new PriceRule
        {
            ProductId = productId,
            Name = request.Name.Trim(),
            Parameter = request.Parameter.Trim(),
            PriceAdjustment = request.PriceAdjustment,
            IsActive = request.IsActive
        };
        db.PriceRules.Add(rule);
        await db.SaveChangesAsync(cancellationToken);
        return Ok(rule);
    }

    [HttpPut("pricing/{productId:guid}/rules/{ruleId:guid}")]
    public async Task<IActionResult> UpdatePriceRule(Guid productId, Guid ruleId, PriceRuleRequest request, CancellationToken cancellationToken)
    {
        var rule = await db.PriceRules.FirstOrDefaultAsync(x => x.Id == ruleId && x.ProductId == productId, cancellationToken);
        if (rule is null) return NotFound();
        if (string.IsNullOrWhiteSpace(request.Name) || string.IsNullOrWhiteSpace(request.Parameter))
            return BadRequest("Rule name and parameter are required.");
        rule.Name = request.Name.Trim();
        rule.Parameter = request.Parameter.Trim();
        rule.PriceAdjustment = request.PriceAdjustment;
        rule.IsActive = request.IsActive;
        rule.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(cancellationToken);
        return Ok(rule);
    }

    [HttpGet("reports")]
    public async Task<IActionResult> Reports([FromQuery] DateTime? from, [FromQuery] DateTime? to, CancellationToken cancellationToken)
    {
        var start = from.HasValue ? AsUtc(from.Value) : DateTime.UtcNow.Date.AddMonths(-11);
        var endExclusive = to.HasValue ? AsUtc(to.Value.Date.AddDays(1)) : DateTime.UtcNow.Date.AddDays(1);
        if (endExclusive <= start) return BadRequest("The report end date must be after the start date.");

        var orders = db.Orders.AsNoTracking().Where(x => x.CreatedAt >= start && x.CreatedAt < endExclusive);
        var payments = db.Payments.AsNoTracking().Where(x => x.CreatedAt >= start && x.CreatedAt < endExclusive);
        var statusCounts = await orders.GroupBy(x => x.Status)
            .Select(x => new { status = x.Key.ToString(), count = x.Count() })
            .ToListAsync(cancellationToken);
        var monthly = await payments.Where(x => x.Status == PaymentStatus.Successful)
            .GroupBy(x => new { x.CreatedAt.Year, x.CreatedAt.Month })
            .Select(x => new { x.Key.Year, x.Key.Month, recordedRevenue = x.Sum(p => p.Amount), paymentCount = x.Count() })
            .OrderBy(x => x.Year).ThenBy(x => x.Month).ToListAsync(cancellationToken);
        var productCounts = await db.OrderItems.AsNoTracking()
            .Where(item => item.CreatedAt >= start && item.CreatedAt < endExclusive)
            .GroupBy(item => item.ProductName)
            .Select(x => new { product = x.Key, quantity = x.Sum(item => item.Quantity), orderLineCount = x.Count() })
            .OrderByDescending(x => x.quantity).ToListAsync(cancellationToken);

        return Ok(new
        {
            from = start,
            to = endExclusive.AddDays(-1),
            recordedRevenue = await payments.Where(x => x.Status == PaymentStatus.Successful)
                .SumAsync(x => (decimal?)x.Amount, cancellationToken) ?? 0,
            orderCount = await orders.CountAsync(cancellationToken),
            statuses = statusCounts,
            monthlyRecordedRevenue = monthly,
            products = productCounts,
            revenueNote = "Revenue is based on successful payment records in KeepSake and is not independently reconciled against Paystack."
        });
    }

    [HttpGet("notifications/status")]
    public IActionResult NotificationStatus() =>
        Ok(new { configured = email.IsConfigured, provider = "SMTP", message = email.IsConfigured
            ? "SMTP is configured."
            : "Email delivery is disabled until SMTP settings are supplied." });

    [HttpGet("site-settings")]
    public async Task<IActionResult> GetSiteSettings(CancellationToken cancellationToken)
    {
        var settings = await db.SiteSettings.AsNoTracking().ToDictionaryAsync(x => x.Key, x => x.Value, cancellationToken);
        return Ok(new
        {
            template = settings.GetValueOrDefault("landing.template", "editorial"),
            theme = settings.GetValueOrDefault("landing.theme", "light")
        });
    }

    [HttpPut("site-settings")]
    public async Task<IActionResult> UpdateSiteSettings(SiteSettingsRequest request, CancellationToken cancellationToken)
    {
        if (request.Template is not ("editorial" or "gallery" or "journal"))
            return BadRequest("Choose a supported landing page template.");
        if (request.Theme is not ("light" or "dark" or "terracotta"))
            return BadRequest("Choose a supported landing page theme.");

        var values = new Dictionary<string, string>
        {
            ["landing.template"] = request.Template,
            ["landing.theme"] = request.Theme
        };
        var existing = await db.SiteSettings.Where(x => values.Keys.Contains(x.Key)).ToDictionaryAsync(x => x.Key, cancellationToken);
        foreach (var (key, value) in values)
        {
            if (existing.TryGetValue(key, out var setting))
            {
                setting.Value = value;
                setting.UpdatedAt = DateTime.UtcNow;
            }
            else
            {
                db.SiteSettings.Add(new SiteSetting { Key = key, Value = value });
            }
        }

        await db.SaveChangesAsync(cancellationToken);
        return Ok(new { template = request.Template, theme = request.Theme });
    }

    private static DateTime AsUtc(DateTime value) =>
        value.Kind == DateTimeKind.Utc ? value : value.Kind == DateTimeKind.Local
            ? value.ToUniversalTime()
            : DateTime.SpecifyKind(value, DateTimeKind.Utc);
}
