using System.Text.Json;
using KeepSake.API.Controllers;
using KeepSake.Domain;

namespace KeepSake.API.Services;

/// <summary>How an order is described to its customer and to admins.</summary>
public static class OrderViews
{
    /// <summary>The order page. Someone who only has the private link does not get the designer's notes and comments.</summary>
    public static object ForCustomer(Order order, TravelBook? book, bool signedIn) => new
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
        order.CreatedAt,
        status = order.Status.ToString(),
        statusName = OrderFlow.Name(order.Status),
        steps = Steps(order),
        action = Action(order, book),
        signedIn,
        order.Subtotal,
        order.DiscountAmount,
        order.TotalAmount,
        order.DepositAmount,
        order.BalanceAmount,
        order.DeliveryCost,
        balanceToPay = OrderFlow.BalanceToPay(order),
        depositPaid = OrderFlow.DepositPaid(order),
        vatInclusive = true,
        needsContent = OrderFlow.HasDesigner(order),
        order.ContentText,
        order.ContentSentAt,
        hasTravelBook = OrderFlow.HasTravelBook(order),
        travelBookId = book?.Id,
        travelBookSubmitted = book?.Status == TravelBookStatus.SubmittedForPrint,
        order.EventId,
        eventFixed = order.DiscountAmount > 0 || order.Items.Any(item => item.DesignKind == DesignKind.Copy),
        items = order.Items.OrderBy(item => item.CreatedAt).Select(item => new
        {
            item.Id,
            item.ProductName,
            item.Quantity,
            item.UnitPrice,
            item.LineTotal,
            designKind = item.DesignKind.ToString(),
            designed = OrderFlow.IsDesigned(order, item, book),
            options = Options(item),
            proofs = OrderFlow.ProofsFor(order, item).Select(proof => signedIn
                ? ProofsController.ToResponse(proof)
                : new { proof.Id, proof.RevisionNumber, status = proof.Status.ToString(), proof.CreatedAt })
        }),
        payments = order.Payments.OrderBy(payment => payment.CreatedAt).Select(payment => new
        {
            payment.Reference,
            payment.Amount,
            payment.Currency,
            purpose = payment.Purpose.ToString(),
            status = payment.Status.ToString(),
            payment.CreatedAt
        })
    };

    public static object ForAdmin(Order order, TravelBook? book) => new
    {
        order.Id,
        order.OrderNumber,
        order.CustomerId,
        order.CustomerName,
        order.CustomerEmail,
        order.CustomerPhone,
        order.EventName,
        order.EventDate,
        order.DeliveryAddress,
        order.DeliveryCity,
        order.DeliveryState,
        order.DeliveryPostalCode,
        order.DeliveryCountry,
        order.EventId,
        status = order.Status.ToString(),
        statusName = OrderFlow.Name(order.Status),
        next = AdminStep(order),
        order.Subtotal,
        order.DiscountAmount,
        order.TotalAmount,
        order.DepositAmount,
        order.BalanceAmount,
        order.DeliveryCost,
        order.BalanceRequestedAt,
        balanceToPay = OrderFlow.BalanceToPay(order),
        depositPaid = OrderFlow.DepositPaid(order),
        balancePaid = OrderFlow.BalancePaid(order),
        order.GuestOrder,
        order.DesignerId,
        needsDesigner = OrderFlow.HasDesigner(order),
        order.ContentSentAt,
        hasText = order.ContentText is not null,
        order.CreatedAt,
        order.UpdatedAt,
        travelBook = book is null ? null : new { book.Id, book.Title, status = book.Status.ToString(), book.SubmittedAt },
        items = order.Items.OrderBy(item => item.CreatedAt).Select(item => new
        {
            item.Id,
            item.ProductName,
            item.Quantity,
            item.UnitPrice,
            item.LineTotal,
            designKind = item.DesignKind.ToString(),
            item.SourceItemId,
            designed = OrderFlow.IsDesigned(order, item, book),
            options = Options(item),
            proofs = OrderFlow.ProofsFor(order, item).Select(ProofsController.ToResponse)
        }),
        payments = order.Payments.OrderBy(payment => payment.CreatedAt).Select(payment => new
        {
            payment.Id,
            payment.Reference,
            payment.Amount,
            payment.Currency,
            purpose = payment.Purpose.ToString(),
            status = payment.Status.ToString(),
            payment.CreatedAt
        })
    };

    public static JsonElement Options(OrderItem item) => JsonSerializer.Deserialize<JsonElement>(item.OptionsJson);

    /// <summary>The progress line. Orders without a designer or without photos skip those steps.</summary>
    private static object[] Steps(Order order)
    {
        var steps = new List<(string Label, OrderStatus[] Current)> { ("Deposit", [OrderStatus.WaitingForDeposit]) };
        if (OrderFlow.HasDesigner(order))
        {
            steps.Add(("Photos and text", [OrderStatus.WaitingForContent]));
            steps.Add(("Design", [OrderStatus.InDesign]));
            steps.Add(("Your approval", [OrderStatus.ProofReview]));
        }
        else if (OrderFlow.HasTravelBook(order)) steps.Add(("Design your book", [OrderStatus.InDesign]));
        steps.Add(("Balance and delivery", [OrderStatus.BalanceDue]));
        steps.Add(("Printing", [OrderStatus.ReadyToPrint, OrderStatus.Printing]));
        steps.Add(("Sent", [OrderStatus.Sent]));
        var current = order.Status == OrderStatus.Completed ? steps.Count : steps.FindIndex(step => step.Current.Contains(order.Status));
        return steps.Select((step, index) => (object)new
        {
            label = step.Label,
            state = index < current ? "done" : index == current ? "current" : "later"
        }).ToArray();
    }

    /// <summary>The one thing the customer should do or wait for now. The website has the words for each.</summary>
    private static string Action(Order order, TravelBook? book) => order.Status switch
    {
        OrderStatus.WaitingForDeposit => "payDeposit",
        OrderStatus.WaitingForContent => "sendContent",
        OrderStatus.ProofReview => "reviewProof",
        OrderStatus.InDesign when OrderFlow.HasTravelBook(order) && book?.Status != TravelBookStatus.SubmittedForPrint => "designBook",
        OrderStatus.InDesign => "waitForDesign",
        OrderStatus.BalanceDue when order.DeliveryCost is null => "waitForDeliveryCost",
        OrderStatus.BalanceDue => "payBalance",
        OrderStatus.ReadyToPrint => "waitForPrint",
        OrderStatus.Printing => "printing",
        OrderStatus.Sent => "sent",
        OrderStatus.Completed => "completed",
        _ => "cancelled"
    };

    private sealed record TeamStep(string Action, string Label, string? Email = null, OrderStatus? To = null, string? Note = null);

    /// <summary>The next thing for the team, with the email it sends. Null while the customer or designer is busy.</summary>
    private static object? AdminStep(Order order)
    {
        var step = order.Status switch
        {
            OrderStatus.WaitingForContent => new TeamStep("status", "Start design now", To: OrderStatus.InDesign,
                Note: "Waiting for the customer’s photos and text. Use this only if you already have everything."),
            OrderStatus.InDesign or OrderStatus.ProofReview when order.DesignerId is null && OrderFlow.HasDesigner(order) =>
                new TeamStep("designer", "Choose a designer", "The designer gets an email about the new job."),
            OrderStatus.BalanceDue when order.DeliveryCost is null =>
                new TeamStep("balance", "Request the balance", "The customer gets an email with the balance, delivery included, and a link to pay."),
            OrderStatus.ReadyToPrint => new TeamStep("status", "Mark as printing", "The customer gets an email that printing has started.", OrderStatus.Printing),
            OrderStatus.Printing => new TeamStep("status", "Mark as sent", "The customer gets an email that the order is on its way.", OrderStatus.Sent),
            OrderStatus.Sent => new TeamStep("status", "Mark as completed", "The customer gets an email that the order is complete.", OrderStatus.Completed),
            _ => null
        };
        return step is null ? null : new { step.Action, step.Label, step.Email, to = step.To?.ToString(), step.Note };
    }
}
