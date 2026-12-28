using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using KeepSake.API.Services;
using KeepSake.Domain;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace KeepSake.API.Controllers;

[ApiController]
[Route("api/v1/orders")]
public sealed class OrdersController(
    KeepSakeDbContext db,
    NotificationService notifications,
    UserManager<ApplicationUser> users,
    IConfiguration configuration) : ControllerBase
{
    public sealed record CheckoutItem(
        Guid ProductId,
        int Quantity,
        Guid[]? PriceRuleIds = null,
        int? PageCount = null,
        string? PriceOptionKey = null);
    public sealed record CheckoutRequest(
        Guid? EventId,
        List<CheckoutItem> Items,
        bool GuestOrder = true,
        string? CustomerName = null,
        string? CustomerEmail = null,
        string? CustomerPhone = null,
        string? EventName = null,
        DateTime? EventDate = null,
        string? DeliveryAddress = null,
        string? DeliveryCity = null,
        string? DeliveryState = null,
        string? DeliveryPostalCode = null,
        string? DeliveryCountry = null);
    public sealed record StatusRequest(OrderStatus Status);
    public sealed record DesignerRequest(string? DesignerId);
    public sealed record EventLinkRequest(Guid? EventId);
    public sealed record ContentRequest(string? Text);

    [AllowAnonymous]
    [HttpPost("checkout")]
    public async Task<IActionResult> Checkout(CheckoutRequest request, CancellationToken cancellationToken)
    {
        if (request.Items is null || request.Items.Count is < 1 or > 20)
            return BadRequest("Add between 1 and 20 items.");

        var authenticatedUserId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!request.GuestOrder && string.IsNullOrWhiteSpace(authenticatedUserId))
            return Unauthorized("Sign in to place this order.");

        var customerEmail = request.CustomerEmail?.Trim();
        var customerName = request.CustomerName?.Trim();
        if (string.IsNullOrWhiteSpace(customerEmail) || customerEmail.Length > 254 ||
            !new System.ComponentModel.DataAnnotations.EmailAddressAttribute().IsValid(customerEmail))
            return BadRequest("A valid customer email address is required.");
        if (string.IsNullOrWhiteSpace(customerName) || customerName.Length > 200)
            return BadRequest("Customer name is required and must be 200 characters or fewer.");
        if (request.CustomerPhone?.Length > 40)
            return BadRequest("Phone number must be 40 characters or fewer.");
        if (request.EventName?.Length > 200)
            return BadRequest("Event name must be 200 characters or fewer.");
        if (string.IsNullOrWhiteSpace(request.DeliveryAddress) || request.DeliveryAddress.Length > 300 ||
            string.IsNullOrWhiteSpace(request.DeliveryCity) || request.DeliveryCity.Length > 120 ||
            string.IsNullOrWhiteSpace(request.DeliveryState) || request.DeliveryState.Length > 120 ||
            string.IsNullOrWhiteSpace(request.DeliveryCountry) || request.DeliveryCountry.Length > 120)
            return BadRequest("Delivery address, city, state/region, and country are required.");
        Event? guestEvent = null;
        if (request.EventId.HasValue)
        {
            guestEvent = await db.Events.FirstOrDefaultAsync(item =>
                item.Id == request.EventId.Value && item.Status == EventStatus.Published, cancellationToken);
            if (guestEvent is null) return BadRequest("The selected event is unavailable for guest orders.");
            if (!request.GuestOrder) return BadRequest("Event guest orders must use guest checkout.");
        }

        var order = new Order
        {
            CustomerId = authenticatedUserId ?? "",
            CustomerName = customerName,
            CustomerEmail = customerEmail,
            CustomerPhone = request.CustomerPhone?.Trim(),
            EventName = request.EventName?.Trim(),
            EventDate = request.EventDate?.ToUniversalTime(),
            DeliveryAddress = request.DeliveryAddress.Trim(),
            DeliveryCity = request.DeliveryCity.Trim(),
            DeliveryState = request.DeliveryState.Trim(),
            DeliveryPostalCode = request.DeliveryPostalCode?.Trim(),
            DeliveryCountry = request.DeliveryCountry.Trim(),
            EventId = request.EventId,
            GuestOrder = request.GuestOrder
        };
        var pricingSettings = await ProductPricing.GetSettingsAsync(db, cancellationToken);
        var quantities = new Dictionary<Guid, int>();
        foreach (var checkoutItem in request.Items)
        {
            var product = await db.Products.Include(item => item.Options)
                .FirstOrDefaultAsync(item => item.Id == checkoutItem.ProductId && item.IsActive, cancellationToken);
            if (product is null) return BadRequest($"Product {checkoutItem.ProductId} is unavailable.");
            if (checkoutItem.PriceRuleIds is { Length: > 0 })
                return BadRequest($"Choose a page-count option for {product.Name}; price adjustments cannot be submitted at checkout.");
            var productQuantity = quantities[product.Id] = quantities.GetValueOrDefault(product.Id) + checkoutItem.Quantity;
            if (checkoutItem.Quantity < product.MinimumQuantity || checkoutItem.Quantity < 1)
                return BadRequest($"The minimum order for {product.Name} is {product.MinimumQuantity}.");
            if (checkoutItem.Quantity > product.MaximumQuantity || productQuantity > product.MaximumQuantity)
                return BadRequest($"{product.Name} is limited to {product.MaximumQuantity} per order. Larger quantities need a quote.");
            if (product.Options.Count == 0)
                return Conflict($"The price of {product.Name} is to be confirmed, so it cannot be ordered yet.");
            var option = ProductPricing.SelectOption(product, checkoutItem.PageCount, checkoutItem.PriceOptionKey);
            if (option is null) return BadRequest($"Choose an available option for {product.Name}.");
            var unitPrice = ProductPricing.ToResponses(product, pricingSettings, DateTime.UtcNow)
                .Single(current => current.Key == option.Key).CurrentPrice;
            var lineTotal = unitPrice * checkoutItem.Quantity;
            order.Subtotal += lineTotal;
            order.Items.Add(new OrderItem
            {
                ProductId = product.Id,
                ProductName = product.Name,
                Quantity = checkoutItem.Quantity,
                UnitPrice = unitPrice,
                LineTotal = lineTotal,
                OptionsJson = JsonSerializer.Serialize(new[]
                {
                    new
                    {
                        key = option.Key,
                        name = option.Name,
                        pageCount = option.PageCount,
                        unitPrice
                    }
                })
            });
        }

        order.DiscountAmount = guestEvent is null
            ? 0
            : decimal.Round(order.Subtotal * guestEvent.GuestDiscountPercent / 100m, 2, MidpointRounding.AwayFromZero);
        order.TotalAmount = order.Subtotal - order.DiscountAmount;
        if (order.TotalAmount <= 0) return BadRequest("The event discount must leave a positive order total.");
        order.DepositAmount = decimal.Round(order.TotalAmount * 0.50m, 2, MidpointRounding.AwayFromZero);
        order.BalanceAmount = order.TotalAmount - order.DepositAmount;
        var trackingToken = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();
        order.TrackingTokenHash = HashTrackingToken(trackingToken);
        db.Orders.Add(order);
        // The emails are stored with the order and sent in the background, so checkout never waits for them.
        await notifications.OrderPlacedAsync(order, trackingToken, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);

        return CreatedAtAction(nameof(Track), new { token = trackingToken }, new
        {
            orderId = order.Id,
            order.OrderNumber,
            order.CustomerName,
            order.CustomerEmail,
            order.EventName,
            order.EventDate,
            order.DeliveryAddress,
            order.DeliveryCity,
            order.DeliveryState,
            order.DeliveryPostalCode,
            order.DeliveryCountry,
            order.Subtotal,
            order.DiscountAmount,
            order.TotalAmount,
            order.DepositAmount,
            order.BalanceAmount,
            currency = configuration["Paystack:Currency"] ?? "NGN",
            vatInclusive = true,
            status = order.Status.ToString(),
            trackingToken
        });
    }

    [AllowAnonymous]
    [HttpGet("track/{token}")]
    public async Task<IActionResult> Track(string token, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(token) || token.Length != 64) return NotFound();
        var order = await db.Orders.AsNoTracking()
            .Include(item => item.Items)
            .Include(item => item.Payments)
            .FirstOrDefaultAsync(item => item.TrackingTokenHash == HashTrackingToken(token), cancellationToken);
        if (order is null) return NotFound();
        var productIds = order.Items.Select(item => item.ProductId).ToArray();
        var hasTravelBook = await db.Products.AnyAsync(product =>
            product.Type == ProductType.TravelBook && productIds.Contains(product.Id), cancellationToken);
        var travelBookId = await db.TravelBooks.AsNoTracking()
            .Where(book => book.OrderId == order.Id)
            .Select(book => (Guid?)book.Id)
            .FirstOrDefaultAsync(cancellationToken);
        return Ok(ToCustomerOrder(order, hasTravelBook, travelBookId));
    }

    [Authorize]
    [HttpGet("mine")]
    public async Task<IActionResult> Mine(CancellationToken cancellationToken)
    {
        var customerId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        var orders = await db.Orders.AsNoTracking().AsSplitQuery()
            .Include(item => item.Items).Include(item => item.Payments).Include(item => item.Proofs)
            .Where(item => item.CustomerId == customerId).OrderByDescending(item => item.CreatedAt)
            .Take(200).ToListAsync(cancellationToken);
        var orderIds = orders.Select(order => order.Id).ToArray();
        var travelProducts = await db.Products.AsNoTracking().Where(product => product.Type == ProductType.TravelBook)
            .Select(product => product.Id).ToListAsync(cancellationToken);
        var books = await db.TravelBooks.AsNoTracking().Where(book => orderIds.Contains(book.OrderId))
            .ToDictionaryAsync(book => book.OrderId, book => book.Id, cancellationToken);
        return Ok(orders.Select(order => new
        {
            order = ToCustomerOrder(order, order.Items.Any(item => travelProducts.Contains(item.ProductId)),
                books.TryGetValue(order.Id, out var bookId) ? bookId : null),
            order.EventId,
            eventFixed = order.DiscountAmount > 0,
            order.ContentText,
            proofs = order.Proofs.OrderByDescending(proof => proof.RevisionNumber).Select(ProofsController.ToResponse)
        }));
    }

    /// <summary>Lets the customer give an order's designer the photo library of an event they own, or take it away.</summary>
    [Authorize]
    [HttpPut("{id:guid}/event")]
    public async Task<IActionResult> LinkEvent(Guid id, EventLinkRequest request, CancellationToken cancellationToken)
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        var order = await db.Orders.FirstOrDefaultAsync(item => item.Id == id && item.CustomerId == userId, cancellationToken);
        if (order is null) return NotFound();
        if (order.DiscountAmount > 0) return Conflict("This order was placed from an event page, so its event cannot be changed.");
        if (request.EventId.HasValue && !await db.Events.AnyAsync(item => item.Id == request.EventId && item.OwnerId == userId, cancellationToken))
            return BadRequest("Choose one of your own events.");
        order.EventId = request.EventId;
        order.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(cancellationToken);
        return Ok(new { order.Id, order.EventId });
    }

    /// <summary>Saves the customer's wording for the designer.</summary>
    [Authorize]
    [HttpPut("{id:guid}/content")]
    public async Task<IActionResult> SaveContent(Guid id, ContentRequest request, CancellationToken cancellationToken)
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        var order = await db.Orders.FirstOrDefaultAsync(item => item.Id == id && item.CustomerId == userId, cancellationToken);
        if (order is null) return NotFound();
        if (order.Status is OrderStatus.Completed or OrderStatus.Cancelled) return Conflict("This order is closed.");
        var text = request.Text?.Trim();
        if (text?.Length > 20000) return BadRequest("Keep the text under 20,000 characters.");
        order.ContentText = string.IsNullOrEmpty(text) ? null : text;
        order.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(cancellationToken);
        return Ok(new { order.Id, order.ContentText });
    }

    [Authorize(Roles = "SuperAdmin,Admin")]
    [HttpGet]
    public async Task<IActionResult> GetAll([FromQuery] OrderStatus? status, [FromQuery] Guid? eventId, CancellationToken cancellationToken)
    {
        var orders = await db.Orders.AsNoTracking().AsSplitQuery().Include(item => item.Items).Include(item => item.Payments)
            .Where(item => (!status.HasValue || item.Status == status) && (!eventId.HasValue || item.EventId == eventId))
            .OrderByDescending(item => item.CreatedAt).ToListAsync(cancellationToken);
        return Ok(orders.Select(ToAdminOrder));
    }

    [Authorize(Roles = "SuperAdmin,Admin")]
    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Get(Guid id, CancellationToken cancellationToken)
    {
        var order = await db.Orders.AsNoTracking().AsSplitQuery().Include(item => item.Items).Include(item => item.Payments)
            .Include(item => item.Proofs).FirstOrDefaultAsync(item => item.Id == id, cancellationToken);
        return order is null ? NotFound() : Ok(ToAdminOrder(order));
    }

    /// <summary>Gives a design job to a designer, or clears it when no designer is sent.</summary>
    [Authorize(Roles = "SuperAdmin,Admin")]
    [HttpPut("{id:guid}/designer")]
    public async Task<IActionResult> AssignDesigner(Guid id, DesignerRequest request, CancellationToken cancellationToken)
    {
        var order = await db.Orders.Include(item => item.Items).FirstOrDefaultAsync(item => item.Id == id, cancellationToken);
        if (order is null) return NotFound();
        if (string.IsNullOrWhiteSpace(request.DesignerId))
        {
            order.DesignerId = null;
        }
        else
        {
            var designer = await users.FindByIdAsync(request.DesignerId);
            if (designer is null || !await users.IsInRoleAsync(designer, "Designer")) return BadRequest("Choose a user with the Designer role.");
            if (order.Status is OrderStatus.PendingDeposit or OrderStatus.Cancelled)
                return Conflict("Only an active order with a paid deposit can be given to a designer.");
            if (order.DesignerId != designer.Id) notifications.DesignerAssigned(order, designer);
            order.DesignerId = designer.Id;
        }
        order.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(cancellationToken);
        return Ok(new { order.Id, order.DesignerId });
    }

    [Authorize(Roles = "SuperAdmin,Admin")]
    [HttpPost("{id:guid}/status")]
    public async Task<IActionResult> ChangeStatus(Guid id, StatusRequest request, CancellationToken cancellationToken)
    {
        if (!Enum.IsDefined(request.Status)) return BadRequest("Unknown order status.");
        var order = await db.Orders.AsSplitQuery().Include(item => item.Items).Include(item => item.Payments)
            .FirstOrDefaultAsync(item => item.Id == id, cancellationToken);
        if (order is null) return NotFound();
        var changed = order.Status != request.Status;
        if (changed)
        {
            order.Status = request.Status;
            order.UpdatedAt = DateTime.UtcNow;
            notifications.OrderStatusChanged(order);
            await db.SaveChangesAsync(cancellationToken);
        }
        return Ok(new { order = ToAdminOrder(order), emailQueued = changed });
    }

    internal static string HashTrackingToken(string token) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token))).ToLowerInvariant();

    private static object ToCustomerOrder(Order order, bool hasTravelBook, Guid? travelBookId) => new
    {
        order.Id,
        order.OrderNumber,
        hasTravelBook,
        travelBookId,
        order.CustomerName,
        order.CustomerEmail,
        order.EventName,
        order.EventDate,
        order.DeliveryAddress,
        order.DeliveryCity,
        order.DeliveryState,
        order.DeliveryPostalCode,
        order.DeliveryCountry,
        status = order.Status.ToString(),
        order.Subtotal,
        order.DiscountAmount,
        order.TotalAmount,
        order.DepositAmount,
        order.BalanceAmount,
        vatInclusive = true,
        order.CreatedAt,
        items = order.Items.Select(item => new
        {
            item.ProductName,
            item.Quantity,
            item.UnitPrice,
            item.LineTotal,
            options = JsonSerializer.Deserialize<JsonElement>(item.OptionsJson)
        }),
        payments = order.Payments.OrderBy(item => item.CreatedAt).Select(item => new
        {
            item.Reference,
            item.Amount,
            item.Currency,
            purpose = item.Purpose.ToString(),
            status = item.Status.ToString(),
            item.CreatedAt
        })
    };

    private static object ToAdminOrder(Order order) => new
    {
        order.Id,
        order.OrderNumber,
        order.CustomerId,
        customerName = order.CustomerName,
        order.CustomerPhone,
        order.EventName,
        order.EventDate,
        order.DeliveryAddress,
        order.DeliveryCity,
        order.DeliveryState,
        order.DeliveryPostalCode,
        order.DeliveryCountry,
        order.EventId,
        status = (int)order.Status,
        statusName = order.Status.ToString(),
        order.Subtotal,
        order.DiscountAmount,
        order.TotalAmount,
        order.DepositAmount,
        order.BalanceAmount,
        order.GuestOrder,
        order.CreatedAt,
        items = order.Items.Select(item => new
        {
            item.ProductName,
            item.Quantity,
            item.UnitPrice,
            item.LineTotal,
            options = JsonSerializer.Deserialize<JsonElement>(item.OptionsJson)
        }),
        payments = order.Payments.Select(item => new
        {
            item.Id,
            item.Reference,
            item.Amount,
            item.Currency,
            purpose = item.Purpose.ToString(),
            status = item.Status.ToString(),
            item.CreatedAt
        }),
        order.DesignerId,
        proofs = order.Proofs.OrderByDescending(item => item.RevisionNumber).Select(ProofsController.ToResponse)
    };
}
