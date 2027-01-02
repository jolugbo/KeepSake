using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace KeepSake.Domain;

public sealed class KeepSakeDbContext(DbContextOptions<KeepSakeDbContext> options)
    : IdentityDbContext<ApplicationUser>(options)
{
    public DbSet<Event> Events => Set<Event>();
    public DbSet<Product> Products => Set<Product>();
    public DbSet<ProductOption> ProductOptions => Set<ProductOption>();
    public DbSet<EmailMessage> EmailMessages => Set<EmailMessage>();
    public DbSet<PriceRule> PriceRules => Set<PriceRule>();
    public DbSet<Cart> Carts => Set<Cart>();
    public DbSet<CartItem> CartItems => Set<CartItem>();
    public DbSet<Order> Orders => Set<Order>();
    public DbSet<OrderItem> OrderItems => Set<OrderItem>();
    public DbSet<OrderLink> OrderLinks => Set<OrderLink>();
    public DbSet<Enquiry> Enquiries => Set<Enquiry>();
    public DbSet<Payment> Payments => Set<Payment>();
    public DbSet<Photo> Photos => Set<Photo>();
    public DbSet<PhotoDocument> PhotoDocuments => Set<PhotoDocument>();
    public DbSet<PhotographerInvite> PhotographerInvites => Set<PhotographerInvite>();
    public DbSet<Proof> Proofs => Set<Proof>();
    public DbSet<PrintFile> PrintFiles => Set<PrintFile>();
    public DbSet<TravelBook> TravelBooks => Set<TravelBook>();
    public DbSet<TravelBookPage> TravelBookPages => Set<TravelBookPage>();
    public DbSet<SiteSetting> SiteSettings => Set<SiteSetting>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);
        builder.Entity<Event>().HasIndex(x => x.GuestCode).IsUnique();
        builder.Entity<Event>().Property(x => x.Name).HasMaxLength(200);
        builder.Entity<Event>().Property(x => x.GuestDiscountPercent).HasPrecision(5, 2);
        builder.Entity<Order>().HasIndex(x => x.OrderNumber).IsUnique();
        builder.Entity<Order>().HasIndex(x => x.TrackingTokenHash).IsUnique();
        builder.Entity<Order>().Property(x => x.TotalAmount).HasPrecision(18, 2);
        builder.Entity<Order>().Property(x => x.Subtotal).HasPrecision(18, 2);
        builder.Entity<Order>().Property(x => x.DepositAmount).HasPrecision(18, 2);
        builder.Entity<Order>().Property(x => x.BalanceAmount).HasPrecision(18, 2);
        builder.Entity<Order>().Property(x => x.DeliveryCost).HasPrecision(18, 2);
        builder.Entity<OrderLink>().HasIndex(x => x.TokenHash).IsUnique();
        builder.Entity<OrderLink>().Property(x => x.TokenHash).HasMaxLength(64);
        builder.Entity<OrderLink>().HasOne<Order>().WithMany().HasForeignKey(x => x.OrderId).OnDelete(DeleteBehavior.Cascade);
        builder.Entity<Proof>().HasOne<OrderItem>().WithMany().HasForeignKey(x => x.OrderItemId).OnDelete(DeleteBehavior.Cascade);
        builder.Entity<OrderItem>().HasIndex(x => x.SourceItemId);
        builder.Entity<Enquiry>().HasIndex(x => x.CreatedAt);
        builder.Entity<Enquiry>().Property(x => x.Name).HasMaxLength(200);
        builder.Entity<Enquiry>().Property(x => x.Email).HasMaxLength(254);
        builder.Entity<Enquiry>().Property(x => x.Phone).HasMaxLength(40);
        builder.Entity<Enquiry>().Property(x => x.ProductName).HasMaxLength(120);
        builder.Entity<Enquiry>().Property(x => x.Message).HasMaxLength(2000);
        builder.Entity<Product>().Property(x => x.BasePrice).HasPrecision(18, 2);
        builder.Entity<Product>().Property(x => x.KindName).HasMaxLength(80);
        builder.Entity<Product>().Property(x => x.Specification).HasMaxLength(300);
        builder.Entity<Product>().Property(x => x.ImageUrl).HasMaxLength(500);
        builder.Entity<Product>().Property(x => x.MinimumQuantity).HasDefaultValue(1);
        builder.Entity<Product>().Property(x => x.MaximumQuantity).HasDefaultValue(100);
        builder.Entity<Product>().HasMany(x => x.Options).WithOne().HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Cascade);
        builder.Entity<ProductOption>().HasIndex(x => new { x.ProductId, x.Key }).IsUnique();
        builder.Entity<ProductOption>().Property(x => x.Key).HasMaxLength(40);
        builder.Entity<ProductOption>().Property(x => x.Name).HasMaxLength(100);
        builder.Entity<ProductOption>().Property(x => x.RegularPrice).HasPrecision(18, 2);
        builder.Entity<ProductOption>().Property(x => x.LaunchPrice).HasPrecision(18, 2);
        builder.Entity<EmailMessage>().HasIndex(x => new { x.Status, x.NextAttemptAt });
        builder.Entity<EmailMessage>().HasIndex(x => x.CreatedAt);
        builder.Entity<EmailMessage>().Property(x => x.Kind).HasMaxLength(60);
        builder.Entity<EmailMessage>().Property(x => x.Recipient).HasMaxLength(254);
        builder.Entity<EmailMessage>().Property(x => x.Subject).HasMaxLength(300);
        builder.Entity<Order>().HasIndex(x => x.DesignerId);
        builder.Entity<PriceRule>().Property(x => x.PriceAdjustment).HasPrecision(18, 2);
        builder.Entity<Payment>().Property(x => x.Amount).HasPrecision(18, 2);
        builder.Entity<Payment>().HasIndex(x => x.Reference);
        builder.Entity<Payment>().HasIndex(x => new { x.OrderId, x.Purpose })
            .IsUnique()
            .HasFilter("\"Status\" = 0");
        builder.Entity<CartItem>().Property(x => x.UnitPrice).HasPrecision(18, 2);
        builder.Entity<OrderItem>().Property(x => x.UnitPrice).HasPrecision(18, 2);
        builder.Entity<OrderItem>().Property(x => x.LineTotal).HasPrecision(18, 2);
        builder.Entity<OrderItem>().Property(x => x.OptionsJson).HasColumnType("jsonb");
        builder.Entity<SiteSetting>().HasKey(x => x.Key);
        builder.Entity<SiteSetting>().Property(x => x.Key).HasMaxLength(100);
        builder.Entity<SiteSetting>().Property(x => x.Value).HasMaxLength(100);
        builder.Entity<TravelBook>().HasIndex(x => x.OrderId).IsUnique();
        builder.Entity<TravelBookPage>().HasIndex(x => new { x.TravelBookId, x.PageNumber }).IsUnique();

        builder.Entity<Event>().HasMany(x => x.Orders).WithOne(x => x.Event).HasForeignKey(x => x.EventId).OnDelete(DeleteBehavior.SetNull);
        builder.Entity<Photo>().HasOne<Event>().WithMany(x => x.Photos).HasForeignKey(x => x.EventId).OnDelete(DeleteBehavior.Cascade);
        builder.Entity<Photo>().HasOne<Order>().WithMany().HasForeignKey(x => x.OrderId).OnDelete(DeleteBehavior.Cascade);
        builder.Entity<Photo>().Property(x => x.PhotographerName).HasMaxLength(100);
        builder.Entity<Photo>().HasIndex(x => x.PhotographerInviteId);
        builder.Entity<PhotoDocument>().HasOne<Event>().WithMany().HasForeignKey(x => x.EventId).OnDelete(DeleteBehavior.Cascade);
        builder.Entity<PhotoDocument>().HasOne<Order>().WithMany().HasForeignKey(x => x.OrderId).OnDelete(DeleteBehavior.Cascade);
        builder.Entity<PhotoDocument>().Property(x => x.FileName).HasMaxLength(200);
        builder.Entity<PhotoDocument>().Property(x => x.Note).HasMaxLength(4000);
        builder.Entity<PhotographerInvite>().HasIndex(x => x.TokenHash).IsUnique();
        builder.Entity<PhotographerInvite>().Property(x => x.TokenHash).HasMaxLength(64);
        builder.Entity<PhotographerInvite>().Property(x => x.PhotographerName).HasMaxLength(100);
        builder.Entity<PhotographerInvite>().Property(x => x.Email).HasMaxLength(254);
        builder.Entity<PhotographerInvite>().HasOne<Event>().WithMany().HasForeignKey(x => x.EventId).OnDelete(DeleteBehavior.Cascade);
        builder.Entity<PhotographerInvite>().HasOne<Order>().WithMany().HasForeignKey(x => x.OrderId).OnDelete(DeleteBehavior.Cascade);
        builder.Entity<Photo>().Property(x => x.EditNote).HasMaxLength(1000);
        builder.Entity<CartItem>().HasOne<Cart>().WithMany(x => x.Items).HasForeignKey(x => x.CartId).OnDelete(DeleteBehavior.Cascade);
    }
}
