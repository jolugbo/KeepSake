using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Net;
using KeepSake.API.Services;
using KeepSake.Domain;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace KeepSake.API.Controllers;

[ApiController]
[Route("api/v1/orders")]
public sealed class OrdersController(
    KeepSakeDbContext db,
    IEmailNotificationService email,
    IConfiguration configuration) : ControllerBase
{
    public sealed record CheckoutItem(Guid ProductId, int Quantity, Guid[]? PriceRuleIds = null);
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

    [AllowAnonymous]
    [HttpPost("checkout")]
    public async Task<IActionResult> Checkout(CheckoutRequest request, CancellationToken cancellationToken)
    {
        if (request.Items is null || request.Items.Count is < 1 or > 20)
            return BadRequest("Add between 1 and 20 items.");
        if (request.Items.Any(item => item.Quantity is < 1 or > 100))
            return BadRequest("Item quantities must be between 1 and 100.");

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
        if (request.EventId.HasValue && !await db.Events.AnyAsync(item => item.Id == request.EventId.Value, cancellationToken))
            return BadRequest("The selected event does not exist.");

        var order = new Order
        {
            CustomerId = request.GuestOrder ? "" : authenticatedUserId!,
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
        foreach (var checkoutItem in request.Items)
        {
            var product = await db.Products.Include(item => item.PriceRules)
                .FirstOrDefaultAsync(item => item.Id == checkoutItem.ProductId && item.IsActive, cancellationToken);
            if (product is null) return BadRequest($"Product {checkoutItem.ProductId} is unavailable.");

            var selectedIds = checkoutItem.PriceRuleIds ?? [];
            if (selectedIds.Length != selectedIds.Distinct().Count())
                return BadRequest($"Duplicate options were selected for {product.Name}.");
            var selectedRules = product.PriceRules.Where(rule => rule.IsActive && selectedIds.Contains(rule.Id)).ToList();
            if (selectedRules.Count != selectedIds.Length)
                return BadRequest($"One or more selected options for {product.Name} are unavailable.");

            var unitPrice = product.BasePrice + selectedRules.Sum(rule => rule.PriceAdjustment);
            if (unitPrice <= 0)
                return BadRequest($"Selected options must give {product.Name} a positive price.");
            var lineTotal = unitPrice * checkoutItem.Quantity;
            order.Subtotal += lineTotal;
            order.Items.Add(new OrderItem
            {
                ProductId = product.Id,
                ProductName = product.Name,
                Quantity = checkoutItem.Quantity,
                UnitPrice = unitPrice,
                LineTotal = lineTotal,
                OptionsJson = JsonSerializer.Serialize(selectedRules.Select(rule => new
                {
                    rule.Id,
                    rule.Name,
                    rule.Parameter,
                    rule.PriceAdjustment
                }))
            });
        }

        order.TotalAmount = order.Subtotal;
        order.DepositAmount = decimal.Round(order.TotalAmount * 0.50m, 2, MidpointRounding.AwayFromZero);
        order.BalanceAmount = order.TotalAmount - order.DepositAmount;
        var trackingToken = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();
        order.TrackingTokenHash = HashTrackingToken(trackingToken);
        db.Orders.Add(order);
        await db.SaveChangesAsync(cancellationToken);

        var emailSent = await email.SendAsync(order.CustomerEmail,
            $"KeepSake order {order.OrderNumber} received",
            $"<p>Hello {WebUtility.HtmlEncode(order.CustomerName)},</p><p>We received your order <strong>{WebUtility.HtmlEncode(order.OrderNumber)}</strong>.</p><p>Your 50% deposit is {order.DepositAmount:N2} {WebUtility.HtmlEncode(configuration["Paystack:Currency"] ?? "NGN")}. Use the secure tracking link below to continue:</p><p><a href=\"{WebUtility.HtmlEncode(FrontendBase())}/track?token={WebUtility.UrlEncode(trackingToken)}\">View your order</a></p>",
            cancellationToken);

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
            order.TotalAmount,
            order.DepositAmount,
            order.BalanceAmount,
            currency = configuration["Paystack:Currency"] ?? "NGN",
            status = order.Status.ToString(),
            trackingToken,
            emailNotificationSent = emailSent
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
        return order is null ? NotFound() : Ok(ToCustomerOrder(order));
    }

    [Authorize]
    [HttpGet("mine")]
    public async Task<IActionResult> Mine(CancellationToken cancellationToken)
    {
        var customerId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        var orders = await db.Orders.AsNoTracking().Include(item => item.Items).Include(item => item.Payments)
            .Where(item => item.CustomerId == customerId).OrderByDescending(item => item.CreatedAt)
            .Select(item => new { item.Id, item.OrderNumber, item.Status, item.TotalAmount, item.CreatedAt })
            .ToListAsync(cancellationToken);
        return Ok(orders);
    }

    [Authorize(Roles = "SuperAdmin,Admin,Owner")]
    [HttpGet]
    public async Task<IActionResult> GetAll([FromQuery] OrderStatus? status, [FromQuery] Guid? eventId, CancellationToken cancellationToken)
    {
        var orders = await db.Orders.AsNoTracking().Include(item => item.Items).Include(item => item.Payments)
            .Where(item => (!status.HasValue || item.Status == status) && (!eventId.HasValue || item.EventId == eventId))
            .OrderByDescending(item => item.CreatedAt).ToListAsync(cancellationToken);
        return Ok(orders.Select(ToAdminOrder));
    }

    [Authorize(Roles = "SuperAdmin,Admin,Owner")]
    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Get(Guid id, CancellationToken cancellationToken)
    {
        var order = await db.Orders.AsNoTracking().Include(item => item.Items).Include(item => item.Payments)
            .Include(item => item.Proofs).FirstOrDefaultAsync(item => item.Id == id, cancellationToken);
        return order is null ? NotFound() : Ok(ToAdminOrder(order));
    }

    [Authorize(Roles = "SuperAdmin,Admin")]
    [HttpPost("{id:guid}/status")]
    public async Task<IActionResult> ChangeStatus(Guid id, StatusRequest request, CancellationToken cancellationToken)
    {
        var order = await db.Orders.FindAsync([id], cancellationToken);
        if (order is null) return NotFound();
        order.Status = request.Status;
        order.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(cancellationToken);
        var emailSent = await email.SendAsync(order.CustomerEmail,
            $"Order {order.OrderNumber} update",
            $"<p>Hello {WebUtility.HtmlEncode(order.CustomerName)},</p><p>Your KeepSake order <strong>{WebUtility.HtmlEncode(order.OrderNumber)}</strong> is now <strong>{WebUtility.HtmlEncode(order.Status.ToString())}</strong>.</p>",
            cancellationToken);
        return Ok(new { order = ToAdminOrder(order), emailNotificationSent = emailSent });
    }

    internal static string HashTrackingToken(string token) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token))).ToLowerInvariant();

    private string FrontendBase() => (configuration["Frontend:BaseUrl"] ?? $"{Request.Scheme}://{Request.Host}").TrimEnd('/');

    private static object ToCustomerOrder(Order order) => new
    {
        order.Id,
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
        status = order.Status.ToString(),
        order.Subtotal,
        order.TotalAmount,
        order.DepositAmount,
        order.BalanceAmount,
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
        order.CustomerName,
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
        proofs = order.Proofs
    };
}
