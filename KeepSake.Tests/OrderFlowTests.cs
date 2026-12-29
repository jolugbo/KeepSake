using KeepSake.API.Services;
using KeepSake.Domain;

namespace KeepSake.Tests;

/// <summary>When an order is paid, what is still owed, and which step it belongs in.</summary>
public sealed class OrderFlowTests
{
    private static Order NewOrder(decimal balance = 37500m, decimal? delivery = null, DesignKind kind = DesignKind.Designer) => new()
    {
        Status = OrderStatus.WaitingForDeposit,
        TotalAmount = balance * 2,
        DepositAmount = balance,
        BalanceAmount = balance,
        DeliveryCost = delivery,
        Items = [new OrderItem { Id = Guid.NewGuid(), DesignKind = kind }]
    };

    private static void Pay(Order order, PaymentPurpose purpose, decimal amount, PaymentStatus status = PaymentStatus.Successful) =>
        order.Payments.Add(new Payment { Purpose = purpose, Amount = amount, Status = status });

    private static void Proof(Order order, ProofStatus status, int revision = 1) =>
        order.Proofs.Add(new Proof { OrderItemId = order.Items.First().Id, Status = status, RevisionNumber = revision });

    [Fact]
    public void Only_a_successful_payment_counts_as_the_deposit()
    {
        var order = NewOrder();
        Pay(order, PaymentPurpose.Deposit, 37500m, PaymentStatus.Pending);
        Pay(order, PaymentPurpose.Deposit, 37500m, PaymentStatus.Failed);
        Assert.False(OrderFlow.DepositPaid(order));
        Pay(order, PaymentPurpose.Deposit, 37500m);
        Assert.True(OrderFlow.DepositPaid(order));
    }

    [Fact]
    public void The_balance_includes_delivery_once_it_is_known_and_never_goes_below_zero()
    {
        var order = NewOrder(balance: 37500m, delivery: 3000m);
        Assert.Equal(40500m, OrderFlow.BalanceToPay(order));
        Pay(order, PaymentPurpose.Balance, 40500m);
        Assert.Equal(0m, OrderFlow.BalanceToPay(order));
        Pay(order, PaymentPurpose.Balance, 100m);
        Assert.Equal(0m, OrderFlow.BalanceToPay(order));
    }

    [Fact]
    public void The_balance_is_not_paid_until_the_delivery_cost_has_been_set()
    {
        var order = NewOrder(balance: 37500m, delivery: null);
        Pay(order, PaymentPurpose.Balance, 37500m);
        Assert.False(OrderFlow.BalancePaid(order));
        order.DeliveryCost = 0m;
        Assert.True(OrderFlow.BalancePaid(order));
    }

    [Fact]
    public void A_correction_to_the_delivery_cost_reopens_the_balance()
    {
        var order = NewOrder(balance: 37500m, delivery: 3000m);
        Pay(order, PaymentPurpose.Balance, 40500m);
        Assert.True(OrderFlow.BalancePaid(order));
        order.DeliveryCost = 5000m;
        Assert.False(OrderFlow.BalancePaid(order));
        Assert.Equal(2000m, OrderFlow.BalanceToPay(order));
    }

    [Fact]
    public void An_order_stays_waiting_until_the_deposit_is_paid()
    {
        var order = NewOrder();
        OrderFlow.Settle(order, null);
        Assert.Equal(OrderStatus.WaitingForDeposit, order.Status);
        Pay(order, PaymentPurpose.Deposit, 37500m);
        OrderFlow.Settle(order, null);
        Assert.Equal(OrderStatus.WaitingForContent, order.Status);
    }

    [Fact]
    public void An_uploaded_proof_puts_the_order_in_proof_review()
    {
        var order = NewOrder();
        Pay(order, PaymentPurpose.Deposit, 37500m);
        Proof(order, ProofStatus.Uploaded);
        OrderFlow.Settle(order, null);
        Assert.Equal(OrderStatus.ProofReview, order.Status);
    }

    [Fact]
    public void An_approved_design_asks_for_the_balance_and_then_is_ready_to_print()
    {
        var order = NewOrder(delivery: 3000m);
        Pay(order, PaymentPurpose.Deposit, 37500m);
        Proof(order, ProofStatus.Approved);
        OrderFlow.Settle(order, null);
        Assert.Equal(OrderStatus.BalanceDue, order.Status);

        Pay(order, PaymentPurpose.Balance, 40500m);
        OrderFlow.Settle(order, null);
        Assert.Equal(OrderStatus.ReadyToPrint, order.Status);
    }

    [Fact]
    public void Only_the_newest_proof_decides_so_a_new_revision_reopens_the_design()
    {
        var order = NewOrder();
        Pay(order, PaymentPurpose.Deposit, 37500m);
        Proof(order, ProofStatus.RevisionRequested, revision: 1);
        Proof(order, ProofStatus.Uploaded, revision: 2);
        Assert.False(OrderFlow.IsDesigned(order, null));
        OrderFlow.Settle(order, null);
        Assert.Equal(OrderStatus.ProofReview, order.Status);
    }

    [Fact]
    public void A_Travel_Book_is_designed_only_once_the_customer_has_sent_it_for_print()
    {
        var order = NewOrder(kind: DesignKind.Customer);
        Assert.False(OrderFlow.IsDesigned(order, new TravelBook { Status = TravelBookStatus.Draft }));
        Assert.True(OrderFlow.IsDesigned(order, new TravelBook { Status = TravelBookStatus.SubmittedForPrint }));
    }

    [Fact]
    public void An_order_that_is_printing_is_never_moved_back_by_a_payment()
    {
        var order = NewOrder();
        order.Status = OrderStatus.Printing;
        Pay(order, PaymentPurpose.Deposit, 37500m);
        OrderFlow.Settle(order, null);
        Assert.Equal(OrderStatus.Printing, order.Status);
    }
}
