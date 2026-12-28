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
public enum ProductType { PreEventMagazine, PostEventMagazine, HardcoverPhotobook, TravelBook, Other }
public enum OrderStatus { PendingDeposit, DepositPaid, BalancePending, Paid, InProduction, ReadyForPrint, Completed, Cancelled }
public enum PaymentStatus { Pending, Successful, Failed, Refunded }
public enum PaymentPurpose { Deposit, Balance, GuestOrder }
public enum ProofStatus { Uploaded, Approved, RevisionRequested }
public enum PhotoStatus { Pending, Approved, Rejected }
public enum PrintFileStatus { Pending, Generated, Failed }
public enum EmailStatus { Pending, Sent, Failed }
public enum TravelBookStatus { Draft, SubmittedForPrint }

public sealed class Event : BaseEntity
{
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public DateTime EventDate { get; set; }
    public DateTime? ContentDeadline { get; set; }
    public DateTime? ProofDeadline { get; set; }
    public EventStatus Status { get; set; }
    public string OwnerId { get; set; } = string.Empty;
    public string GuestCode { get; set; } = Guid.NewGuid().ToString("N");
    public decimal GuestDiscountPercent { get; set; } = 10m;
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
    /// <summary>The kind of keepsake shown to customers, such as "Event calendar".</summary>
    public string? KindName { get; set; }
    public string? Specification { get; set; }
    public string? ImageUrl { get; set; }
    public int MinimumQuantity { get; set; } = 1;
    public int MaximumQuantity { get; set; } = 100;
    public ICollection<ProductOption> Options { get; set; } = [];
    public ICollection<PriceRule> PriceRules { get; set; } = [];
}

/// <summary>One orderable choice of a product (a page count, size or edition) with its price.</summary>
public sealed class ProductOption : BaseEntity
{
    public Guid ProductId { get; set; }
    public string Key { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public int? PageCount { get; set; }
    public decimal RegularPrice { get; set; }
    public decimal? LaunchPrice { get; set; }
    public int SortOrder { get; set; }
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
    public string? DesignerId { get; set; }
    /// <summary>Wording from the customer for the designer: their story, names, order of events and messages.</summary>
    public string? ContentText { get; set; }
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

/// <summary>A photo in an event's library, or sent with one order. It has an EventId or an OrderId, never both.</summary>
public sealed class Photo : BaseEntity
{
    public Guid? EventId { get; set; }
    public Guid? OrderId { get; set; }
    public string UploaderId { get; set; } = string.Empty;
    public string FileUrl { get; set; } = string.Empty;
    public string FileName { get; set; } = string.Empty;
    public int? Width { get; set; }
    public int? Height { get; set; }
    public bool GuestUploaded { get; set; }
    public PhotoStatus Status { get; set; } = PhotoStatus.Pending;
    public string? RejectionReason { get; set; }
    /// <summary>Uploaded by the owner for the designer. The file is served after an access check and never shown on the guest page.</summary>
    public bool IsPrivate { get; set; }
    public long? FileSize { get; set; }
    public string? PreviewFile { get; set; }
    /// <summary>What the owner wants done to the photo.</summary>
    public string? EditNote { get; set; }
    public DateTime? EditRequestedAt { get; set; }
    /// <summary>The edited version, saved by the designer or the customer. The original file is never changed.</summary>
    public string? EditedFile { get; set; }
    public string? EditedPreviewFile { get; set; }
    public string? EditLayoutJson { get; set; }
    public DateTime? EditedAt { get; set; }
    public string? EditedById { get; set; }
    public bool EditedByCustomer { get; set; }
    public Guid? PhotographerInviteId { get; set; }
    public string? PhotographerName { get; set; }
}

/// <summary>A private upload link for a photographer, for one event or one order. Only a hash of the link's token is kept.</summary>
public sealed class PhotographerInvite : BaseEntity
{
    public Guid? EventId { get; set; }
    public Guid? OrderId { get; set; }
    public string PhotographerName { get; set; } = string.Empty;
    public string? Email { get; set; }
    public string TokenHash { get; set; } = string.Empty;
    public DateTime ExpiresAt { get; set; }
    public DateTime? RevokedAt { get; set; }
}

public sealed class Proof : BaseEntity
{
    public Guid OrderId { get; set; }
    public int RevisionNumber { get; set; }
    public string FileUrl { get; set; } = string.Empty;
    public string? DesignerNote { get; set; }
    public string? GeneralComment { get; set; }
    public string? FileName { get; set; }
    public DateTime? DecidedAt { get; set; }
    public ProofStatus Status { get; set; } = ProofStatus.Uploaded;
    public string DesignerId { get; set; } = string.Empty;
}

/// <summary>An email waiting to be sent, or the record of one that was. Bodies are cleared after sending.</summary>
public sealed class EmailMessage : BaseEntity
{
    public string Kind { get; set; } = string.Empty;
    public string Recipient { get; set; } = string.Empty;
    public string Subject { get; set; } = string.Empty;
    public string? HtmlBody { get; set; }
    public string? TextBody { get; set; }
    public EmailStatus Status { get; set; }
    public int Attempts { get; set; }
    public DateTime NextAttemptAt { get; set; } = DateTime.UtcNow;
    public DateTime? SentAt { get; set; }
    public string? LastError { get; set; }
    public string? ServerResponse { get; set; }
    public Guid? OrderId { get; set; }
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
    public int PageCount { get; set; } = 24;
    public TravelBookStatus Status { get; set; } = TravelBookStatus.Draft;
    public DateTime? SubmittedAt { get; set; }
    public ICollection<TravelBookPage> Pages { get; set; } = [];
}

public sealed class TravelBookPage : BaseEntity
{
    public Guid TravelBookId { get; set; }
    public int PageNumber { get; set; }
    public string LayoutJson { get; set; } = "{}";
}
