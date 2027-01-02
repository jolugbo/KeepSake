using System.Globalization;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using KeepSake.API.Services;
using KeepSake.Domain;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;

namespace KeepSake.API.Controllers;

[ApiController]
[Route("api/v1/photos")]
[Authorize]
public sealed class PhotosController(
    KeepSakeDbContext db,
    LocalPhotoStorage storage,
    PrivatePhotoStorage privateStorage,
    PhotoLibrary library,
    PhotoIntake intake,
    OrderAccess access,
    NotificationService notifications) : ControllerBase
{
    private const long MaxEditedBytes = 100 * 1024 * 1024;
    private const int MaxLayoutBytes = 2 * 1024 * 1024;

    public sealed record PhotoUpdateRequest(string? EditNote, bool NeedsEditing);

    private string UserId => User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "";
    private bool IsAdmin => User.IsInRole("SuperAdmin") || User.IsInRole("Admin");

    [HttpGet("events/{eventId:guid}")]
    public async Task<IActionResult> GetForEvent(Guid eventId, [FromQuery] PhotoStatus? status, CancellationToken cancellationToken)
    {
        if (!await CanManageEventAsync(eventId, cancellationToken)) return NotFound();
        var photos = await db.Photos.AsNoTracking().Where(x => x.EventId == eventId && (!status.HasValue || x.Status == status))
            .OrderByDescending(x => x.CreatedAt).ToListAsync(cancellationToken);
        var documents = await db.PhotoDocuments.AsNoTracking().Where(x => x.EventId == eventId).OrderByDescending(x => x.CreatedAt).ToListAsync(cancellationToken);
        var locked = !IsAdmin && await library.EditsLockedAsync(eventId, null, cancellationToken);
        return Ok(new { photos = photos.Select(photo => PhotoLibrary.ToResponse(photo, locked)), documents = documents.Select(PhotoLibrary.ToResponse) });
    }

    /// <summary>Everything the order's designer works from. Open to the customer, the assigned designer and admins.</summary>
    [AllowAnonymous]
    [HttpGet("orders/{orderId:guid}")]
    public async Task<IActionResult> GetForOrder(Guid orderId, CancellationToken cancellationToken)
    {
        var order = await db.Orders.AsNoTracking().FirstOrDefaultAsync(x => x.Id == orderId, cancellationToken);
        if (order is null || !(IsAdmin || IsAssignedDesigner(order) || await access.CanOpenAsync(order, cancellationToken))) return NotFound();
        var photos = await library.ForOrderAsync(order, cancellationToken);
        var documents = await library.DocumentsForOrderAsync(order, cancellationToken);
        var staff = IsAdmin || IsAssignedDesigner(order);
        // Someone who ordered from another person's event page, or who only has the private link, sees the photos sent with this order.
        if (!staff && !(access.IsCustomer(order) && await db.Events.AnyAsync(x => x.Id == order.EventId && x.OwnerId == order.CustomerId, cancellationToken)))
        {
            photos.RemoveAll(photo => photo.OrderId != order.Id);
            documents.RemoveAll(document => document.OrderId != order.Id);
        }
        var orderLocked = !staff && await library.EditsLockedAsync(null, order.Id, cancellationToken);
        var eventLocked = !staff && order.EventId is { } eventId && await library.EditsLockedAsync(eventId, null, cancellationToken);
        return Ok(new
        {
            order.Id,
            order.OrderNumber,
            order.EventName,
            order.CustomerName,
            order.ContentText,
            photos = photos.Select(photo => PhotoLibrary.ToResponse(photo, photo.OrderId is null ? eventLocked : orderLocked)),
            documents = documents.Select(PhotoLibrary.ToResponse)
        });
    }

    /// <summary>Adds an owner's photo to an event library for the designer. Guests do not see it.</summary>
    [HttpPost("events/{eventId:guid}")]
    [RequestSizeLimit(PhotoIntake.MaxRequestBytes)]
    [Consumes("multipart/form-data")]
    public async Task<IActionResult> UploadToEvent(Guid eventId, IFormFile? uploadFile, IFormFile? preview,
        [FromForm] string? editNote, CancellationToken cancellationToken)
    {
        if (!await CanManageEventAsync(eventId, cancellationToken)) return NotFound();
        var item = await db.Events.AsNoTracking().FirstAsync(x => x.Id == eventId, cancellationToken);
        if (item.Status is EventStatus.Completed or EventStatus.Cancelled) return Conflict("This event is closed.");
        if (await db.Photos.CountAsync(x => x.EventId == eventId && x.IsPrivate, cancellationToken) >= PhotoIntake.MaxPhotosPerLibrary)
            return Conflict($"This library is full. It holds up to {PhotoIntake.MaxPhotosPerLibrary} of your photos.");
        var (photo, error) = await intake.SaveAsync(uploadFile, preview, editNote, UserId, true, cancellationToken);
        if (photo is null) return BadRequest(error);
        photo.EventId = eventId;

        await intake.AnnounceToEventDesignersAsync(item, null, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        return Created($"/api/v1/photos/{photo.Id}/file", await DescribeAsync(photo, cancellationToken));
    }

    /// <summary>Adds a photo to one order, for customers without an event page.</summary>
    [AllowAnonymous]
    [HttpPost("orders/{orderId:guid}")]
    [EnableRateLimiting("order-upload")]
    [RequestSizeLimit(PhotoIntake.MaxRequestBytes)]
    [Consumes("multipart/form-data")]
    public async Task<IActionResult> UploadToOrder(Guid orderId, IFormFile? uploadFile, IFormFile? preview,
        [FromForm] string? editNote, CancellationToken cancellationToken)
    {
        var order = await db.Orders.AsNoTracking().FirstOrDefaultAsync(x => x.Id == orderId, cancellationToken);
        if (order is null || !(IsAdmin || await access.CanOpenAsync(order, cancellationToken))) return NotFound();
        if (OrderFlow.IsClosed(order)) return Conflict("This order is closed.");
        var unpaid = order.Status == OrderStatus.WaitingForDeposit;
        var limit = unpaid ? PhotoIntake.MaxPhotosBeforeDeposit : PhotoIntake.MaxPhotosPerLibrary;
        if (await db.Photos.CountAsync(x => x.OrderId == orderId, cancellationToken) >= limit)
            return Conflict(unpaid ? $"You can add up to {limit} photos before the deposit is paid. Pay the deposit to add more." : $"This order is full. It holds up to {limit} photos.");
        var (photo, error) = await intake.SaveAsync(uploadFile, preview, editNote, UserId.Length > 0 ? UserId : "customer", true, cancellationToken);
        if (photo is null) return BadRequest(error);
        photo.OrderId = orderId;
        await intake.AnnounceToOrderDesignerAsync(order, null, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        return Created($"/api/v1/photos/{photo.Id}/file", await DescribeAsync(photo, cancellationToken));
    }

    /// <summary>Adds a Word document with photos and requests to an event library, for the designer.</summary>
    [HttpPost("events/{eventId:guid}/documents")]
    [RequestSizeLimit(PhotoIntake.MaxDocumentRequestBytes)]
    [Consumes("multipart/form-data")]
    public async Task<IActionResult> UploadDocumentToEvent(Guid eventId, IFormFile? uploadFile, [FromForm] string? note, CancellationToken cancellationToken)
    {
        if (!await CanManageEventAsync(eventId, cancellationToken)) return NotFound();
        var item = await db.Events.AsNoTracking().FirstAsync(x => x.Id == eventId, cancellationToken);
        if (item.Status is EventStatus.Completed or EventStatus.Cancelled) return Conflict("This event is closed.");
        if (await db.PhotoDocuments.CountAsync(x => x.EventId == eventId, cancellationToken) >= PhotoIntake.MaxDocumentsPerLibrary)
            return Conflict($"This library holds up to {PhotoIntake.MaxDocumentsPerLibrary} Word documents. Delete one you no longer need.");
        var (document, error) = await intake.SaveDocumentAsync(uploadFile, note, UserId, cancellationToken);
        if (document is null) return BadRequest(error);
        document.EventId = eventId;
        await intake.AnnounceToEventDesignersAsync(item, null, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        return Created($"/api/v1/photos/documents/{document.Id}/file", PhotoLibrary.ToResponse(document));
    }

    /// <summary>Adds a Word document with photos and requests to one order, for the designer.</summary>
    [AllowAnonymous]
    [HttpPost("orders/{orderId:guid}/documents")]
    [EnableRateLimiting("order-upload")]
    [RequestSizeLimit(PhotoIntake.MaxDocumentRequestBytes)]
    [Consumes("multipart/form-data")]
    public async Task<IActionResult> UploadDocumentToOrder(Guid orderId, IFormFile? uploadFile, [FromForm] string? note, CancellationToken cancellationToken)
    {
        var order = await db.Orders.AsNoTracking().FirstOrDefaultAsync(x => x.Id == orderId, cancellationToken);
        if (order is null || !(IsAdmin || await access.CanOpenAsync(order, cancellationToken))) return NotFound();
        if (OrderFlow.IsClosed(order)) return Conflict("This order is closed.");
        if (await db.PhotoDocuments.CountAsync(x => x.OrderId == orderId, cancellationToken) >= PhotoIntake.MaxDocumentsPerLibrary)
            return Conflict($"This order holds up to {PhotoIntake.MaxDocumentsPerLibrary} Word documents. Delete one you no longer need.");
        var (document, error) = await intake.SaveDocumentAsync(uploadFile, note, UserId.Length > 0 ? UserId : "customer", cancellationToken);
        if (document is null) return BadRequest(error);
        document.OrderId = orderId;
        await intake.AnnounceToOrderDesignerAsync(order, null, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        return Created($"/api/v1/photos/documents/{document.Id}/file", PhotoLibrary.ToResponse(document));
    }

    /// <summary>Downloads a Word document, for the customer, the assigned designer and admins.</summary>
    [AllowAnonymous]
    [HttpGet("documents/{id:guid}/file")]
    public async Task<IActionResult> DownloadDocument(Guid id, CancellationToken cancellationToken)
    {
        var document = await db.PhotoDocuments.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (document is null || !(await library.CanManageAsync(User, document.EventId, document.OrderId, cancellationToken) ||
            await CanDesignFromAsync(document, cancellationToken))) return NotFound();
        if (privateStorage.Open(document.FileUrl) is not { } stream) return NotFound("This document is no longer available.");
        Response.Headers.XContentTypeOptions = "nosniff";
        Response.Headers.CacheControl = "private, no-store";
        return File(stream, UploadedFileType.ContentType(document.FileUrl), document.FileName);
    }

    /// <summary>Deletes a Word document. The photos that came out of it stay.</summary>
    [AllowAnonymous]
    [HttpDelete("documents/{id:guid}")]
    public async Task<IActionResult> DeleteDocument(Guid id, CancellationToken cancellationToken)
    {
        var document = await db.PhotoDocuments.FindAsync([id], cancellationToken);
        if (document is null || !await library.CanManageAsync(User, document.EventId, document.OrderId, cancellationToken)) return NotFound();
        db.PhotoDocuments.Remove(document);
        await db.SaveChangesAsync(cancellationToken);
        privateStorage.Delete(document.FileUrl);
        return NoContent();
    }

    [AllowAnonymous]
    [HttpPost("guest/{guestCode}")]
    [EnableRateLimiting("guest-photo-upload")]
    [RequestSizeLimit(22 * 1024 * 1024)]
    [Consumes("multipart/form-data")]
    public async Task<IActionResult> UploadGuestPhoto(string guestCode, IFormFile? uploadFile, CancellationToken cancellationToken)
    {
        if (uploadFile is null || uploadFile.Length == 0) return BadRequest("Select an image to upload.");
        if (uploadFile.Length > 20 * 1024 * 1024) return BadRequest("Photos must be 20 MB or smaller.");

        var eventItem = await db.Events.FirstOrDefaultAsync(
            item => item.GuestCode == guestCode && item.Status == EventStatus.Published, cancellationToken);
        if (eventItem is null) return NotFound("The published event could not be found.");

        var extension = await UploadedFileType.DetectAsync(uploadFile, false, cancellationToken);
        if (extension is null) return BadRequest("Upload a valid JPEG, PNG, or WebP image.");
        var size = await PhotoIntake.ReadSizeAsync(uploadFile, extension, cancellationToken);
        await using var upload = uploadFile.OpenReadStream();
        var fileUrl = await storage.SaveAsync(upload, extension, cancellationToken);
        var photo = new Photo
        {
            EventId = eventItem.Id,
            UploaderId = "guest",
            FileUrl = fileUrl,
            FileName = PhotoIntake.ShortName(uploadFile),
            FileSize = uploadFile.Length,
            Width = size?.Width,
            Height = size?.Height,
            GuestUploaded = true,
            Status = PhotoStatus.Pending
        };
        db.Photos.Add(photo);
        var owner = await db.Users.FirstOrDefaultAsync(user => user.Id == eventItem.OwnerId, cancellationToken);
        await notifications.GuestPhotoReceivedAsync(eventItem, owner, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        return Created(fileUrl, new { photo.Id, photo.Status, message = "Your photo was submitted for review." });
    }

    [HttpPost("{id:guid}/approval")]
    public async Task<IActionResult> SetApproval(Guid id, [FromQuery] bool approved, CancellationToken cancellationToken)
    {
        var photo = await db.Photos.FindAsync([id], cancellationToken);
        if (photo?.EventId is not { } eventId || !await CanManageEventAsync(eventId, cancellationToken)) return NotFound();
        if (!photo.GuestUploaded && photo.IsPrivate) return BadRequest("Only guest photos need approval.");
        photo.Status = approved ? PhotoStatus.Approved : PhotoStatus.Rejected;
        photo.RejectionReason = approved ? null : "Rejected during review.";
        await db.SaveChangesAsync(cancellationToken);
        return Ok(await DescribeAsync(photo, cancellationToken));
    }

    /// <summary>The owner says what should be done to a photo, or that it can be used as it is.</summary>
    [AllowAnonymous]
    [HttpPut("{id:guid}")]
    public async Task<IActionResult> Update(Guid id, PhotoUpdateRequest request, CancellationToken cancellationToken)
    {
        var photo = await db.Photos.FindAsync([id], cancellationToken);
        if (photo is null || !await CanManageAsync(photo, cancellationToken)) return NotFound();
        var note = request.EditNote?.Trim();
        if (note?.Length > 1000) return BadRequest("Keep the instructions under 1,000 characters.");
        note = string.IsNullOrEmpty(note) ? null : note;
        var asksAgain = request.NeedsEditing && photo.EditedAt.HasValue && !PhotoLibrary.NeedsEditing(photo);
        if (!request.NeedsEditing) photo.EditRequestedAt = null;
        else if (!PhotoLibrary.NeedsEditing(photo)) photo.EditRequestedAt = DateTime.UtcNow;
        photo.EditNote = note;
        photo.UpdatedAt = DateTime.UtcNow;
        if (asksAgain)
            foreach (var order in await library.DesignJobs(photo).AsNoTracking().ToListAsync(cancellationToken))
                if (await FindUserAsync(order.DesignerId, cancellationToken) is { } designer)
                    await notifications.PhotoChangesRequestedAsync(photo, order, designer, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        return Ok(await DescribeAsync(photo, cancellationToken));
    }

    /// <summary>Deletes a photo the owner uploaded, with its edits. Guest photos are rejected instead.</summary>
    [AllowAnonymous]
    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken cancellationToken)
    {
        var photo = await db.Photos.FindAsync([id], cancellationToken);
        if (photo is null || !await CanManageAsync(photo, cancellationToken)) return NotFound();
        if (!photo.IsPrivate) return BadRequest("Reject this photo instead of deleting it.");
        db.Photos.Remove(photo);
        await db.SaveChangesAsync(cancellationToken);
        privateStorage.Delete(photo.FileUrl, photo.PreviewFile, photo.EditedFile, photo.EditedPreviewFile);
        return NoContent();
    }

    /// <summary>
    /// Downloads a photo. Version is original, preview, edited or edited-preview.
    /// A customer who has not paid anything yet sees their edit only as the small preview.
    /// </summary>
    [AllowAnonymous]
    [HttpGet("{id:guid}/file")]
    public async Task<IActionResult> Download(Guid id, [FromQuery] string version = "original", CancellationToken cancellationToken = default)
    {
        var photo = await db.Photos.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (photo is null || !(await CanManageAsync(photo, cancellationToken) || await CanDesignAsync(photo, cancellationToken))) return NotFound();
        var fileName = version switch
        {
            "original" => photo.FileUrl,
            "preview" => photo.PreviewFile ?? photo.FileUrl,
            "edited" => photo.EditedFile,
            "edited-preview" => photo.EditedPreviewFile ?? photo.EditedFile,
            _ => null
        };
        if (fileName is null) return NotFound("This version does not exist.");
        if (fileName == photo.EditedFile && await EditsLockedAsync(photo, cancellationToken))
            return StatusCode(StatusCodes.Status402PaymentRequired, "Your edited photo is saved. You can download it once the deposit is paid.");
        // Guest photos live in the public gallery folder, everything else in private storage.
        var stream = !photo.IsPrivate && fileName == photo.FileUrl
            ? await storage.OpenAsync(Path.GetFileName(fileName), cancellationToken)
            : privateStorage.Open(fileName);
        if (stream is null) return NotFound("This photo file is no longer available.");
        Response.Headers.XContentTypeOptions = "nosniff";
        Response.Headers.CacheControl = "private, no-store";
        return File(stream, UploadedFileType.ContentType(fileName));
    }

    /// <summary>The saved editing steps, so the designer or the customer can carry on from them.</summary>
    [AllowAnonymous]
    [HttpGet("{id:guid}/edit")]
    public async Task<IActionResult> GetEdit(Guid id, CancellationToken cancellationToken)
    {
        var photo = await db.Photos.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (photo is null || !(await CanManageAsync(photo, cancellationToken) || await CanDesignAsync(photo, cancellationToken))) return NotFound();
        return Ok(new { photo.Id, layoutJson = photo.EditLayoutJson, photo.EditedAt });
    }

    /// <summary>
    /// Saves an edited version next to the original, which stays unchanged. The designer and the customer share one version,
    /// so basedOn carries the editedAt value the edit started from, and a save on top of a newer version is refused.
    /// </summary>
    [AllowAnonymous]
    [HttpPut("{id:guid}/edit")]
    [EnableRateLimiting("order-upload")]
    [RequestSizeLimit(MaxEditedBytes + 4 * 1024 * 1024)]
    [Consumes("multipart/form-data")]
    public async Task<IActionResult> SaveEdit(Guid id, IFormFile? uploadFile, IFormFile? preview,
        [FromForm] string? layoutJson, [FromForm] string? basedOn, CancellationToken cancellationToken)
    {
        var photo = await db.Photos.FindAsync([id], cancellationToken);
        if (photo is null) return NotFound();
        var asCustomer = !IsAdmin && !await CanDesignAsync(photo, cancellationToken);
        if (asCustomer && !await CanManageAsync(photo, cancellationToken)) return NotFound();
        if (asCustomer && await IsClosedAsync(photo, cancellationToken)) return Conflict("This order or event is closed, so its photos can no longer be changed.");
        if (photo.Status != PhotoStatus.Approved) return Conflict("Approve this photo before editing it.");
        if (!IsLatest(photo, basedOn)) return Conflict("Someone else saved a newer version of this photo while you were editing. Reload the page to see it.");
        if (uploadFile is null || uploadFile.Length == 0) return BadRequest("The edited photo is missing.");
        if (uploadFile.Length > MaxEditedBytes) return BadRequest("The edited photo is larger than 100 MB.");
        if (string.IsNullOrWhiteSpace(layoutJson) || Encoding.UTF8.GetByteCount(layoutJson) > MaxLayoutBytes)
            return BadRequest("The editing steps must be valid JSON and smaller than 2 MB.");
        try { using var _ = JsonDocument.Parse(layoutJson); }
        catch (JsonException) { return BadRequest("The editing steps must be valid JSON."); }
        var extension = await UploadedFileType.DetectAsync(uploadFile, false, cancellationToken);
        if (extension is null) return BadRequest("The edited photo must be a JPEG, PNG or WebP image.");

        var (oldFile, oldPreview) = (photo.EditedFile, photo.EditedPreviewFile);
        photo.EditedFile = await privateStorage.SaveAsync(uploadFile, extension, cancellationToken);
        photo.EditedPreviewFile = await intake.SavePreviewAsync(preview, cancellationToken);
        photo.EditLayoutJson = layoutJson;
        photo.EditedAt = photo.UpdatedAt = DateTime.UtcNow;
        photo.EditedById = UserId.Length > 0 ? UserId : "customer";
        photo.EditedByCustomer = asCustomer;
        if (asCustomer) await NotifyDesignersAsync(photo, cancellationToken);
        else await NotifyOwnerAsync(photo, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        privateStorage.Delete(oldFile, oldPreview);
        return Ok(await DescribeAsync(photo, cancellationToken));
    }

    [AllowAnonymous]
    [HttpGet("files/{fileName}")]
    public async Task<IActionResult> GetFile(string fileName, CancellationToken cancellationToken)
    {
        var stream = await storage.OpenAsync(fileName, cancellationToken);
        if (stream is null) return NotFound();
        Response.Headers.XContentTypeOptions = "nosniff";
        return File(stream, UploadedFileType.ContentType(fileName));
    }

    private bool IsAssignedDesigner(Order order) =>
        User.IsInRole("Designer") && order.DesignerId == UserId && order.Status != OrderStatus.Cancelled;

    private Task<bool> CanManageEventAsync(Guid eventId, CancellationToken token) => library.CanManageAsync(User, eventId, null, token);
    private Task<bool> CanManageAsync(Photo photo, CancellationToken token) => library.CanManageAsync(User, photo.EventId, photo.OrderId, token);

    private async Task<bool> CanDesignAsync(Photo photo, CancellationToken token)
    {
        var userId = UserId;
        return User.IsInRole("Designer") && await library.DesignJobs(photo).AnyAsync(order => order.DesignerId == userId, token);
    }

    private async Task<bool> CanDesignFromAsync(PhotoDocument document, CancellationToken token)
    {
        var userId = UserId;
        return User.IsInRole("Designer") && await db.Orders.AnyAsync(order => order.DesignerId == userId && order.Status != OrderStatus.Cancelled &&
            (order.Id == document.OrderId || (document.EventId != null && order.EventId == document.EventId && order.CustomerId != "" &&
                db.Events.Any(item => item.Id == order.EventId && item.OwnerId == order.CustomerId))), token);
    }

    private async Task<bool> EditsLockedAsync(Photo photo, CancellationToken token) =>
        !IsAdmin && await library.EditsLockedAsync(photo.EventId, photo.OrderId, token) && !await CanDesignAsync(photo, token);

    private async Task<object> DescribeAsync(Photo photo, CancellationToken token) =>
        PhotoLibrary.ToResponse(photo, await EditsLockedAsync(photo, token));

    private async Task<bool> IsClosedAsync(Photo photo, CancellationToken token) => photo.EventId is { } eventId
        ? await db.Events.AnyAsync(x => x.Id == eventId && (x.Status == EventStatus.Completed || x.Status == EventStatus.Cancelled), token)
        : await db.Orders.AnyAsync(x => x.Id == photo.OrderId && (x.Status == OrderStatus.Completed || x.Status == OrderStatus.Cancelled), token);

    private static bool IsLatest(Photo photo, string? basedOn)
    {
        if (photo.EditedAt is not { } editedAt) return true;
        // The database keeps microseconds and .NET keeps smaller units, so allow for the rounding.
        return DateTimeOffset.TryParse(basedOn, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var seen) &&
            (seen.UtcDateTime - editedAt).Duration() < TimeSpan.FromMilliseconds(1);
    }

    private async Task NotifyDesignersAsync(Photo photo, CancellationToken token)
    {
        foreach (var order in (await library.DesignJobs(photo).AsNoTracking().ToListAsync(token)).DistinctBy(x => x.DesignerId))
            if (await FindUserAsync(order.DesignerId, token) is { } designer)
                await notifications.PhotoEditedByCustomerAsync(order, designer, token);
    }

    private Task<ApplicationUser?> FindUserAsync(string? id, CancellationToken token) =>
        db.Users.AsNoTracking().FirstOrDefaultAsync(user => user.Id == id, token);

    private async Task NotifyOwnerAsync(Photo photo, CancellationToken token)
    {
        if (photo.OrderId is { } orderId)
        {
            var order = await db.Orders.AsNoTracking().FirstAsync(x => x.Id == orderId, token);
            await notifications.PhotoEditedAsync($"order {order.OrderNumber}", order.CustomerEmail, order.CustomerName, order.Id, token);
        }
        else if (await db.Events.AsNoTracking().FirstOrDefaultAsync(x => x.Id == photo.EventId, token) is { } item &&
                 await FindUserAsync(item.OwnerId, token) is { } owner)
            await notifications.PhotoEditedAsync(item.Name, owner.Email, owner.FullName, null, token);
    }
}
