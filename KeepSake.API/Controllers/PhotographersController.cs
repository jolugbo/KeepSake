using System.ComponentModel.DataAnnotations;
using System.Security.Cryptography;
using KeepSake.API.Services;
using KeepSake.Domain;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;

namespace KeepSake.API.Controllers;

/// <summary>Private upload links for photographers. The link's token travels in a header, so it stays out of request logs.</summary>
[ApiController]
[Route("api/v1/photographers")]
[Authorize]
public sealed class PhotographersController(
    KeepSakeDbContext db,
    PhotoLibrary library,
    PhotoIntake intake,
    NotificationService notifications) : ControllerBase
{
    private const int MaxPhotosPerLink = 500;
    private const int MaxLinksPerDay = 20;
    private const int LinkDays = 60;
    private const string LinkClosed = "This upload link is no longer active. Ask the person who sent it for a new one.";

    public sealed record InviteRequest(string? Name, string? Email);
    private sealed record Target(PhotographerInvite Invite, Event? Event, Order? Order)
    {
        public string Name => Event?.Name ?? (string.IsNullOrWhiteSpace(Order!.EventName) ? $"order {Order.OrderNumber}" : Order.EventName);
    }

    [HttpGet("events/{id:guid}")]
    public Task<IActionResult> ListForEvent(Guid id, CancellationToken token) => ListAsync(id, null, token);

    [AllowAnonymous]
    [HttpGet("orders/{id:guid}")]
    public Task<IActionResult> ListForOrder(Guid id, CancellationToken token) => ListAsync(null, id, token);

    /// <summary>Creates a link for an event's library. The token is only returned here; it cannot be read again later.</summary>
    [HttpPost("events/{id:guid}")]
    public Task<IActionResult> InviteToEvent(Guid id, InviteRequest request, CancellationToken token) => InviteAsync(id, null, request, token);

    /// <summary>Creates a link for one order's photos. The token is only returned here; it cannot be read again later.</summary>
    [AllowAnonymous]
    [HttpPost("orders/{id:guid}")]
    public Task<IActionResult> InviteToOrder(Guid id, InviteRequest request, CancellationToken token) => InviteAsync(null, id, request, token);

    /// <summary>Turns a link off. Photos already uploaded with it stay.</summary>
    [AllowAnonymous]
    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Revoke(Guid id, CancellationToken token)
    {
        var invite = await db.PhotographerInvites.FindAsync([id], token);
        if (invite is null || !await library.CanManageAsync(User, invite.EventId, invite.OrderId, token)) return NotFound();
        invite.RevokedAt ??= DateTime.UtcNow;
        await db.SaveChangesAsync(token);
        return NoContent();
    }

    [AllowAnonymous]
    [HttpGet("upload")]
    [EnableRateLimiting("photographer-upload")]
    public async Task<IActionResult> Open([FromHeader(Name = "X-Upload-Token")] string? uploadToken, CancellationToken token)
    {
        if (await FindAsync(uploadToken, token) is not { } target) return NotFound(LinkClosed);
        var uploaded = await db.Photos.CountAsync(x => x.PhotographerInviteId == target.Invite.Id, token);
        return Ok(new { target.Name, target.Invite.PhotographerName, target.Invite.ExpiresAt, uploaded, limit = MaxPhotosPerLink });
    }

    [AllowAnonymous]
    [HttpPost("upload")]
    [EnableRateLimiting("photographer-upload")]
    [RequestSizeLimit(PhotoIntake.MaxRequestBytes)]
    [Consumes("multipart/form-data")]
    public async Task<IActionResult> Upload([FromHeader(Name = "X-Upload-Token")] string? uploadToken,
        IFormFile? uploadFile, IFormFile? preview, CancellationToken token)
    {
        if (await FindAsync(uploadToken, token) is not { } target) return NotFound(LinkClosed);
        var (invite, item, order) = target;
        if (await db.Photos.CountAsync(x => x.PhotographerInviteId == invite.Id, token) >= MaxPhotosPerLink)
            return Conflict($"This link is full. It accepts up to {MaxPhotosPerLink} photos.");
        if (await db.Photos.CountAsync(x => x.IsPrivate && (item != null ? x.EventId == invite.EventId : x.OrderId == invite.OrderId), token) >= PhotoIntake.MaxPhotosPerLibrary)
            return Conflict($"This library is full. It holds up to {PhotoIntake.MaxPhotosPerLibrary} photos.");
        var (photo, error) = await intake.SaveAsync(uploadFile, preview, null, "photographer", false, token);
        if (photo is null) return BadRequest(error);
        photo.EventId = invite.EventId;
        photo.OrderId = invite.OrderId;
        photo.PhotographerInviteId = invite.Id;
        photo.PhotographerName = invite.PhotographerName;

        if (item is not null)
        {
            var owner = await db.Users.AsNoTracking().FirstOrDefaultAsync(user => user.Id == item.OwnerId, token);
            await notifications.PhotographerUploadingAsync(target.Name, invite.PhotographerName, owner?.Email, owner?.FullName, null, token);
            await intake.AnnounceToEventDesignersAsync(item, invite.PhotographerName, token);
        }
        else
        {
            await notifications.PhotographerUploadingAsync(target.Name, invite.PhotographerName, order!.CustomerEmail, order.CustomerName, order.Id, token);
            await intake.AnnounceToOrderDesignerAsync(order, invite.PhotographerName, token);
        }
        await db.SaveChangesAsync(token);
        return StatusCode(StatusCodes.Status201Created, new { photo.Id, photo.FileName });
    }

    private async Task<IActionResult> ListAsync(Guid? eventId, Guid? orderId, CancellationToken token)
    {
        if (!await library.CanManageAsync(User, eventId, orderId, token)) return NotFound();
        var now = DateTime.UtcNow;
        return Ok(await db.PhotographerInvites.AsNoTracking().Where(x => x.EventId == eventId && x.OrderId == orderId && x.RevokedAt == null)
            .OrderByDescending(x => x.CreatedAt)
            .Select(x => new
            {
                x.Id, x.PhotographerName, x.Email, x.CreatedAt, x.ExpiresAt, expired = x.ExpiresAt <= now,
                uploaded = db.Photos.Count(photo => photo.PhotographerInviteId == x.Id)
            }).ToListAsync(token));
    }

    private async Task<IActionResult> InviteAsync(Guid? eventId, Guid? orderId, InviteRequest request, CancellationToken token)
    {
        if (!await library.CanManageAsync(User, eventId, orderId, token)) return NotFound();
        var name = request.Name?.Trim();
        var email = string.IsNullOrWhiteSpace(request.Email) ? null : request.Email.Trim();
        if (string.IsNullOrWhiteSpace(name) || name.Length > 100) return BadRequest("Enter the photographer's name, up to 100 characters.");
        if (email is not null && (email.Length > 254 || !new EmailAddressAttribute().IsValid(email))) return BadRequest("Enter a valid email address, or leave it empty.");
        var item = eventId is null ? null : await db.Events.AsNoTracking().FirstAsync(x => x.Id == eventId, token);
        var order = orderId is null ? null : await db.Orders.AsNoTracking().FirstAsync(x => x.Id == orderId, token);
        if (!IsOpen(item, order)) return Conflict("This event or order is closed.");
        if (order?.Status == OrderStatus.WaitingForDeposit) return Conflict("You can invite a photographer once the deposit is paid.");
        // Each invitation can send an email to an address the customer types, so the number is limited.
        var since = DateTime.UtcNow.AddDays(-1);
        if (await db.PhotographerInvites.CountAsync(x => x.EventId == eventId && x.OrderId == orderId && x.CreatedAt > since, token) >= MaxLinksPerDay)
            return Conflict("You have made many links today. Please try again tomorrow.");

        var uploadToken = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();
        var eventDate = item?.EventDate ?? order?.EventDate;
        var start = eventDate > DateTime.UtcNow ? eventDate.Value : DateTime.UtcNow;
        var invite = new PhotographerInvite
        {
            EventId = eventId,
            OrderId = orderId,
            PhotographerName = name,
            Email = email,
            TokenHash = OrderAccess.Hash(uploadToken),
            ExpiresAt = start.AddDays(LinkDays)
        };
        db.PhotographerInvites.Add(invite);
        if (email is not null)
        {
            var ownerName = order?.CustomerName ?? await db.Users.Where(user => user.Id == item!.OwnerId).Select(user => user.FullName).FirstOrDefaultAsync(token);
            notifications.PhotographerInvited(invite, string.IsNullOrWhiteSpace(ownerName) ? "A DearMemory customer" : ownerName, new Target(invite, item, order).Name, uploadToken);
        }
        await db.SaveChangesAsync(token);
        return StatusCode(StatusCodes.Status201Created, new { invite.Id, invite.PhotographerName, invite.Email, invite.ExpiresAt, uploadToken });
    }

    private async Task<Target?> FindAsync(string? uploadToken, CancellationToken token)
    {
        if (uploadToken?.Length != 64) return null;
        var hash = OrderAccess.Hash(uploadToken);
        var invite = await db.PhotographerInvites.AsNoTracking()
            .FirstOrDefaultAsync(x => x.TokenHash == hash && x.RevokedAt == null && x.ExpiresAt > DateTime.UtcNow, token);
        if (invite is null) return null;
        var item = invite.EventId is null ? null : await db.Events.AsNoTracking().FirstOrDefaultAsync(x => x.Id == invite.EventId, token);
        var order = invite.OrderId is null ? null : await db.Orders.AsNoTracking().FirstOrDefaultAsync(x => x.Id == invite.OrderId, token);
        return IsOpen(item, order) ? new Target(invite, item, order) : null;
    }

    private static bool IsOpen(Event? item, Order? order) => item is not null
        ? item.Status is not (EventStatus.Completed or EventStatus.Cancelled)
        : order is not null && order.Status is not (OrderStatus.Completed or OrderStatus.Cancelled);
}
