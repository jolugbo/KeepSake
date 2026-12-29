using KeepSake.Domain;

namespace KeepSake.API.Services;

/// <summary>
/// The rules that move an order from its deposit to delivery. Orders must be loaded with their items, payments and proofs,
/// and with their Travel Book when they have one.
/// </summary>
public static class OrderFlow
{
    public static bool IsClosed(Order order) => order.Status is OrderStatus.Completed or OrderStatus.Cancelled;
    public static bool IsBeingDesigned(Order order) => order.Status is OrderStatus.WaitingForContent or OrderStatus.InDesign or OrderStatus.ProofReview;
    public static bool HasDesigner(Order order) => order.Items.Any(item => item.DesignKind == DesignKind.Designer);
    public static bool HasTravelBook(Order order) => order.Items.Any(item => item.DesignKind == DesignKind.Customer);

    public static decimal Paid(Order order, PaymentPurpose purpose) =>
        order.Payments.Where(payment => payment.Purpose == purpose && payment.Status == PaymentStatus.Successful).Sum(payment => payment.Amount);
    public static bool DepositPaid(Order order) => Paid(order, PaymentPurpose.Deposit) > 0;
    /// <summary>What is still to pay after the deposit, with delivery once it is known.</summary>
    public static decimal BalanceToPay(Order order) =>
        Math.Max(0, order.BalanceAmount + (order.DeliveryCost ?? 0) - Paid(order, PaymentPurpose.Balance));
    public static bool BalancePaid(Order order) => order.DeliveryCost.HasValue && BalanceToPay(order) == 0;

    public static IEnumerable<Proof> ProofsFor(Order order, OrderItem item) =>
        order.Proofs.Where(proof => proof.OrderItemId == item.Id).OrderByDescending(proof => proof.RevisionNumber);

    /// <summary>True when nothing more has to be designed for this product.</summary>
    public static bool IsDesigned(Order order, OrderItem item, TravelBook? book) => item.DesignKind switch
    {
        DesignKind.Copy => true,
        DesignKind.Customer => book?.Status == TravelBookStatus.SubmittedForPrint,
        _ => ProofsFor(order, item).FirstOrDefault()?.Status == ProofStatus.Approved
    };
    public static bool IsDesigned(Order order, TravelBook? book) => order.Items.All(item => IsDesigned(order, item, book));

    /// <summary>The step an order with a paid deposit belongs in, judged by its proofs, Travel Book and payments.</summary>
    public static OrderStatus StageAfterDeposit(Order order, TravelBook? book)
    {
        if (IsDesigned(order, book)) return BalancePaid(order) ? OrderStatus.ReadyToPrint : OrderStatus.BalanceDue;
        var latest = order.Items.Where(item => item.DesignKind == DesignKind.Designer).Select(item => ProofsFor(order, item).FirstOrDefault()).ToArray();
        if (latest.Any(proof => proof?.Status == ProofStatus.Uploaded)) return OrderStatus.ProofReview;
        return latest.Length > 0 && order.ContentSentAt is null && latest.All(proof => proof is null)
            ? OrderStatus.WaitingForContent
            : OrderStatus.InDesign;
    }

    /// <summary>Moves the order on after a payment, a proof, an approval or a finished Travel Book. Never moves one that is printed.</summary>
    public static void Settle(Order order, TravelBook? book)
    {
        if (order.Status == OrderStatus.WaitingForDeposit ? !DepositPaid(order)
            : !IsBeingDesigned(order) && order.Status is not (OrderStatus.BalanceDue or OrderStatus.ReadyToPrint)) return;
        order.Status = StageAfterDeposit(order, book);
        order.UpdatedAt = DateTime.UtcNow;
    }

    /// <summary>
    /// Checks a move an admin asks for. Everything else happens by itself. Returns the reason when it is refused,
    /// and says when the move is a correction, which needs a confirmation.
    /// </summary>
    public static (string? Error, bool Correction) CheckMove(Order order, OrderStatus to, TravelBook? book)
    {
        if (to == OrderStatus.Printing && order.Status != OrderStatus.Sent)
        {
            if (!IsDesigned(order, book)) return ("This order cannot be printed yet: not every design is approved.", false);
            if (!BalancePaid(order)) return ("This order cannot be printed yet: the balance has not been paid.", false);
        }
        return (order.Status, to) switch
        {
            (OrderStatus.WaitingForContent, OrderStatus.InDesign) or (OrderStatus.ReadyToPrint, OrderStatus.Printing) or
                (OrderStatus.Printing, OrderStatus.Sent) or (OrderStatus.Sent, OrderStatus.Completed) => (null, false),
            (OrderStatus.Printing, OrderStatus.ReadyToPrint) or (OrderStatus.Sent, OrderStatus.Printing) or
                (OrderStatus.Completed, OrderStatus.Sent) or (OrderStatus.Cancelled, not OrderStatus.Cancelled) => (null, true),
            (OrderStatus.Sent or OrderStatus.Completed, OrderStatus.Cancelled) => ("An order that was sent cannot be cancelled.", false),
            (_, OrderStatus.Cancelled) => (null, true),
            _ => ($"An order cannot go from \"{Name(order.Status)}\" straight to \"{Name(to)}\".", false)
        };
    }

    public static string Name(OrderStatus status) => status switch
    {
        OrderStatus.WaitingForDeposit => "Waiting for deposit",
        OrderStatus.WaitingForContent => "Waiting for photos and text",
        OrderStatus.InDesign => "In design",
        OrderStatus.ProofReview => "Proof to review",
        OrderStatus.BalanceDue => "Balance due",
        OrderStatus.ReadyToPrint => "Ready to print",
        _ => status.ToString()
    };
}
