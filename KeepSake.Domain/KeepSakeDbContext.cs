using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace KeepSake.Domain;

public sealed class KeepSakeDbContext(DbContextOptions<KeepSakeDbContext> options)
    : IdentityDbContext<ApplicationUser>(options)
{
    public DbSet<Event> Events => Set<Event>();
    public DbSet<Product> Products => Set<Product>();
    public DbSet<PriceRule> PriceRules => Set<PriceRule>();
    public DbSet<Cart> Carts => Set<Cart>();
    public DbSet<CartItem> CartItems => Set<CartItem>();
    public DbSet<Order> Orders => Set<Order>();
    public DbSet<OrderItem> OrderItems => Set<OrderItem>();
    public DbSet<Payment> Payments => Set<Payment>();
    public DbSet<Photo> Photos => Set<Photo>();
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
        builder.Entity<Order>().HasIndex(x => x.OrderNumber).IsUnique();
        builder.Entity<Order>().HasIndex(x => x.TrackingTokenHash).IsUnique();
        builder.Entity<Order>().Property(x => x.TotalAmount).HasPrecision(18, 2);
        builder.Entity<Order>().Property(x => x.Subtotal).HasPrecision(18, 2);
        builder.Entity<Order>().Property(x => x.DepositAmount).HasPrecision(18, 2);
        builder.Entity<Order>().Property(x => x.BalanceAmount).HasPrecision(18, 2);
        builder.Entity<Product>().Property(x => x.BasePrice).HasPrecision(18, 2);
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

        builder.Entity<Event>().HasMany(x => x.Orders).WithOne(x => x.Event).HasForeignKey(x => x.EventId).OnDelete(DeleteBehavior.SetNull);
        builder.Entity<Photo>().HasOne<Event>().WithMany(x => x.Photos).HasForeignKey(x => x.EventId).OnDelete(DeleteBehavior.Cascade);
        builder.Entity<CartItem>().HasOne<Cart>().WithMany(x => x.Items).HasForeignKey(x => x.CartId).OnDelete(DeleteBehavior.Cascade);
    }
}
