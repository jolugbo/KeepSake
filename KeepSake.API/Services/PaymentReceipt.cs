using System.Text.Json;
using KeepSake.Domain;

namespace KeepSake.API.Services;

public sealed record PaymentReceiptItem(string Name, string? Option, int Quantity, decimal LineTotal);

/// <summary>
/// What a customer sees on a payment receipt. The receipt page and the receipt email both use it, so they always agree.
/// The amounts describe the order as it stood after this payment.
/// </summary>
public sealed record PaymentReceipt(
    string? Reference,
    decimal Amount,
    string Currency,
    string Purpose,
    string Status,
    DateTime PaidAt,
    string? OrderNumber,
    string? CustomerName,
    string? EventName,
    IReadOnlyList<PaymentReceiptItem> Items,
    decimal Subtotal,
    decimal DiscountAmount,
    decimal OrderTotal,
    decimal PaidEarlier,
    decimal BalanceRemaining)
{
    /// <summary>The payment must be loaded with its order and the order's items.</summary>
    public static PaymentReceipt From(Payment payment, Order order)
    {
        var balance = payment.Purpose == PaymentPurpose.Balance;
        return new PaymentReceipt(
            payment.Reference, payment.Amount, payment.Currency, payment.Purpose.ToString(), payment.Status.ToString(),
            payment.UpdatedAt ?? payment.CreatedAt, order.OrderNumber, order.CustomerName, order.EventName,
            order.Items.OrderBy(item => item.CreatedAt)
                .Select(item => new PaymentReceiptItem(item.ProductName, OptionName(item.OptionsJson), item.Quantity, item.LineTotal)).ToArray(),
            order.Subtotal, order.DiscountAmount, order.TotalAmount,
            balance ? order.DepositAmount : 0,
            payment.Purpose == PaymentPurpose.Deposit ? order.BalanceAmount : 0);
    }

    private static string? OptionName(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Array) return null;
            var names = document.RootElement.EnumerateArray()
                .Where(option => option.ValueKind == JsonValueKind.Object && option.TryGetProperty("name", out var name) && name.ValueKind == JsonValueKind.String)
                .Select(option => option.GetProperty("name").GetString());
            var joined = string.Join(", ", names);
            return joined.Length == 0 ? null : joined;
        }
        catch (JsonException) { return null; }
    }
}
