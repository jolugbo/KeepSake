using KeepSake.Domain;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace KeepSake.API.Controllers;

[ApiController]
[Route("api/v1/photos")]
[Authorize]
public sealed class PhotosController(KeepSakeDbContext db) : ControllerBase
{
    public sealed record PhotoRequest(string FileUrl, string FileName, int? Width, int? Height, bool GuestUploaded);

    [HttpGet("events/{eventId:guid}")]
    public async Task<IActionResult> GetForEvent(Guid eventId, [FromQuery] PhotoStatus? status) =>
        Ok(await db.Photos.Where(x => x.EventId == eventId &&
            (!status.HasValue || x.Status == status)).ToListAsync());

    [AllowAnonymous]
    [HttpPost("events/{eventId:guid}")]
    public async Task<IActionResult> Upload(Guid eventId, PhotoRequest request)
    {
        if (!await db.Events.AnyAsync(x => x.Id == eventId)) return NotFound("Event not found.");
        var tooSmall = request.Width is < 1500 || request.Height is < 1500;
        var photo = new Photo
        {
            EventId = eventId,
            UploaderId = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value ?? "guest",
            FileUrl = request.FileUrl,
            FileName = request.FileName,
            Width = request.Width,
            Height = request.Height,
            GuestUploaded = request.GuestUploaded,
            Status = tooSmall ? PhotoStatus.Rejected : PhotoStatus.Pending,
            RejectionReason = tooSmall ? "Image resolution is too small for print." : null
        };
        db.Photos.Add(photo);
        await db.SaveChangesAsync();
        return Created($"/api/v1/photos/{photo.Id}", photo);
    }

    [HttpPost("{id:guid}/approval")]
    [Authorize(Roles = "SuperAdmin,Admin,Owner")]
    public async Task<IActionResult> SetApproval(Guid id, [FromQuery] bool approved)
    {
        var photo = await db.Photos.FindAsync(id);
        if (photo is null) return NotFound();
        photo.Status = approved ? PhotoStatus.Approved : PhotoStatus.Rejected;
        if (!approved) photo.RejectionReason = "Rejected by event owner.";
        await db.SaveChangesAsync();
        return Ok(photo);
    }
}
