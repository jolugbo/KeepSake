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
    SmtpEmailSender smtp,
    NotificationService notifications,
    LocalPhotoStorage storage,
    CustomerAccounts accounts,
    IConfiguration configuration) : ControllerBase
{
    public sealed record RoleRequest(string Role);
    public sealed record CreateUserRequest(string? FullName, string? Email, string? Role);
    public sealed record EventRequest(string Name, string? Description, DateTime EventDate,
        DateTime? ContentDeadline, DateTime? ProofDeadline, EventStatus Status = EventStatus.Draft,
        decimal? GuestDiscountPercent = null, string? OwnerEmail = null, Guid? OrderId = null);
    public sealed record ProductOptionRequest(string? Key, string Name, int? PageCount, decimal RegularPrice, decimal? LaunchPrice);
    public sealed record ProductRequest(
        ProductType Type,
        string Name,
        string? KindName,
        string? Description,
        string? Specification,
        bool IsActive,
        int MinimumQuantity,
        int MaximumQuantity,
        List<ProductOptionRequest>? Options);
    public sealed record NotificationSettingsRequest(string? BusinessEmail);
    public sealed record TestEmailRequest(string Recipient);
    public sealed record PriceRuleRequest(string Name, string Parameter, decimal PriceAdjustment, bool IsActive);
    public sealed record SiteSettingsRequest(
        string Template,
        string Theme,
        string? LaunchStartDate = null,
        string? LaunchEndDate = null,
        decimal? DefaultGuestDiscountPercent = null);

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
            activeOrders = await db.Orders.CountAsync(
                x => x.Status != OrderStatus.WaitingForDeposit && x.Status != OrderStatus.Completed && x.Status != OrderStatus.Cancelled,
                cancellationToken),
            cancelledOrders = await db.Orders.CountAsync(x => x.Status == OrderStatus.Cancelled, cancellationToken),
            activeEvents = await db.Events.CountAsync(x => x.Status == EventStatus.Published, cancellationToken),
            emailNotificationsConfigured = smtp.IsConfigured
        };
        return Ok(result);
    }

    /// <summary>The first screen: what the team has to do now, oldest first, and how many orders wait for someone else.</summary>
    [HttpGet("worklist")]
    public async Task<IActionResult> Worklist(CancellationToken cancellationToken)
    {
        var orders = await OrdersController.WithDetails(db.Orders.AsNoTracking())
            .Where(x => x.Status != OrderStatus.WaitingForDeposit && x.Status != OrderStatus.Completed && x.Status != OrderStatus.Cancelled)
            .OrderBy(x => x.UpdatedAt ?? x.CreatedAt).ToListAsync(cancellationToken);
        var ids = orders.Select(order => order.Id).ToArray();
        var books = await db.TravelBooks.AsNoTracking().Where(book => ids.Contains(book.OrderId)).ToDictionaryAsync(book => book.OrderId, cancellationToken);
        object[] List(Func<Order, bool> filter) => orders.Where(filter).Select(order => OrderViews.ForAdmin(order, books.GetValueOrDefault(order.Id))).ToArray();
        int Count(params OrderStatus[] statuses) => orders.Count(order => statuses.Contains(order.Status));
        return Ok(new
        {
            needsDesigner = List(x => x.Status is OrderStatus.InDesign or OrderStatus.ProofReview && x.DesignerId is null && OrderFlow.HasDesigner(x)),
            balanceToRequest = List(x => x.Status == OrderStatus.BalanceDue && x.DeliveryCost is null),
            readyToPrint = List(x => x.Status == OrderStatus.ReadyToPrint),
            toSend = List(x => x.Status == OrderStatus.Printing),
            sent = List(x => x.Status == OrderStatus.Sent),
            waiting = new
            {
                deposit = await db.Orders.CountAsync(x => x.Status == OrderStatus.WaitingForDeposit, cancellationToken),
                content = Count(OrderStatus.WaitingForContent),
                design = orders.Count(x => x.Status == OrderStatus.InDesign && (x.DesignerId is not null || !OrderFlow.HasDesigner(x))),
                proof = Count(OrderStatus.ProofReview),
                balance = orders.Count(x => x.Status == OrderStatus.BalanceDue && x.DeliveryCost is not null)
            },
            enquiries = await db.Enquiries.AsNoTracking().Where(x => x.AnsweredAt == null).OrderBy(x => x.CreatedAt).Take(100)
                .Select(x => new { x.Id, kind = x.Kind.ToString(), x.Name, x.Email, x.Phone, x.ProductName, x.Quantity, x.Message, x.CreatedAt }).ToListAsync(cancellationToken)
        });
    }

    [HttpPost("enquiries/{id:guid}/answered")]
    public async Task<IActionResult> AnswerEnquiry(Guid id, CancellationToken cancellationToken)
    {
        var enquiry = await db.Enquiries.FindAsync([id], cancellationToken);
        if (enquiry is null) return NotFound();
        enquiry.AnsweredAt ??= DateTime.UtcNow;
        await db.SaveChangesAsync(cancellationToken);
        return NoContent();
    }

    /// <summary>Unlocks a Travel Book that was sent for print, so the customer can correct it before printing.</summary>
    [HttpPost("travel-books/{id:guid}/reopen")]
    public async Task<IActionResult> ReopenTravelBook(Guid id, CancellationToken cancellationToken)
    {
        var book = await db.TravelBooks.FindAsync([id], cancellationToken);
        var order = book is null ? null : await OrdersController.WithDetails(db.Orders).FirstOrDefaultAsync(x => x.Id == book.OrderId, cancellationToken);
        if (order is null) return NotFound();
        if (!OrderFlow.IsBeingDesigned(order) && order.Status is not (OrderStatus.BalanceDue or OrderStatus.ReadyToPrint))
            return Conflict("This order is already being printed.");
        book!.Status = TravelBookStatus.Draft;
        book.SubmittedAt = null;
        book.UpdatedAt = DateTime.UtcNow;
        OrderFlow.Settle(order, book);
        notifications.TravelBookReopened(order, book);
        await db.SaveChangesAsync(cancellationToken);
        return Ok(OrderViews.ForAdmin(order, book));
    }

    [HttpGet("orders")]
    public async Task<IActionResult> GetOrders(
        [FromQuery] string? search,
        [FromQuery] OrderStatus? status,
        [FromQuery] DateTime? from,
        [FromQuery] DateTime? to,
        CancellationToken cancellationToken)
    {
        var query = OrdersController.WithDetails(db.Orders.AsNoTracking());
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
        var ids = orders.Select(order => order.Id).ToArray();
        var books = await db.TravelBooks.AsNoTracking().Where(book => ids.Contains(book.OrderId)).ToDictionaryAsync(book => book.OrderId, cancellationToken);
        return Ok(orders.Select(order => OrderViews.ForAdmin(order, books.GetValueOrDefault(order.Id))));
    }

    /// <summary>The approved design to print for a guest's copy: the owner's proof, or their Travel Book.</summary>
    [HttpGet("order-items/{id:guid}/design")]
    public async Task<IActionResult> GetApprovedDesign(Guid id, CancellationToken cancellationToken)
    {
        var order = await OrdersController.WithDetails(db.Orders.AsNoTracking()).FirstOrDefaultAsync(x => x.Items.Any(item => item.Id == id), cancellationToken);
        if (order is null) return NotFound("The original order is no longer available.");
        var book = await db.TravelBooks.AsNoTracking().FirstOrDefaultAsync(x => x.OrderId == order.Id, cancellationToken);
        var item = order.Items.Single(x => x.Id == id);
        var designed = OrderFlow.IsDesigned(order, item, book);
        var proof = OrderFlow.ProofsFor(order, item).FirstOrDefault();
        return Ok(new
        {
            order.OrderNumber,
            designed,
            proof = designed && proof is not null ? ProofsController.ToResponse(proof) : null,
            travelBookId = designed && item.DesignKind == DesignKind.Customer ? book?.Id : null
        });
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
        var photoCounts = await db.Photos.AsNoTracking().Where(x => x.EventId.HasValue && eventIds.Contains(x.EventId.Value))
            .GroupBy(x => x.EventId!.Value).Select(x => new { EventId = x.Key, Count = x.Count() })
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
            item.GuestDiscountPercent,
            ownerName = ownerLookup.TryGetValue(item.OwnerId, out var owner) ? owner.FullName : "Unknown owner",
            ownerEmail = ownerLookup.TryGetValue(item.OwnerId, out owner) ? owner.Email : null,
            item.GuestCode,
            orderCount = orderCounts.GetValueOrDefault(item.Id),
            photoCount = photoCounts.GetValueOrDefault(item.Id)
        }));
    }

    [HttpGet("travel-books/print-queue")]
    public async Task<IActionResult> GetTravelBookPrintQueue(CancellationToken cancellationToken)
    {
        var books = await db.TravelBooks.AsNoTracking()
            .Where(book => book.Status == TravelBookStatus.SubmittedForPrint && db.Orders.Any(order => order.Id == book.OrderId &&
                order.Status != OrderStatus.Sent && order.Status != OrderStatus.Completed && order.Status != OrderStatus.Cancelled))
            .OrderBy(book => book.SubmittedAt)
            .Select(book => new
            {
                book.Id,
                book.OrderId,
                book.Title,
                book.TemplateName,
                book.PageCount,
                status = book.Status.ToString(),
                book.SubmittedAt,
                orderNumber = db.Orders.Where(order => order.Id == book.OrderId).Select(order => order.OrderNumber).FirstOrDefault(),
                customerName = db.Orders.Where(order => order.Id == book.OrderId).Select(order => order.CustomerName).FirstOrDefault(),
                customerEmail = db.Orders.Where(order => order.Id == book.OrderId).Select(order => order.CustomerEmail).FirstOrDefault(),
                orderStatus = db.Orders.Where(order => order.Id == book.OrderId).Select(order => order.Status).FirstOrDefault(),
                pageCountSaved = db.TravelBookPages.Count(page => page.TravelBookId == book.Id)
            })
            .ToListAsync(cancellationToken);
        return Ok(books.Select(book => new
        {
            book.Id, book.OrderId, book.Title, book.TemplateName, book.PageCount, book.status, book.SubmittedAt,
            book.orderNumber, book.customerName, book.customerEmail, book.pageCountSaved,
            orderStatusName = OrderFlow.Name(book.orderStatus)
        }));
    }

    [HttpGet("travel-books/{id:guid}/print-file")]
    public async Task<IActionResult> GetTravelBookPrintFile(Guid id, CancellationToken cancellationToken)
    {
        var book = await db.TravelBooks.AsNoTracking()
            .Where(item => item.Id == id && item.Status == TravelBookStatus.SubmittedForPrint)
            .Select(item => new
            {
                item.Id,
                item.Title,
                item.TemplateName,
                item.PageCount,
                pages = db.TravelBookPages.Where(page => page.TravelBookId == item.Id)
                    .OrderBy(page => page.PageNumber)
                    .Select(page => new { page.PageNumber, page.LayoutJson }).ToList()
            })
            .FirstOrDefaultAsync(cancellationToken);
        return book is null ? NotFound() : Ok(book);
    }

    [HttpPost("events")]
    public async Task<IActionResult> CreateEvent(EventRequest request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.Name)) return BadRequest("Event name is required.");
        if (request.GuestDiscountPercent is < 0 or > 99.99m) return BadRequest("Guest discount must be between 0 and 99.99 percent.");
        var order = request.OrderId is null ? null : await db.Orders.Include(x => x.Items).FirstOrDefaultAsync(x => x.Id == request.OrderId, cancellationToken);
        if (request.OrderId.HasValue && (order is null || order.EventId.HasValue || order.Status is OrderStatus.WaitingForDeposit or OrderStatus.Cancelled))
            return Conflict("An event can be made from an active order with a paid deposit that has no event yet.");
        var (owner, ownerError) = order is null ? await FindOwnerAsync(request.OwnerEmail) : await accounts.OwnerForAsync(order);
        if (ownerError is not null) return BadRequest(ownerError);
        var guestDiscount = request.GuestDiscountPercent ??
            (decimal.TryParse((await db.SiteSettings.AsNoTracking().FirstOrDefaultAsync(x => x.Key == "guest.defaultDiscountPercent", cancellationToken))?.Value,
                System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var configuredDiscount)
                ? configuredDiscount : 10m);
        var item = new Event
        {
            Name = request.Name.Trim(),
            Description = request.Description?.Trim(),
            EventDate = AsUtc(request.EventDate),
            ContentDeadline = request.ContentDeadline.HasValue ? AsUtc(request.ContentDeadline.Value) : null,
            ProofDeadline = request.ProofDeadline.HasValue ? AsUtc(request.ProofDeadline.Value) : null,
            Status = request.Status,
            GuestDiscountPercent = guestDiscount,
            OwnerId = owner?.Id ?? User.FindFirstValue(ClaimTypes.NameIdentifier) ?? ""
        };
        db.Events.Add(item);
        if (order is not null)
        {
            // The order joins the owner's account, so its approved design can be offered to guests.
            order.EventId = item.Id;
            order.CustomerId = item.OwnerId;
            order.UpdatedAt = DateTime.UtcNow;
        }
        if (item.Status == EventStatus.Published && owner is not null) notifications.EventPublished(item, owner);
        await db.SaveChangesAsync(cancellationToken);
        return Created($"/api/v1/admin/events/{item.Id}", new { item.Id, item.Name, item.GuestCode, item.Status });
    }

    [HttpPut("events/{id:guid}")]
    public async Task<IActionResult> UpdateEvent(Guid id, EventRequest request, CancellationToken cancellationToken)
    {
        var item = await db.Events.FindAsync([id], cancellationToken);
        if (item is null) return NotFound();
        if (string.IsNullOrWhiteSpace(request.Name)) return BadRequest("Event name is required.");
        if (request.GuestDiscountPercent is < 0 or > 99.99m) return BadRequest("Guest discount must be between 0 and 99.99 percent.");
        var (owner, ownerError) = await FindOwnerAsync(request.OwnerEmail);
        if (ownerError is not null) return BadRequest(ownerError);
        var newlyPublished = item.Status != EventStatus.Published && request.Status == EventStatus.Published;
        var ownerChanged = owner is not null && owner.Id != item.OwnerId;
        if (owner is not null) item.OwnerId = owner.Id;
        item.Name = request.Name.Trim();
        item.Description = request.Description?.Trim();
        item.EventDate = AsUtc(request.EventDate);
        item.ContentDeadline = request.ContentDeadline.HasValue ? AsUtc(request.ContentDeadline.Value) : null;
        item.ProofDeadline = request.ProofDeadline.HasValue ? AsUtc(request.ProofDeadline.Value) : null;
        item.Status = request.Status;
        if (request.GuestDiscountPercent.HasValue)
            item.GuestDiscountPercent = request.GuestDiscountPercent.Value;
        item.UpdatedAt = DateTime.UtcNow;
        if (newlyPublished || (ownerChanged && item.Status == EventStatus.Published))
        {
            owner ??= await users.FindByIdAsync(item.OwnerId);
            if (owner is not null) notifications.EventPublished(item, owner);
        }
        await db.SaveChangesAsync(cancellationToken);
        return Ok(item);
    }

    private async Task<(ApplicationUser? Owner, string? Error)> FindOwnerAsync(string? email)
    {
        if (string.IsNullOrWhiteSpace(email)) return (null, null);
        var owner = await users.FindByEmailAsync(email.Trim());
        return owner is null ? (null, "No account uses that owner email. Ask the owner to create an account first.") : (owner, null);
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
            .Select(x => new { x.Id, x.FullName, x.Email, invited = x.PasswordHash == null })
            .ToListAsync(cancellationToken);
        var result = new List<object>(rows.Count);
        foreach (var user in rows)
            result.Add(new { user.Id, user.FullName, user.Email, user.invited, roles = await users.GetRolesAsync(new ApplicationUser { Id = user.Id }) });
        return Ok(result);
    }

    /// <summary>Adds a user of any type. They get an email with a link to choose their own password.</summary>
    [HttpPost("users")]
    public async Task<IActionResult> CreateUser(CreateUserRequest request)
    {
        if (!IsKnownRole(request.Role)) return BadRequest("Choose a user type.");
        if (!User.IsInRole("SuperAdmin") && request.Role is "SuperAdmin" or "Admin") return Forbid();
        var name = request.FullName?.Trim() ?? "";
        var email = request.Email?.Trim() ?? "";
        if (name.Length is 0 or > 200) return BadRequest("Enter a name of up to 200 characters.");
        if (!ValidEmail(email, 254)) return BadRequest("Enter a valid email address.");
        if (await users.FindByEmailAsync(email) is not null)
            return Conflict("Someone already has an account with that email address. Find them in the list to change their role.");

        var user = new ApplicationUser { FullName = name, Email = email, UserName = email };
        var created = await users.CreateAsync(user);
        if (!created.Succeeded) return BadRequest(string.Join(" ", created.Errors.Select(x => x.Description)));
        var added = await users.AddToRoleAsync(user, request.Role!);
        if (!added.Succeeded)
        {
            await users.DeleteAsync(user);
            return BadRequest(string.Join(" ", added.Errors.Select(x => x.Description)));
        }
        await InviteAsync(user, request.Role!);
        return Created($"/api/v1/admin/users/{user.Id}", new { user.Id, user.FullName, user.Email, invited = true, roles = new[] { request.Role } });
    }

    /// <summary>Sends a fresh link to someone who was added but has not chosen a password yet.</summary>
    [HttpPost("users/{userId}/invitation")]
    public async Task<IActionResult> ResendInvitation(string userId)
    {
        var user = await users.FindByIdAsync(userId);
        if (user is null) return NotFound();
        var userRoles = await users.GetRolesAsync(user);
        if (!User.IsInRole("SuperAdmin") && userRoles.Any(role => role is "SuperAdmin" or "Admin")) return Forbid();
        if (await users.HasPasswordAsync(user)) return Conflict("This person has already set their password.");
        await InviteAsync(user, userRoles.FirstOrDefault() ?? "Guest");
        return Accepted(new { user.Id });
    }

    private async Task InviteAsync(ApplicationUser user, string role)
    {
        notifications.Invitation(user, role, await users.GeneratePasswordResetTokenAsync(user));
        await db.SaveChangesAsync();
    }

    private static bool IsKnownRole(string? role) => role is "SuperAdmin" or "Admin" or "Owner" or "Designer" or "Guest";

    [HttpPost("users/{userId}/roles")]
    public async Task<IActionResult> SetRole(string userId, RoleRequest request)
    {
        if (!IsKnownRole(request.Role))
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
        if (!actorIsSuperAdmin && existingRoles.Any(role => role is "SuperAdmin" or "Admin")) return Forbid();
        var removeResult = await users.RemoveFromRolesAsync(user, existingRoles);
        if (!removeResult.Succeeded) return BadRequest(removeResult.Errors.Select(x => x.Description));
        var addResult = await users.AddToRoleAsync(user, request.Role);
        if (!addResult.Succeeded) return BadRequest(addResult.Errors.Select(x => x.Description));
        if (!existingRoles.Contains(request.Role))
        {
            // Ends existing sessions, so an old login cannot keep the previous access.
            await users.UpdateSecurityStampAsync(user);
            // It also ends an unused invitation link, so someone who has not joined yet needs a new one.
            if (!await users.HasPasswordAsync(user)) await InviteAsync(user, request.Role);
            else
            {
                notifications.RoleChanged(user, request.Role);
                await db.SaveChangesAsync();
            }
        }
        return Ok(new { userId, role = request.Role });
    }

    [HttpGet("designers")]
    public async Task<IActionResult> GetDesigners() =>
        Ok((await users.GetUsersInRoleAsync("Designer")).OrderBy(user => user.FullName).Select(user => new { user.Id, user.FullName, user.Email }));

    [HttpGet("pricing")]
    public async Task<IActionResult> GetPricing(CancellationToken cancellationToken)
    {
        var products = await db.Products.AsNoTracking().Include(x => x.Options)
            .OrderBy(x => x.Type).ThenBy(x => x.CreatedAt).ToListAsync(cancellationToken);
        return Ok(products.Select(ToAdminProduct));
    }

    [HttpPost("products")]
    public async Task<IActionResult> CreateProduct(ProductRequest request, CancellationToken cancellationToken)
    {
        if (ValidateProduct(request) is { } error) return BadRequest(error);
        var product = new Product { Type = request.Type };
        Apply(product, request);
        db.Products.Add(product);
        await db.SaveChangesAsync(cancellationToken);
        return Created($"/api/v1/admin/products/{product.Id}", ToAdminProduct(product));
    }

    [HttpPut("products/{id:guid}")]
    public async Task<IActionResult> UpdateProduct(Guid id, ProductRequest request, CancellationToken cancellationToken)
    {
        var product = await db.Products.Include(x => x.Options).FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (product is null) return NotFound();
        if (request.Type != product.Type) return BadRequest("The base type of an existing product cannot be changed.");
        if (ValidateProduct(request) is { } error) return BadRequest(error);
        Apply(product, request);
        product.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(cancellationToken);
        return Ok(ToAdminProduct(product));
    }

    [HttpPost("products/{id:guid}/image")]
    [RequestSizeLimit(10 * 1024 * 1024)]
    [Consumes("multipart/form-data")]
    public async Task<IActionResult> UploadProductImage(Guid id, IFormFile? uploadFile, CancellationToken cancellationToken)
    {
        var product = await db.Products.FindAsync([id], cancellationToken);
        if (product is null) return NotFound();
        if (uploadFile is null || uploadFile.Length == 0) return BadRequest("Choose an image.");
        if (uploadFile.Length > 8 * 1024 * 1024) return BadRequest("Images must be 8 MB or smaller.");
        var extension = await UploadedFileType.DetectAsync(uploadFile, false, cancellationToken);
        if (extension is null) return BadRequest("Upload a JPEG, PNG or WebP image.");
        await using var content = uploadFile.OpenReadStream();
        product.ImageUrl = await storage.SaveAsync(content, extension, cancellationToken);
        product.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(cancellationToken);
        return Ok(new { product.ImageUrl });
    }

    private static string? ValidateProduct(ProductRequest request)
    {
        if (!Enum.IsDefined(request.Type)) return "Choose a product type.";
        if (string.IsNullOrWhiteSpace(request.Name) || request.Name.Trim().Length > 120) return "Enter a product name of up to 120 characters.";
        if (request.Type == ProductType.Other && string.IsNullOrWhiteSpace(request.KindName)) return "Name the new kind of keepsake, such as Event calendar.";
        if (request.KindName?.Trim().Length > 80) return "Keep the kind of keepsake under 80 characters.";
        if (request.Description?.Trim().Length > 2000) return "Keep the description under 2,000 characters.";
        if (request.Specification?.Trim().Length > 300) return "Keep the specification under 300 characters.";
        if (request.MinimumQuantity < 1 || request.MaximumQuantity < request.MinimumQuantity || request.MaximumQuantity > 10000)
            return "The minimum quantity must be at least 1, and the maximum must be between the minimum and 10,000.";
        var options = request.Options ?? [];
        if (options.Count > 30) return "A product can have up to 30 price options.";
        foreach (var option in options)
        {
            if (string.IsNullOrWhiteSpace(option.Name) || option.Name.Trim().Length > 100) return "Every price option needs a name of up to 100 characters.";
            if (option.RegularPrice <= 0 || option.RegularPrice > 100_000_000) return $"Enter a price above zero for {option.Name}.";
            if (option.LaunchPrice is { } launch && (launch <= 0 || launch >= option.RegularPrice)) return $"The launch price for {option.Name} must be above zero and below the regular price.";
            if (option.PageCount is < 1 or > 1000) return $"Enter a valid page count for {option.Name}.";
            if (request.Type == ProductType.TravelBook && (option.PageCount is null or < 8 or > 48 || option.PageCount % 4 != 0))
                return "Travel Book options need a page count from 8 to 48 in multiples of four, so the editor can open them.";
        }
        if (options.Select(option => option.Name.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Count() != options.Count)
            return "Give each price option a different name.";
        return null;
    }

    private void Apply(Product product, ProductRequest request)
    {
        product.Name = request.Name.Trim();
        product.KindName = Clean(request.KindName);
        product.Description = Clean(request.Description);
        product.Specification = Clean(request.Specification);
        product.IsActive = request.IsActive;
        product.MinimumQuantity = request.MinimumQuantity;
        product.MaximumQuantity = request.MaximumQuantity;

        // Keys stay the same when an option is edited, so baskets already holding it keep working.
        var existing = product.Options.ToDictionary(option => option.Key);
        var kept = new HashSet<string>();
        var order = 0;
        foreach (var requested in request.Options ?? [])
        {
            if (requested.Key is null || !existing.TryGetValue(requested.Key, out var option) || !kept.Add(option.Key))
            {
                option = new ProductOption { ProductId = product.Id, Key = Guid.NewGuid().ToString("N")[..12] };
                product.Options.Add(option);
                db.Entry(option).State = EntityState.Added;
                kept.Add(option.Key);
            }
            option.Name = requested.Name.Trim();
            option.PageCount = requested.PageCount;
            option.RegularPrice = requested.RegularPrice;
            option.LaunchPrice = requested.LaunchPrice;
            option.SortOrder = order++;
        }
        foreach (var removed in product.Options.Where(option => !kept.Contains(option.Key)).ToArray()) product.Options.Remove(removed);
        product.BasePrice = product.Options.Count == 0 ? 0 : product.Options.Min(option => option.RegularPrice);
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static object ToAdminProduct(Product product) => new
    {
        product.Id,
        product.Type,
        product.Name,
        product.KindName,
        product.Description,
        product.Specification,
        product.ImageUrl,
        product.IsActive,
        product.MinimumQuantity,
        product.MaximumQuantity,
        product.CreatedAt,
        product.UpdatedAt,
        priceOptions = product.Options.OrderBy(option => option.SortOrder).Select(option => new
        {
            option.Key, option.Name, option.PageCount, option.RegularPrice, option.LaunchPrice
        })
    };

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
    public async Task<IActionResult> NotificationStatus(CancellationToken cancellationToken)
    {
        var last = await db.EmailMessages.AsNoTracking().Where(x => x.Status == EmailStatus.Sent)
            .OrderByDescending(x => x.SentAt).Select(x => x.SentAt).FirstOrDefaultAsync(cancellationToken);
        var waiting = await db.EmailMessages.CountAsync(x => x.Status == EmailStatus.Pending, cancellationToken);
        var failed = await db.EmailMessages.CountAsync(x => x.Status == EmailStatus.Failed, cancellationToken);
        return Ok(new
        {
            configured = smtp.IsConfigured,
            missingSettings = smtp.MissingSettings,
            fromAddress = smtp.FromAddress,
            businessEmail = await NotificationService.GetBusinessAddressAsync(db, smtp, cancellationToken),
            linksArePublic = EmailTemplate.LinksArePublic(configuration["Frontend:BaseUrl"]),
            lastSentAt = last,
            waiting,
            failed,
            message = !smtp.IsConfigured ? "Emails are waiting until the mail settings are complete."
                : failed > 0 ? $"{failed} email(s) could not be sent." : waiting > 0 ? $"{waiting} email(s) are on their way." : "All emails have been handed to the mail server."
        });
    }

    [HttpGet("notifications")]
    public async Task<IActionResult> GetNotifications(CancellationToken cancellationToken) =>
        Ok(await db.EmailMessages.AsNoTracking().OrderByDescending(x => x.CreatedAt).Take(100).Select(x => new
        {
            x.Id, x.Kind, x.Recipient, x.Subject, status = x.Status.ToString(), x.Attempts, x.CreatedAt, x.SentAt, x.NextAttemptAt, x.LastError, x.ServerResponse
        }).ToListAsync(cancellationToken));

    [HttpPut("notifications/settings")]
    public async Task<IActionResult> UpdateNotificationSettings(NotificationSettingsRequest request, CancellationToken cancellationToken)
    {
        var address = request.BusinessEmail?.Trim() ?? "";
        if (address.Length > 0 && !ValidEmail(address, 100)) return BadRequest("Enter a valid email address of up to 100 characters.");
        await ProductPricing.SaveSettingsAsync(db, new Dictionary<string, string> { [NotificationService.BusinessAddressKey] = address }, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        return Ok(new { saved = true });
    }

    [HttpPost("notifications/test")]
    public async Task<IActionResult> SendTestEmail(TestEmailRequest request, CancellationToken cancellationToken)
    {
        if (!smtp.IsConfigured) return Conflict($"Add these settings first: {string.Join(", ", smtp.MissingSettings)}.");
        if (!ValidEmail(request.Recipient, 254)) return BadRequest("Enter a valid email address.");
        var message = notifications.Test(request.Recipient);
        await db.SaveChangesAsync(cancellationToken);
        return Accepted(new { message.Id });
    }

    [HttpPost("notifications/{id:guid}/retry")]
    public async Task<IActionResult> RetryNotification(Guid id, CancellationToken cancellationToken)
    {
        var message = await db.EmailMessages.FindAsync([id], cancellationToken);
        if (message is null) return NotFound();
        if (message.Status == EmailStatus.Sent) return Conflict("This email was already sent.");
        message.Status = EmailStatus.Pending;
        message.Attempts = 0;
        message.NextAttemptAt = DateTime.UtcNow;
        await db.SaveChangesAsync(cancellationToken);
        return Accepted(new { message.Id });
    }

    private static bool ValidEmail(string? value, int maximum) => !string.IsNullOrWhiteSpace(value) && value.Length <= maximum &&
        new System.ComponentModel.DataAnnotations.EmailAddressAttribute().IsValid(value.Trim()) && MimeKit.MailboxAddress.TryParse(value.Trim(), out _);

    [HttpGet("site-settings")]
    public async Task<IActionResult> GetSiteSettings(CancellationToken cancellationToken)
    {
        var settings = await db.SiteSettings.AsNoTracking().ToDictionaryAsync(x => x.Key, x => x.Value, cancellationToken);
        return Ok(new
        {
            template = settings.GetValueOrDefault("landing.template", "editorial"),
            theme = settings.GetValueOrDefault("landing.theme", "light"),
            launchStartDate = settings.GetValueOrDefault("launch.startDate", ""),
            launchEndDate = settings.GetValueOrDefault("launch.endDate", ""),
            defaultGuestDiscountPercent = decimal.TryParse(
                settings.GetValueOrDefault("guest.defaultDiscountPercent"),
                System.Globalization.NumberStyles.Number,
                System.Globalization.CultureInfo.InvariantCulture,
                out var defaultDiscount) ? defaultDiscount : 10m
        });
    }

    [HttpPut("site-settings")]
    public async Task<IActionResult> UpdateSiteSettings(SiteSettingsRequest request, CancellationToken cancellationToken)
    {
        if (request.Template is not ("editorial" or "gallery" or "journal"))
            return BadRequest("Choose a supported landing page template.");
        if (request.Theme is not ("light" or "dark" or "terracotta"))
            return BadRequest("Choose a supported landing page theme.");
        if (request.DefaultGuestDiscountPercent is < 0 or > 99.99m)
            return BadRequest("Default guest discount must be between 0 and 99.99 percent.");
        if (!ValidDate(request.LaunchStartDate) || !ValidDate(request.LaunchEndDate))
            return BadRequest("Launch dates must use YYYY-MM-DD.");
        if (!string.IsNullOrWhiteSpace(request.LaunchStartDate) &&
            !string.IsNullOrWhiteSpace(request.LaunchEndDate) &&
            DateOnly.Parse(request.LaunchEndDate, System.Globalization.CultureInfo.InvariantCulture) <
            DateOnly.Parse(request.LaunchStartDate, System.Globalization.CultureInfo.InvariantCulture))
            return BadRequest("The launch end date must be on or after the launch start date.");
        if (!string.IsNullOrWhiteSpace(request.LaunchStartDate) &&
            !string.IsNullOrWhiteSpace(request.LaunchEndDate))
        {
            var start = DateOnly.ParseExact(request.LaunchStartDate, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
            var end = DateOnly.ParseExact(request.LaunchEndDate, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
            if (end != start.AddMonths(1).AddDays(-1))
                return BadRequest("For the one-month launch offer, set the end date to the day before the start date's one-month anniversary.");
        }

        var values = new Dictionary<string, string>
        {
            ["landing.template"] = request.Template,
            ["landing.theme"] = request.Theme
        };
        if (request.LaunchStartDate is not null) values["launch.startDate"] = request.LaunchStartDate;
        if (request.LaunchEndDate is not null) values["launch.endDate"] = request.LaunchEndDate;
        if (request.DefaultGuestDiscountPercent.HasValue)
            values["guest.defaultDiscountPercent"] = request.DefaultGuestDiscountPercent.Value.ToString(System.Globalization.CultureInfo.InvariantCulture);
        await ProductPricing.SaveSettingsAsync(db, values, cancellationToken);

        await db.SaveChangesAsync(cancellationToken);
        return await GetSiteSettings(cancellationToken);
    }

    private static DateTime AsUtc(DateTime value) =>
        value.Kind == DateTimeKind.Utc ? value : value.Kind == DateTimeKind.Local
            ? value.ToUniversalTime()
            : DateTime.SpecifyKind(value, DateTimeKind.Utc);

    private static bool ValidDate(string? value) =>
        string.IsNullOrWhiteSpace(value) || DateOnly.TryParseExact(value, "yyyy-MM-dd",
            System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out _);
}
