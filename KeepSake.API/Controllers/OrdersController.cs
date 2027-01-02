using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Serialization;
using KeepSake.API.Services;
using KeepSake.Domain;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;

namespace KeepSake.API.Controllers;

[ApiController]
[Route("api/v1/orders")]
public sealed class OrdersController(
    KeepSakeDbContext db,
    NotificationService notifications,
    UserManager<ApplicationUser> users,
    OrderAccess access,
    CustomerAccounts accounts,
    EventCopies copies,
    PhotoLibrary library,
    IConfiguration configuration) : ControllerBase
{
    public sealed record CheckoutItem(
        Guid ProductId,
        int Quantity,
        Guid[]? PriceRuleIds = null,
        int? PageCount = null,
        string? PriceOptionKey = null,
        Guid? SourceItemId = null);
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
    public sealed record StatusRequest(
        [property: JsonConverter(typeof(JsonStringEnumConverter<OrderStatus>))] OrderStatus Status, bool Confirm = false);
    public sealed record BalanceRequest(decimal DeliveryCost);
    public sealed record FindRequest(string? OrderNumber, string? Email);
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
        // Guests order copies of the owner's approved designs, and nothing else gets the event's discount.
        var offers = guestEvent is null ? [] : await copies.ForEventAsync(guestEvent.Id, guestEvent.OwnerId, cancellationToken);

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
            var offer = offers.FirstOrDefault(current => current.SourceItemId == checkoutItem.SourceItemId);
            if (offer is null && (guestEvent is not null || checkoutItem.SourceItemId.HasValue))
                return BadRequest("One of these copies is no longer offered. Go back to the event page and choose again.");
            var product = offer?.Product ?? await db.Products.Include(item => item.Options)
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
            var option = offer?.Option ?? ProductPricing.SelectOption(product, checkoutItem.PageCount, checkoutItem.PriceOptionKey);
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
                DesignKind = offer is not null ? DesignKind.Copy : product.Type == ProductType.TravelBook ? DesignKind.Customer : DesignKind.Designer,
                SourceItemId = offer?.SourceItemId,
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
        db.Orders.Add(order);
        var trackingToken = OrderAccess.NewLink(db, order.Id);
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

    /// <summary>The order page, opened with a private link from an email.</summary>
    [AllowAnonymous]
    [HttpGet("track/{token}")]
    public async Task<IActionResult> Track(string token, CancellationToken cancellationToken)
    {
        var order = await access.FindOrderIdAsync(token, cancellationToken) is { } id ? await LoadAsync(id, false, cancellationToken) : null;
        if (order is null) return NotFound("This link is not valid. Ask for a new one with your order number and email address.");
        var signedIn = access.IsCustomer(order);
        return Ok(new
        {
            order = OrderViews.ForCustomer(order, await FindBookAsync(order, cancellationToken), signedIn),
            canSignIn = signedIn || await accounts.CanSignInAsync(order)
        });
    }

    /// <summary>The same order page for the signed-in customer.</summary>
    [Authorize]
    [HttpGet("mine/{id:guid}")]
    public async Task<IActionResult> MyOrder(Guid id, CancellationToken cancellationToken)
    {
        var order = await LoadAsync(id, false, cancellationToken);
        if (order is null || !access.IsCustomer(order)) return NotFound("This order is not in your account.");
        return Ok(new { order = OrderViews.ForCustomer(order, await FindBookAsync(order, cancellationToken), true), canSignIn = true });
    }

    [Authorize]
    [HttpGet("mine")]
    public async Task<IActionResult> Mine(CancellationToken cancellationToken)
    {
        var customerId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        var orders = await WithDetails(db.Orders.AsNoTracking())
            .Where(item => item.CustomerId == customerId).OrderByDescending(item => item.CreatedAt)
            .Take(200).ToListAsync(cancellationToken);
        var books = await FindBooksAsync(orders, cancellationToken);
        return Ok(orders.Select(order => OrderViews.ForCustomer(order, books.GetValueOrDefault(order.Id), true)));
    }

    /// <summary>Emails a fresh private link to someone who lost theirs. The answer never says whether the order exists.</summary>
    [AllowAnonymous]
    [HttpPost("find")]
    [EnableRateLimiting("account")]
    public async Task<IActionResult> Find(FindRequest request, CancellationToken cancellationToken)
    {
        var number = request.OrderNumber?.Trim().ToUpper() ?? "";
        var email = request.Email?.Trim().ToLower() ?? "";
        if (number.Length == 0 || email.Length == 0) return BadRequest("Enter your order number and your email address.");
        var order = await db.Orders.AsNoTracking().FirstOrDefaultAsync(item => item.OrderNumber.ToUpper() == number && item.CustomerEmail.ToLower() == email, cancellationToken);
        if (order is not null)
        {
            notifications.OrderLinkRequested(order);
            await db.SaveChangesAsync(cancellationToken);
        }
        return Ok(new { message = "If the order number and the email address belong together, a link to your order is on its way." });
    }

    /// <summary>Emails the customer a link to set a password, so they can approve proofs.</summary>
    [AllowAnonymous]
    [HttpPost("{id:guid}/account")]
    [EnableRateLimiting("account")]
    public async Task<IActionResult> SetUpAccount(Guid id, CancellationToken cancellationToken)
    {
        var order = await db.Orders.FirstOrDefaultAsync(item => item.Id == id, cancellationToken);
        if (order is null || !await access.CanOpenAsync(order, cancellationToken)) return NotFound();
        if (order.Status == OrderStatus.WaitingForDeposit) return Conflict("Pay the deposit first.");
        var email = await accounts.SendPasswordLinkAsync(order);
        await db.SaveChangesAsync(cancellationToken);
        return Ok(new { canSignIn = email is null, email });
    }

    /// <summary>Lets the customer give an order's designer the photo library of an event they own, or take it away.</summary>
    [Authorize]
    [HttpPut("{id:guid}/event")]
    public async Task<IActionResult> LinkEvent(Guid id, EventLinkRequest request, CancellationToken cancellationToken)
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        var order = await db.Orders.Include(item => item.Items).FirstOrDefaultAsync(item => item.Id == id && item.CustomerId == userId, cancellationToken);
        if (order is null) return NotFound();
        if (order.DiscountAmount > 0 || order.Items.Any(item => item.DesignKind == DesignKind.Copy)) return Conflict("This order was placed from an event page, so its event cannot be changed.");
        if (request.EventId.HasValue && !await db.Events.AnyAsync(item => item.Id == request.EventId && item.OwnerId == userId, cancellationToken))
            return BadRequest("Choose one of your own events.");
        order.EventId = request.EventId;
        order.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(cancellationToken);
        return Ok(new { order.Id, order.EventId });
    }

    /// <summary>Saves the customer's wording for the designer.</summary>
    [AllowAnonymous]
    [HttpPut("{id:guid}/content")]
    public async Task<IActionResult> SaveContent(Guid id, ContentRequest request, CancellationToken cancellationToken)
    {
        var order = await db.Orders.FirstOrDefaultAsync(item => item.Id == id, cancellationToken);
        if (order is null || !await access.CanOpenAsync(order, cancellationToken)) return NotFound();
        if (OrderFlow.IsClosed(order)) return Conflict("This order is closed.");
        var text = request.Text?.Trim();
        if (text?.Length > 20000) return BadRequest("Keep the text under 20,000 characters.");
        order.ContentText = string.IsNullOrEmpty(text) ? null : text;
        order.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(cancellationToken);
        return Ok(new { order.Id, order.ContentText });
    }

    /// <summary>The customer says all photos and text are in, which starts the design.</summary>
    [AllowAnonymous]
    [HttpPost("{id:guid}/content-sent")]
    public async Task<IActionResult> ContentSent(Guid id, CancellationToken cancellationToken)
    {
        var order = await LoadAsync(id, true, cancellationToken);
        if (order is null || !await access.CanOpenAsync(order, cancellationToken)) return NotFound();
        if (order.Status == OrderStatus.WaitingForDeposit) return Conflict("Pay the deposit first.");
        if (order.Status != OrderStatus.WaitingForContent) return Ok(new { order.Id, order.ContentSentAt });
        if (order.ContentText is null && (await library.ForOrderAsync(order, cancellationToken)).Count == 0 &&
            (await library.DocumentsForOrderAsync(order, cancellationToken)).Count == 0)
            return BadRequest("Add some photos or text first.");
        order.ContentSentAt = DateTime.UtcNow;
        OrderFlow.Settle(order, await FindBookAsync(order, cancellationToken));
        await notifications.ContentSentAsync(order, order.DesignerId is null ? null : await users.FindByIdAsync(order.DesignerId), cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        return Ok(new { order.Id, order.ContentSentAt });
    }

    [Authorize(Roles = "SuperAdmin,Admin")]
    [HttpGet]
    public async Task<IActionResult> GetAll([FromQuery] OrderStatus? status, [FromQuery] Guid? eventId, CancellationToken cancellationToken)
    {
        var orders = await WithDetails(db.Orders.AsNoTracking())
            .Where(item => (!status.HasValue || item.Status == status) && (!eventId.HasValue || item.EventId == eventId))
            .OrderByDescending(item => item.CreatedAt).ToListAsync(cancellationToken);
        var books = await FindBooksAsync(orders, cancellationToken);
        return Ok(orders.Select(order => OrderViews.ForAdmin(order, books.GetValueOrDefault(order.Id))));
    }

    [Authorize(Roles = "SuperAdmin,Admin")]
    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Get(Guid id, CancellationToken cancellationToken) =>
        await LoadAsync(id, false, cancellationToken) is { } order ? Ok(OrderViews.ForAdmin(order, await FindBookAsync(order, cancellationToken))) : NotFound();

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
            if (order.Status is OrderStatus.WaitingForDeposit || OrderFlow.IsClosed(order))
                return Conflict("Only an active order with a paid deposit can be given to a designer.");
            if (!OrderFlow.HasDesigner(order)) return Conflict("This order needs no designer.");
            if (order.DesignerId != designer.Id) notifications.DesignerAssigned(order, designer);
            order.DesignerId = designer.Id;
        }
        order.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(cancellationToken);
        return Ok(new { order.Id, order.DesignerId });
    }

    /// <summary>Adds the delivery cost and emails the customer the balance to pay. It can be corrected until the balance is paid.</summary>
    [Authorize(Roles = "SuperAdmin,Admin")]
    [HttpPost("{id:guid}/balance")]
    public async Task<IActionResult> RequestBalance(Guid id, BalanceRequest request, CancellationToken cancellationToken)
    {
        var order = await LoadAsync(id, true, cancellationToken);
        if (order is null) return NotFound();
        if (order.Status != OrderStatus.BalanceDue) return Conflict("The balance can be requested once every design is approved, and until it is paid.");
        if (request.DeliveryCost is < 0 or > 10_000_000) return BadRequest("Enter a delivery cost of zero or more.");
        order.DeliveryCost = decimal.Round(request.DeliveryCost, 2, MidpointRounding.AwayFromZero);
        order.BalanceRequestedAt = DateTime.UtcNow;
        var book = await FindBookAsync(order, cancellationToken);
        OrderFlow.Settle(order, book);
        if (order.Status == OrderStatus.BalanceDue) notifications.BalanceRequested(order);
        await db.SaveChangesAsync(cancellationToken);
        return Ok(OrderViews.ForAdmin(order, book));
    }

    /// <summary>Moves an order on, or corrects it. Corrections need confirm, and only a cancellation emails the customer.</summary>
    [Authorize(Roles = "SuperAdmin,Admin")]
    [HttpPost("{id:guid}/status")]
    public async Task<IActionResult> ChangeStatus(Guid id, StatusRequest request, CancellationToken cancellationToken)
    {
        if (!Enum.IsDefined(request.Status)) return BadRequest("Unknown order status.");
        var order = await LoadAsync(id, true, cancellationToken);
        if (order is null) return NotFound();
        var book = await FindBookAsync(order, cancellationToken);
        var emailQueued = false;
        if (order.Status != request.Status)
        {
            var (error, correction) = OrderFlow.CheckMove(order, request.Status, book);
            if (error is not null) return Conflict(error);
            if (correction && !request.Confirm) return Conflict("This is a correction. Confirm it to go ahead.");
            if (request.Status == OrderStatus.InDesign) order.ContentSentAt ??= DateTime.UtcNow;
            // A restored order goes back to the step its payments and proofs say it is in.
            order.Status = order.Status != OrderStatus.Cancelled ? request.Status
                : OrderFlow.DepositPaid(order) ? OrderFlow.StageAfterDeposit(order, book) : OrderStatus.WaitingForDeposit;
            order.UpdatedAt = DateTime.UtcNow;
            emailQueued = order.Status == OrderStatus.Cancelled || (!correction && order.Status != OrderStatus.InDesign);
            if (emailQueued) notifications.OrderStatusChanged(order);
            await db.SaveChangesAsync(cancellationToken);
        }
        return Ok(new { order = OrderViews.ForAdmin(order, book), emailQueued });
    }

    internal static IQueryable<Order> WithDetails(IQueryable<Order> orders) =>
        orders.AsSplitQuery().Include(item => item.Items).Include(item => item.Payments).Include(item => item.Proofs);

    private Task<Order?> LoadAsync(Guid id, bool tracked, CancellationToken token) =>
        WithDetails(tracked ? db.Orders : db.Orders.AsNoTracking()).FirstOrDefaultAsync(item => item.Id == id, token);

    private Task<TravelBook?> FindBookAsync(Order order, CancellationToken token) =>
        db.TravelBooks.AsNoTracking().FirstOrDefaultAsync(book => book.OrderId == order.Id, token);

    private Task<Dictionary<Guid, TravelBook>> FindBooksAsync(IEnumerable<Order> orders, CancellationToken token)
    {
        var ids = orders.Select(order => order.Id).ToArray();
        return db.TravelBooks.AsNoTracking().Where(book => ids.Contains(book.OrderId)).ToDictionaryAsync(book => book.OrderId, token);
    }
}
