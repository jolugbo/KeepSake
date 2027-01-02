using KeepSake.Domain;
using Microsoft.EntityFrameworkCore;

namespace KeepSake.API.Services;

/// <summary>Checks and stores photos sent for the designer, from a signed-in owner or a photographer's private link.</summary>
public sealed class PhotoIntake(KeepSakeDbContext db, PrivatePhotoStorage privateStorage, NotificationService notifications)
{
    public const long MaxPhotoBytes = 50 * 1024 * 1024;
    public const long MaxRequestBytes = MaxPhotoBytes + 2 * 1024 * 1024;
    public const int MaxPhotosPerLibrary = 1000;
    /// <summary>Anyone can place an order without paying, so an order holds fewer photos until its deposit is paid.</summary>
    public const int MaxPhotosBeforeDeposit = 100;
    public const long MaxDocumentBytes = 100 * 1024 * 1024;
    public const long MaxDocumentRequestBytes = MaxDocumentBytes + 1024 * 1024;
    public const int MaxDocumentsPerLibrary = 20;
    private const long MaxPreviewBytes = 1024 * 1024;
    private const long MaxPixels = 100_000_000;

    /// <summary>Tells every designer working for the event's owner. The photographer is null when the owner uploads.</summary>
    public async Task AnnounceToEventDesignersAsync(Event item, string? photographer, CancellationToken token)
    {
        var orders = await db.Orders.AsNoTracking().Where(x => x.EventId == item.Id && x.CustomerId == item.OwnerId &&
            x.DesignerId != null && x.Status != OrderStatus.Cancelled && x.Status != OrderStatus.Completed).ToListAsync(token);
        if (orders.Count == 0) await notifications.PhotosAddedAsync(item.Name, photographer, null, null, token);
        foreach (var order in orders.DistinctBy(x => x.DesignerId))
            await notifications.PhotosAddedAsync(item.Name, photographer, order, await FindUserAsync(order.DesignerId, token), token);
    }

    /// <summary>Says nothing while the deposit is unpaid, because nobody works on the order yet.</summary>
    public async Task AnnounceToOrderDesignerAsync(Order order, string? photographer, CancellationToken token)
    {
        if (order.Status == OrderStatus.WaitingForDeposit) return;
        await notifications.PhotosAddedAsync($"order {order.OrderNumber}", photographer, order, await FindUserAsync(order.DesignerId, token), token);
    }

    private Task<ApplicationUser?> FindUserAsync(string? id, CancellationToken token) =>
        db.Users.AsNoTracking().FirstOrDefaultAsync(user => user.Id == id, token);

    public async Task<(Photo? Photo, string? Error)> SaveAsync(IFormFile? file, IFormFile? preview, string? editNote,
        string uploaderId, bool needsEditing, CancellationToken token)
    {
        if (file is null || file.Length == 0) return (null, "Choose a photo to upload.");
        if (file.Length > MaxPhotoBytes) return (null, "Photos must be 50 MB or smaller.");
        var note = editNote?.Trim();
        if (note?.Length > 1000) return (null, "Keep the instructions under 1,000 characters.");
        var extension = await UploadedFileType.DetectAsync(file, false, token);
        var size = extension is null ? null : await ReadSizeAsync(file, extension, token);
        if (extension is null || size is null) return (null, "Upload a JPEG, PNG or WebP photo. HEIC and RAW files need to be saved as JPEG first.");
        if ((long)size.Value.Width * size.Value.Height > MaxPixels) return (null, "Photos can be up to 100 megapixels.");
        var photo = new Photo
        {
            UploaderId = uploaderId,
            FileUrl = await privateStorage.SaveAsync(file, extension, token),
            PreviewFile = await SavePreviewAsync(preview, token),
            FileName = ShortName(file),
            FileSize = file.Length,
            Width = size.Value.Width,
            Height = size.Value.Height,
            IsPrivate = true,
            Status = PhotoStatus.Approved,
            EditNote = string.IsNullOrEmpty(note) ? null : note,
            EditRequestedAt = needsEditing ? DateTime.UtcNow : null
        };
        db.Photos.Add(photo);
        return (photo, null);
    }

    /// <summary>Checks and stores a Word document. The caller sets the event or order it belongs to.</summary>
    public async Task<(PhotoDocument? Document, string? Error)> SaveDocumentAsync(IFormFile? file, string? note, string uploaderId, CancellationToken token)
    {
        if (file is null || file.Length == 0) return (null, "Choose a Word document to upload.");
        if (file.Length > MaxDocumentBytes) return (null, "Word documents must be 100 MB or smaller.");
        var text = note?.Trim();
        if (text?.Length > 4000) return (null, "Keep the general notes under 4,000 characters.");
        await using (var stream = file.OpenReadStream())
            if (!UploadedFileType.IsWordDocument(stream))
                return (null, "Upload a Word document saved as .docx, without macros. Open older .doc files in Word and save them as .docx first.");
        var document = new PhotoDocument
        {
            UploaderId = uploaderId,
            FileUrl = await privateStorage.SaveAsync(file, ".docx", token),
            FileName = ShortName(file),
            FileSize = file.Length,
            Note = string.IsNullOrEmpty(text) ? null : text
        };
        db.PhotoDocuments.Add(document);
        return (document, null);
    }

    /// <summary>The browser makes the small preview. Without a usable one, the full file is shown instead.</summary>
    public async Task<string?> SavePreviewAsync(IFormFile? preview, CancellationToken token) =>
        preview is { Length: > 0 and <= MaxPreviewBytes } && await UploadedFileType.DetectAsync(preview, false, token) is { } extension
            ? await privateStorage.SaveAsync(preview, extension, token)
            : null;

    public static async Task<(int Width, int Height)?> ReadSizeAsync(IFormFile file, string extension, CancellationToken token)
    {
        await using var stream = file.OpenReadStream();
        return await ImageSize.ReadAsync(stream, extension, token);
    }

    public static string ShortName(IFormFile file)
    {
        var name = Path.GetFileName(file.FileName);
        return name.Length > 200 ? name[..200] : name;
    }
}
