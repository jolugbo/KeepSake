using Microsoft.AspNetCore.Identity;

namespace KeepSake.Domain;

public abstract class BaseEntity
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? UpdatedAt { get; set; }
}

public sealed class ApplicationUser : IdentityUser
{
    public string FullName { get; set; } = string.Empty;
}

public sealed class SiteSetting
{
    public string Key { get; set; } = string.Empty;
    public string Value { get; set; } = string.Empty;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

public enum EventStatus { Draft, Published, Completed, Cancelled }
public enum ProductType { PreEventMagazine, PostEventMagazine, HardcoverPhotobook, TravelBook }
public enum OrderStatus { PendingDeposit, DepositPaid, BalancePending, Paid, InProduction, ReadyForPrint, Completed, Cancelled }
public enum PaymentStatus { Pending, Successful, Failed, Refunded }
public enum PaymentPurpose { Deposit, Balance, GuestOrder }
public enum ProofStatus { Uploaded, Approved, RevisionRequested }
public enum PhotoStatus { Pending, Approved, Rejected }
public enum PrintFileStatus { Pending, Generated, Failed }

public sealed class Event : BaseEntity
{
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public DateTime EventDate { get; set; }
    public DateTime? ContentDeadline { get; set; }
    public DateTime? ProofDeadline { get; set; }
    public EventStatus Status { get; set; }
    public string OwnerId { get; set; } = string.Empty;
    public string GuestCode { get; set; } = Guid.NewGuid().ToString("N")[..10];
    public ICollection<Order> Orders { get; set; } = [];
    public ICollection<Photo> Photos { get; set; } = [];
}

public sealed class Product : BaseEntity
{
    public ProductType Type { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public bool IsActive { get; set; } = true;
    public decimal BasePrice { get; set; }
    public ICollection<PriceRule> PriceRules { get; set; } = [];
}

public sealed class PriceRule : BaseEntity
{
    public Guid ProductId { get; set; }
    public Product? Product { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Parameter { get; set; } = string.Empty;
    public decimal PriceAdjustment { get; set; }
    public bool IsActive { get; set; } = true;
}

public sealed class Cart : BaseEntity
{
    public string? UserId { get; set; }
    public Guid? EventId { get; set; }
    public ICollection<CartItem> Items { get; set; } = [];
}

public sealed class CartItem : BaseEntity
{
    public Guid CartId { get; set; }
    public Guid ProductId { get; set; }
    public int Quantity { get; set; }
    public decimal UnitPrice { get; set; }
}

public sealed class Order : BaseEntity
{
    public string OrderNumber { get; set; } = $"KS-{DateTime.UtcNow:yyyyMMdd}-{Guid.NewGuid():N}".Substring(0, 24);
    public string CustomerId { get; set; } = string.Empty;
    public string CustomerName { get; set; } = string.Empty;
    public string CustomerEmail { get; set; } = string.Empty;
    public string? CustomerPhone { get; set; }
    public string? TrackingTokenHash { get; set; }
    public string? EventName { get; set; }
    public DateTime? EventDate { get; set; }
    public string? DeliveryAddress { get; set; }
    public string? DeliveryCity { get; set; }
    public string? DeliveryState { get; set; }
    public string? DeliveryPostalCode { get; set; }
    public string? DeliveryCountry { get; set; }
    public Guid? EventId { get; set; }
    public Event? Event { get; set; }
    public OrderStatus Status { get; set; } = OrderStatus.PendingDeposit;
    public decimal Subtotal { get; set; }
    public decimal DiscountAmount { get; set; }
    public decimal TotalAmount { get; set; }
    public decimal DepositAmount { get; set; }
    public decimal BalanceAmount { get; set; }
    public bool GuestOrder { get; set; }
    public ICollection<OrderItem> Items { get; set; } = [];
    public ICollection<Payment> Payments { get; set; } = [];
    public ICollection<Proof> Proofs { get; set; } = [];
}

public sealed class OrderItem : BaseEntity
{
    public Guid OrderId { get; set; }
    public Guid ProductId { get; set; }
    public string ProductName { get; set; } = string.Empty;
    public int Quantity { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal LineTotal { get; set; }
    public string OptionsJson { get; set; } = "[]";
}

public sealed class Payment : BaseEntity
{
    public Guid OrderId { get; set; }
    public Order? Order { get; set; }
    public string? Reference { get; set; }
    public string? AuthorizationUrl { get; set; }
    public decimal Amount { get; set; }
    public PaymentStatus Status { get; set; }
    public PaymentPurpose Purpose { get; set; }
    public string? ProviderPayload { get; set; }
    public string Currency { get; set; } = "NGN";
}

public sealed class Photo : BaseEntity
{
    public Guid EventId { get; set; }
    public string UploaderId { get; set; } = string.Empty;
    public string FileUrl { get; set; } = string.Empty;
    public string FileName { get; set; } = string.Empty;
    public int? Width { get; set; }
    public int? Height { get; set; }
    public bool GuestUploaded { get; set; }
    public PhotoStatus Status { get; set; } = PhotoStatus.Pending;
    public string? RejectionReason { get; set; }
}

public sealed class Proof : BaseEntity
{
    public Guid OrderId { get; set; }
    public int RevisionNumber { get; set; }
    public string FileUrl { get; set; } = string.Empty;
    public string? GeneralComment { get; set; }
    public ProofStatus Status { get; set; } = ProofStatus.Uploaded;
    public string DesignerId { get; set; } = string.Empty;
}

public sealed class PrintFile : BaseEntity
{
    public Guid OrderId { get; set; }
    public string FileUrl { get; set; } = string.Empty;
    public PrintFileStatus Status { get; set; }
    public string? ValidationResult { get; set; }
}

public sealed class TravelBook : BaseEntity
{
    public Guid OrderId { get; set; }
    public string Title { get; set; } = "My Travel Book";
    public string TemplateName { get; set; } = "Classic";
    public ICollection<TravelBookPage> Pages { get; set; } = [];
}

public sealed class TravelBookPage : BaseEntity
{
    public Guid TravelBookId { get; set; }
    public int PageNumber { get; set; }
    public string LayoutJson { get; set; } = "{}";
}
