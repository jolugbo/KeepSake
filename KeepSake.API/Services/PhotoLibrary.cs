using System.Security.Claims;
using KeepSake.Domain;
using Microsoft.EntityFrameworkCore;

namespace KeepSake.API.Services;

/// <summary>Decides which photos belong to an order's design job, and how a photo is described to the website.</summary>
public sealed class PhotoLibrary(KeepSakeDbContext db, OrderAccess access)
{
    /// <summary>
    /// The photos a designer works from: those sent with the order, and the approved photos of the event it is linked to.
    /// The event owner's own uploads are only included when the order is the owner's, never for a guest's order.
    /// </summary>
    public async Task<List<Photo>> ForOrderAsync(Order order, CancellationToken token)
    {
        var ownerOrder = await IsOwnersOrderAsync(order, token);
        return await db.Photos.AsNoTracking()
            .Where(x => x.OrderId == order.Id || (order.EventId != null && x.EventId == order.EventId &&
                x.Status == PhotoStatus.Approved && (ownerOrder || !x.IsPrivate)))
            .OrderByDescending(x => x.CreatedAt).ToListAsync(token);
    }

    /// <summary>The Word documents sent with the order, and those of the linked event when the order is its owner's.</summary>
    public async Task<List<PhotoDocument>> DocumentsForOrderAsync(Order order, CancellationToken token)
    {
        var ownerOrder = await IsOwnersOrderAsync(order, token);
        return await db.PhotoDocuments.AsNoTracking()
            .Where(x => x.OrderId == order.Id || (ownerOrder && x.EventId == order.EventId))
            .OrderByDescending(x => x.CreatedAt).ToListAsync(token);
    }

    private async Task<bool> IsOwnersOrderAsync(Order order, CancellationToken token) =>
        order.EventId.HasValue && order.CustomerId.Length > 0 &&
        await db.Events.AnyAsync(x => x.Id == order.EventId && x.OwnerId == order.CustomerId, token);

    /// <summary>
    /// True until the customer has paid something. They can edit photos before that, but not download the result.
    /// For an event's library, any order its owner linked to the event counts.
    /// </summary>
    public async Task<bool> EditsLockedAsync(Guid? eventId, Guid? orderId, CancellationToken token) =>
        !await db.Orders.AnyAsync(order =>
            (orderId != null ? order.Id == orderId
                : order.EventId == eventId && order.CustomerId != "" && db.Events.Any(item => item.Id == eventId && item.OwnerId == order.CustomerId)) &&
            order.Payments.Any(payment => payment.Status == PaymentStatus.Successful), token);

    /// <summary>The designer's active orders that this photo belongs to.</summary>
    public IQueryable<Order> DesignJobs(Photo photo) => db.Orders.Where(order =>
        order.DesignerId != null && order.Status != OrderStatus.Cancelled &&
        (photo.OrderId == order.Id || (photo.EventId != null && photo.EventId == order.EventId &&
            photo.Status == PhotoStatus.Approved &&
            (!photo.IsPrivate || (order.CustomerId != "" && db.Events.Any(item => item.Id == order.EventId && item.OwnerId == order.CustomerId))))));

    /// <summary>Admins manage every library, owners their events', and customers their orders', signed in or with the order's private link.</summary>
    public async Task<bool> CanManageAsync(ClaimsPrincipal user, Guid? eventId, Guid? orderId, CancellationToken token)
    {
        var admin = user.IsInRole("SuperAdmin") || user.IsInRole("Admin");
        var userId = user.FindFirstValue(ClaimTypes.NameIdentifier) ?? "";
        if (eventId.HasValue)
            return (admin || userId.Length > 0) && await db.Events.AnyAsync(item => item.Id == eventId && (admin || item.OwnerId == userId), token);
        return await db.Orders.AsNoTracking().FirstOrDefaultAsync(order => order.Id == orderId, token) is { } found &&
            (admin || await access.CanOpenAsync(found, token));
    }

    public static bool NeedsEditing(Photo photo) =>
        photo.EditRequestedAt.HasValue && (photo.EditedAt is null || photo.EditedAt < photo.EditRequestedAt);

    public static object ToResponse(PhotoDocument document) => new
    {
        document.Id,
        document.EventId,
        document.OrderId,
        document.FileName,
        document.FileSize,
        document.Note,
        document.CreatedAt
    };

    public static object ToResponse(Photo photo) => ToResponse(photo, false);

    /// <summary>Set editsLocked when the reader is a customer who has not paid anything yet.</summary>
    public static object ToResponse(Photo photo, bool editsLocked) => new
    {
        photo.Id,
        photo.EventId,
        photo.OrderId,
        fileUrl = photo.IsPrivate ? $"/api/v1/photos/{photo.Id}/file" : photo.FileUrl,
        photo.FileName,
        photo.Width,
        photo.Height,
        photo.FileSize,
        photo.GuestUploaded,
        photo.PhotographerName,
        photo.Status,
        photo.RejectionReason,
        photo.CreatedAt,
        photo.EditNote,
        needsEditing = NeedsEditing(photo),
        photo.EditedAt,
        photo.EditedByCustomer,
        editsLocked
    };
}
