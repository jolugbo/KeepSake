using System.Security.Claims;
using KeepSake.API.Services;
using KeepSake.Domain;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Globalization;

namespace KeepSake.API.Controllers;

[ApiController]
[Route("api/v1/events")]
[Authorize]
public sealed class EventsController(KeepSakeDbContext db, NotificationService notifications, EventCopies copies) : ControllerBase
{
    public sealed record EventRequest(string Name, string? Description, DateTime EventDate,
        DateTime? ContentDeadline, DateTime? ProofDeadline);

    private bool IsStaff => User.IsInRole("SuperAdmin") || User.IsInRole("Admin");
    private string UserId => User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "";

    /// <summary>Admins see every event. Everyone else sees only the events they own.</summary>
    [HttpGet]
    public async Task<IActionResult> GetAll([FromQuery] EventStatus? status)
    {
        var (staff, userId) = (IsStaff, UserId);
        return Ok(await db.Events.AsNoTracking()
            .Where(x => (staff || x.OwnerId == userId) && (!status.HasValue || x.Status == status))
            .OrderByDescending(x => x.EventDate).ToListAsync());
    }

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Get(Guid id) =>
        await db.Events.FindAsync(id) is { } item && (IsStaff || item.OwnerId == UserId) ? Ok(item) : NotFound();

    [HttpPost]
    [Authorize(Roles = "SuperAdmin,Admin,Owner")]
    public async Task<IActionResult> Create(EventRequest request)
    {
        var discountSetting = await db.SiteSettings.AsNoTracking()
            .FirstOrDefaultAsync(setting => setting.Key == "guest.defaultDiscountPercent");
        var defaultDiscount = decimal.TryParse(discountSetting?.Value, NumberStyles.Number,
            CultureInfo.InvariantCulture, out var configuredDiscount) ? configuredDiscount : 10m;
        var item = new Event
        {
            Name = request.Name,
            Description = request.Description,
            EventDate = AsUtc(request.EventDate),
            ContentDeadline = AsUtc(request.ContentDeadline),
            ProofDeadline = AsUtc(request.ProofDeadline),
            GuestDiscountPercent = defaultDiscount,
            OwnerId = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value ?? "",
            Status = EventStatus.Draft
        };
        db.Events.Add(item);
        await db.SaveChangesAsync();
        return CreatedAtAction(nameof(Get), new { id = item.Id }, item);
    }

    [HttpPut("{id:guid}")]
    [Authorize(Roles = "SuperAdmin,Admin,Owner")]
    public async Task<IActionResult> Update(Guid id, EventRequest request)
    {
        var item = await db.Events.FindAsync(id);
        if (item is null || (!IsStaff && item.OwnerId != UserId)) return NotFound();
        item.Name = request.Name;
        item.Description = request.Description;
        item.EventDate = AsUtc(request.EventDate);
        item.ContentDeadline = AsUtc(request.ContentDeadline);
        item.ProofDeadline = AsUtc(request.ProofDeadline);
        item.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        return Ok(item);
    }

    [HttpPost("{id:guid}/publish")]
    [Authorize(Roles = "SuperAdmin,Admin")]
    public async Task<IActionResult> Publish(Guid id)
    {
        var item = await db.Events.FindAsync(id);
        if (item is null) return NotFound();
        if (item.Status != EventStatus.Published && await db.Users.FirstOrDefaultAsync(user => user.Id == item.OwnerId) is { } owner)
            notifications.EventPublished(item, owner);
        item.Status = EventStatus.Published;
        await db.SaveChangesAsync();
        return Ok(item);
    }

    [AllowAnonymous]
    [HttpGet("guest/{guestCode}")]
    public async Task<IActionResult> GetGuestPage(string guestCode, CancellationToken cancellationToken)
    {
        var item = await db.Events.AsNoTracking()
            .Where(x => x.GuestCode == guestCode && x.Status == EventStatus.Published)
            .Select(x => new
            {
                x.Id,
                x.Name,
                x.Description,
                x.EventDate,
                x.GuestCode,
                x.GuestDiscountPercent,
                x.OwnerId,
                photos = x.Photos.Where(photo => photo.Status == PhotoStatus.Approved && !photo.IsPrivate)
                    .OrderByDescending(photo => photo.CreatedAt)
                    .Select(photo => new { photo.Id, photo.FileUrl, photo.FileName, photo.CreatedAt })
            })
            .FirstOrDefaultAsync(cancellationToken);
        if (item is null) return NotFound();
        var offers = await copies.ForEventAsync(item.Id, item.OwnerId, cancellationToken);
        var settings = await ProductPricing.GetSettingsAsync(db, cancellationToken);
        return Ok(new
        {
            item.Id,
            item.Name,
            item.Description,
            item.EventDate,
            item.GuestCode,
            item.GuestDiscountPercent,
            item.photos,
            // Copies of the owner's approved designs. Empty until the owner has approved one.
            copies = offers.Select(offer => new
            {
                offer.SourceItemId,
                productId = offer.Product.Id,
                offer.Product.Name,
                offer.Product.Type,
                offer.Product.KindName,
                offer.Product.Description,
                offer.Product.Specification,
                offer.Product.ImageUrl,
                offer.Product.MinimumQuantity,
                offer.Product.MaximumQuantity,
                option = ProductPricing.ToResponses(offer.Product, settings, DateTime.UtcNow).Single(option => option.Key == offer.Option.Key)
            })
        });
    }

    private static DateTime AsUtc(DateTime value) =>
        value.Kind == DateTimeKind.Unspecified ? DateTime.SpecifyKind(value, DateTimeKind.Utc) : value.ToUniversalTime();
    private static DateTime? AsUtc(DateTime? value) => value.HasValue ? AsUtc(value.Value) : null;
}
