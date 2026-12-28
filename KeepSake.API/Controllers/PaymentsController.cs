using System.Security.Claims;
using System.Text.Json;
using KeepSake.API.Services;
using KeepSake.Domain;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace KeepSake.API.Controllers;

[ApiController]
[Route("api/v1/payments")]
public sealed class PaymentsController(
    KeepSakeDbContext db,
    PaystackPaymentService paystack,
    NotificationService notifications,
    IConfiguration configuration,
    ILogger<PaymentsController> logger) : ControllerBase
{
    public sealed record InitiateRequest(PaymentPurpose Purpose, string? TrackingToken);

    [AllowAnonymous]
    [HttpPost("orders/{orderId:guid}/initialize")]
    public async Task<IActionResult> Initialize(Guid orderId, InitiateRequest request, CancellationToken cancellationToken)
    {
        if (!paystack.IsConfigured)
            return Problem(statusCode: StatusCodes.Status503ServiceUnavailable, title: "Payment provider is not configured.");
        if (request.Purpose is not (PaymentPurpose.Deposit or PaymentPurpose.Balance))
            return BadRequest("Only deposit and balance payments are supported.");

        var order = await db.Orders.Include(item => item.Payments).FirstOrDefaultAsync(item => item.Id == orderId, cancellationToken);
        if (order is null) return NotFound();
        if (!CanAccessOrder(order, request.TrackingToken)) return NotFound();
        if (order.Status == OrderStatus.Cancelled) return Conflict("Cancelled orders cannot be paid.");

        decimal amount;
        if (request.Purpose == PaymentPurpose.Deposit)
        {
            if (order.Payments.Any(payment => payment.Purpose == PaymentPurpose.Deposit && payment.Status == PaymentStatus.Successful))
                return Conflict("The deposit is already paid.");
            amount = order.DepositAmount;
        }
        else
        {
            if (!order.Payments.Any(payment => payment.Purpose == PaymentPurpose.Deposit && payment.Status == PaymentStatus.Successful))
                return Conflict("Pay the deposit before paying the balance.");
            if (order.Payments.Any(payment => payment.Purpose == PaymentPurpose.Balance && payment.Status == PaymentStatus.Successful))
                return Conflict("The balance is already paid.");
            amount = order.BalanceAmount;
        }
        if (amount <= 0) return Conflict("There is no amount due for this payment.");
        var existingAttempt = order.Payments.FirstOrDefault(payment =>
            payment.Purpose == request.Purpose && payment.Status == PaymentStatus.Pending);
        if (existingAttempt is not null)
        {
            if (!string.IsNullOrWhiteSpace(existingAttempt.AuthorizationUrl))
                return Ok(new { authorizationUrl = existingAttempt.AuthorizationUrl, reference = existingAttempt.Reference, amount = existingAttempt.Amount, currency = existingAttempt.Currency });
            if (existingAttempt.CreatedAt > DateTime.UtcNow.AddMinutes(-2))
                return Conflict("A payment attempt is being initialized. Please wait a moment and try again.");
            existingAttempt.Status = PaymentStatus.Failed;
            await db.SaveChangesAsync(cancellationToken);
        }

        var reference = $"KS{DateTimeOffset.UtcNow:yyyyMMddHHmmss}{Guid.NewGuid():N}";
        var payment = new Payment
        {
            OrderId = order.Id,
            Amount = amount,
            Currency = paystack.Currency,
            Purpose = request.Purpose,
            Reference = reference,
            Status = PaymentStatus.Pending
        };
        db.Payments.Add(payment);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            var concurrentAttempt = await db.Payments.AsNoTracking().FirstOrDefaultAsync(
                item => item.OrderId == order.Id && item.Purpose == request.Purpose && item.Status == PaymentStatus.Pending,
                cancellationToken);
            if (concurrentAttempt is null) throw;
            if (!string.IsNullOrWhiteSpace(concurrentAttempt.AuthorizationUrl))
                return Ok(new { authorizationUrl = concurrentAttempt.AuthorizationUrl, reference = concurrentAttempt.Reference, amount = concurrentAttempt.Amount, currency = concurrentAttempt.Currency });
            return Conflict("A payment attempt is being initialized. Please wait a moment and try again.");
        }

        try
        {
            var callbackUrl = configuration["Paystack:CallbackUrl"];
            if (string.IsNullOrWhiteSpace(callbackUrl))
            {
                var frontendUrl = configuration["Frontend:BaseUrl"];
                if (!string.IsNullOrWhiteSpace(frontendUrl))
                    callbackUrl = $"{frontendUrl.TrimEnd('/')}/payment/verify";
            }
            var initialized = await paystack.InitializeAsync(
                order.CustomerEmail,
                amount,
                reference,
                callbackUrl,
                new { orderId = order.Id, orderNumber = order.OrderNumber, purpose = request.Purpose.ToString() },
                cancellationToken);
            if (!string.Equals(initialized.Reference, reference, StringComparison.Ordinal))
                throw new HttpRequestException("Paystack returned a different transaction reference.");
            payment.AuthorizationUrl = initialized.AuthorizationUrl;
            await db.SaveChangesAsync(cancellationToken);
            return Ok(new { authorizationUrl = initialized.AuthorizationUrl, reference = initialized.Reference, amount, currency = payment.Currency });
        }
        catch (InvalidOperationException exception)
        {
            payment.Status = PaymentStatus.Failed;
            await db.SaveChangesAsync(cancellationToken);
            logger.LogError(exception, "Paystack is unavailable for payment initialization.");
            return Problem(statusCode: StatusCodes.Status503ServiceUnavailable, title: "Payment provider is not configured.");
        }
        catch (HttpRequestException exception)
        {
            payment.Status = PaymentStatus.Failed;
            await db.SaveChangesAsync(cancellationToken);
            logger.LogError(exception, "Paystack initialization failed for {Reference}.", reference);
            return Problem(statusCode: StatusCodes.Status502BadGateway, title: "Payment initialization failed.");
        }
    }

    [AllowAnonymous]
    [HttpGet("verify")]
    public async Task<IActionResult> Verify([FromQuery] string reference, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(reference)) return BadRequest("A payment reference is required.");
        if (!paystack.IsConfigured)
            return Problem(statusCode: StatusCodes.Status503ServiceUnavailable, title: "Payment provider is not configured.");
        var payment = await db.Payments.Include(item => item.Order!).ThenInclude(item => item.Items)
            .FirstOrDefaultAsync(item => item.Reference == reference, cancellationToken);
        if (payment is null) return NotFound();
        try
        {
            var verification = await paystack.VerifyAsync(reference, cancellationToken);
            var receipt = await ApplyVerificationAsync(payment, verification, cancellationToken);
            return receipt is null
                ? Conflict(new { message = "Paystack has not confirmed this payment.", status = payment.Status.ToString() })
                : Ok(receipt);
        }
        catch (HttpRequestException exception)
        {
            logger.LogError(exception, "Paystack verification failed for {Reference}.", reference);
            return Problem(statusCode: StatusCodes.Status502BadGateway, title: "Payment verification is temporarily unavailable.");
        }
    }

    [AllowAnonymous]
    [HttpPost("webhook")]
    [RequestSizeLimit(1024 * 1024)]
    public async Task<IActionResult> Webhook(CancellationToken cancellationToken)
    {
        using var reader = new StreamReader(Request.Body);
        var body = await reader.ReadToEndAsync(cancellationToken);
        if (!paystack.VerifyWebhookSignature(body, Request.Headers["x-paystack-signature"].FirstOrDefault()))
            return Unauthorized();

        JsonDocument document;
        try { document = JsonDocument.Parse(body); }
        catch (JsonException) { return BadRequest(); }
        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return BadRequest();
            var eventName = root.TryGetProperty("event", out var eventValue) && eventValue.ValueKind == JsonValueKind.String
                ? eventValue.GetString()
                : null;
            if (eventName != "charge.success") return Ok();
            if (!root.TryGetProperty("data", out var data) ||
                data.ValueKind != JsonValueKind.Object ||
                !data.TryGetProperty("reference", out var refValue) ||
                refValue.ValueKind != JsonValueKind.String ||
                string.IsNullOrWhiteSpace(refValue.GetString()))
                return BadRequest();

            var reference = refValue.GetString()!;
            var payment = await db.Payments.Include(item => item.Order!).ThenInclude(item => item.Items)
                .FirstOrDefaultAsync(item => item.Reference == reference, cancellationToken);
            if (payment is null) return Ok();
            try
            {
                var verification = await paystack.VerifyAsync(reference, cancellationToken);
                await ApplyVerificationAsync(payment, verification, cancellationToken);
            }
            catch (HttpRequestException exception)
            {
                logger.LogError(exception, "Paystack webhook verification failed for {Reference}.", reference);
                return StatusCode(StatusCodes.Status503ServiceUnavailable);
            }
            return Ok();
        }
    }

    [AllowAnonymous]
    [HttpGet("receipt/{reference}")]
    public async Task<IActionResult> Receipt(string reference, [FromQuery] string? trackingToken, CancellationToken cancellationToken)
    {
        var payment = await db.Payments.Include(item => item.Order!).ThenInclude(item => item.Items)
            .FirstOrDefaultAsync(item => item.Reference == reference && item.Status == PaymentStatus.Successful, cancellationToken);
        if (payment?.Order is null || !CanAccessOrder(payment.Order, trackingToken)) return NotFound();
        return Ok(ToReceipt(payment));
    }

    private bool CanAccessOrder(Order order, string? trackingToken)
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!string.IsNullOrWhiteSpace(userId) && userId == order.CustomerId) return true;
        if (string.IsNullOrWhiteSpace(trackingToken) || string.IsNullOrWhiteSpace(order.TrackingTokenHash)) return false;
        return string.Equals(OrdersController.HashTrackingToken(trackingToken), order.TrackingTokenHash, StringComparison.Ordinal);
    }

    private async Task<PaymentReceipt?> ApplyVerificationAsync(Payment payment, PaystackVerification verification, CancellationToken cancellationToken)
    {
        // A confirmed payment is final: later or repeated checks must not change it or send another receipt.
        if (payment.Status == PaymentStatus.Successful) return ToReceipt(payment);
        if (!string.Equals(verification.Reference, payment.Reference, StringComparison.Ordinal) ||
            !string.Equals(verification.Currency, payment.Currency, StringComparison.OrdinalIgnoreCase) ||
            verification.Amount != checked((long)decimal.Round(payment.Amount * 100m, 0, MidpointRounding.AwayFromZero)))
        {
            payment.Status = PaymentStatus.Failed;
            payment.ProviderPayload = JsonSerializer.Serialize(verification);
            await db.SaveChangesAsync(cancellationToken);
            logger.LogWarning("Paystack amount, currency, or reference mismatch for {Reference}.", payment.Reference);
            return null;
        }
        if (verification.Status != "success")
        {
            payment.Status = PaymentStatus.Failed;
            payment.ProviderPayload = JsonSerializer.Serialize(verification);
            await db.SaveChangesAsync(cancellationToken);
            return null;
        }
        // The browser return page and the Paystack webhook can arrive together. Only the one that
        // moves the payment to Successful updates the order and sends the receipt.
        var payload = JsonSerializer.Serialize(verification);
        await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            var claimed = await db.Payments.Where(item => item.Id == payment.Id && item.Status != PaymentStatus.Successful)
                .ExecuteUpdateAsync(update => update
                    .SetProperty(item => item.Status, PaymentStatus.Successful)
                    .SetProperty(item => item.UpdatedAt, DateTime.UtcNow)
                    .SetProperty(item => item.ProviderPayload, payload), cancellationToken);
            payment = await db.Payments.Include(item => item.Order!).ThenInclude(item => item.Items).FirstAsync(item => item.Id == payment.Id, cancellationToken);
            if (claimed == 0) return;
            var order = payment.Order ?? throw new InvalidOperationException("The payment has no linked order.");
            if (payment.Purpose == PaymentPurpose.Deposit && order.Status == OrderStatus.PendingDeposit)
                order.Status = OrderStatus.DepositPaid;
            else if (payment.Purpose == PaymentPurpose.Balance &&
                     order.Status is OrderStatus.PendingDeposit or OrderStatus.DepositPaid or OrderStatus.BalancePending)
                order.Status = OrderStatus.Paid;
            order.UpdatedAt = DateTime.UtcNow;
            await notifications.PaymentReceivedAsync(order, payment, cancellationToken);
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        });
        return ToReceipt(payment);
    }

    private static PaymentReceipt ToReceipt(Payment payment) =>
        PaymentReceipt.From(payment, payment.Order ?? throw new InvalidOperationException("The payment has no linked order."));
}
