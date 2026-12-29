using System.Text.Json;
using KeepSake.API.Services;
using KeepSake.Domain;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;

namespace KeepSake.API.Controllers;

[ApiController]
[Route("api/v1/travel-books")]
[Authorize]
public sealed class TravelBooksController(
    KeepSakeDbContext db,
    LocalPhotoStorage storage,
    PrivatePhotoStorage privateStorage,
    PhotoLibrary library,
    OrderAccess access,
    NotificationService notifications) : ControllerBase
{
    private const int MinimumPageCount = 8;
    private const int MaximumPageCount = 48;
    private const int MaxLayoutBytes = 2 * 1024 * 1024;
    private static readonly HashSet<string> Templates =
    [
        "classic", "postcard", "panorama", "scrapbook", "minimal", "editorial", "grid", "filmstrip",
        "journal", "map", "polaroid", "fullbleed", "collage", "typography", "ticket", "gallery",
        "botanical", "modern", "heritage", "adventure"
    ];

    public sealed record TravelBookRequest(string Title, string TemplateName, int PageCount = 24, string? TrackingToken = null);
    public sealed record BookUpdateRequest(string Title, string TemplateName, int PageCount);
    public sealed record PageRequest(int PageNumber, string LayoutJson);

    [AllowAnonymous]
    [HttpPost("orders/{orderId:guid}")]
    public async Task<IActionResult> Create(Guid orderId, TravelBookRequest request, CancellationToken cancellationToken)
    {
        var order = await db.Orders.Include(x => x.Items)
            .FirstOrDefaultAsync(x => x.Id == orderId, cancellationToken);
        if (order is null || !await CanAccessAsync(order, request.TrackingToken, cancellationToken))
            return NotFound("Order not found.");
        var productIds = order.Items.Select(item => item.ProductId).ToArray();
        if (!await db.Products.AnyAsync(product =>
                product.Type == ProductType.TravelBook && productIds.Contains(product.Id),
                cancellationToken))
            return BadRequest("This order does not contain a Travel Book.");
        var purchasedPageCount = await GetPurchasedPageCountAsync(orderId, cancellationToken);
        if (purchasedPageCount.HasValue && request.PageCount != purchasedPageCount.Value)
            return BadRequest($"This Travel Book was purchased with {purchasedPageCount.Value} pages.");
        if (!await db.Payments.AnyAsync(payment => payment.OrderId == orderId &&
                payment.Purpose == PaymentPurpose.Deposit && payment.Status == PaymentStatus.Successful,
                cancellationToken))
            return BadRequest("Pay the order deposit before starting your Travel Book.");
        if (!ValidPageCount(request.PageCount)) return BadRequest("Choose a page count from 8 to 48 in multiples of four.");
        var title = request.Title?.Trim();
        var templateName = request.TemplateName?.Trim().ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(title) || title.Length > 120)
            return BadRequest("Travel Book title is required and must be 120 characters or fewer.");
        if (string.IsNullOrWhiteSpace(templateName) || !Templates.Contains(templateName))
            return BadRequest("Choose one of the available Travel Book templates.");

        var existing = await db.TravelBooks.Include(book => book.Pages)
            .FirstOrDefaultAsync(book => book.OrderId == orderId, cancellationToken);
        if (existing is not null) return Ok(existing);

        var book = new TravelBook
        {
            OrderId = orderId,
            Title = title,
            TemplateName = templateName,
            PageCount = purchasedPageCount ?? request.PageCount
        };
        db.TravelBooks.Add(book);
        await db.SaveChangesAsync(cancellationToken);
        return Created($"/api/v1/travel-books/{book.Id}", book);
    }

    [AllowAnonymous]
    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Get(Guid id, [FromQuery] string? trackingToken, CancellationToken cancellationToken)
    {
        var book = await db.TravelBooks.Include(x => x.Pages)
            .FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (book is null) return NotFound();
        var order = await db.Orders.FirstOrDefaultAsync(x => x.Id == book.OrderId, cancellationToken);
        if (order is null || !await CanAccessAsync(order, trackingToken, cancellationToken)) return NotFound();
        return Ok(new { book.Id, book.OrderId, book.Title, book.TemplateName, book.PageCount, book.Status, book.SubmittedAt, book.CreatedAt, book.UpdatedAt, book.Pages, purchasedPageCount = await GetPurchasedPageCountAsync(order.Id, cancellationToken) });
    }

    [AllowAnonymous]
    [HttpPut("{id:guid}")]
    public async Task<IActionResult> Update(Guid id, BookUpdateRequest request, [FromQuery] string? trackingToken, CancellationToken cancellationToken)
    {
        var book = await db.TravelBooks.FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (book is null) return NotFound();
        if (!await CanEditAsync(book, trackingToken, cancellationToken)) return NotFound();
        if (book.Status != TravelBookStatus.Draft) return Conflict("This book has been submitted for printing and can no longer be edited.");
        var purchasedPageCount = await GetPurchasedPageCountAsync(book.OrderId, cancellationToken);
        if (purchasedPageCount.HasValue && request.PageCount != purchasedPageCount.Value)
            return BadRequest($"This Travel Book was purchased with {purchasedPageCount.Value} pages.");
        if (!ValidPageCount(request.PageCount)) return BadRequest("Choose a page count from 8 to 48 in multiples of four.");
        var title = request.Title?.Trim();
        var templateName = request.TemplateName?.Trim().ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(title) || title.Length > 120)
            return BadRequest("Travel Book title is required and must be 120 characters or fewer.");
        if (string.IsNullOrWhiteSpace(templateName) || !Templates.Contains(templateName))
            return BadRequest("Choose one of the available Travel Book templates.");

        book.Title = title;
        book.TemplateName = templateName;
        book.PageCount = request.PageCount;
        book.UpdatedAt = DateTime.UtcNow;
        var removedPages = await db.TravelBookPages
            .Where(page => page.TravelBookId == id && page.PageNumber > request.PageCount)
            .ToListAsync(cancellationToken);
        db.TravelBookPages.RemoveRange(removedPages);
        await db.SaveChangesAsync(cancellationToken);
        return Ok(book);
    }

    [AllowAnonymous]
    [HttpPut("{id:guid}/pages/{pageNumber:int}")]
    public async Task<IActionResult> SavePage(Guid id, int pageNumber, PageRequest request,
        [FromQuery] string? trackingToken, CancellationToken cancellationToken)
    {
        var book = await db.TravelBooks.FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (book is null) return NotFound();
        if (!await CanEditAsync(book, trackingToken, cancellationToken)) return NotFound();
        if (book.Status != TravelBookStatus.Draft) return Conflict("This book has been submitted for printing and can no longer be edited.");
        if (pageNumber < 1 || pageNumber > book.PageCount || request.PageNumber != pageNumber)
            return BadRequest("The page number is outside this book.");
        if (string.IsNullOrWhiteSpace(request.LayoutJson) || System.Text.Encoding.UTF8.GetByteCount(request.LayoutJson) > MaxLayoutBytes)
            return BadRequest("Page design must be valid JSON and smaller than 2 MB.");
        try { using var _ = JsonDocument.Parse(request.LayoutJson); }
        catch (JsonException) { return BadRequest("Page design must be valid JSON."); }

        var page = await db.TravelBookPages.FirstOrDefaultAsync(
            x => x.TravelBookId == id && x.PageNumber == pageNumber, cancellationToken);
        if (page is null)
        {
            page = new TravelBookPage { TravelBookId = id, PageNumber = pageNumber };
            db.TravelBookPages.Add(page);
        }
        page.LayoutJson = request.LayoutJson;
        page.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(cancellationToken);
        return Ok(new { page.Id, page.PageNumber, page.UpdatedAt });
    }

    /// <summary>Every photo the customer can use: those sent with the order, and their event's library.</summary>
    [AllowAnonymous]
    [HttpGet("{id:guid}/library")]
    public async Task<IActionResult> GetLibrary(Guid id, [FromQuery] string? trackingToken, CancellationToken cancellationToken)
    {
        var order = await FindOrderAsync(id, trackingToken, cancellationToken);
        return order is null ? NotFound() : Ok((await LibraryAsync(order, cancellationToken)).Select(PhotoLibrary.ToResponse));
    }

    /// <summary>
    /// Copies a photo into the book's own picture folder, like a photo uploaded in the editor, and returns its address.
    /// The page design keeps that address, so the book still opens and prints if the photo is deleted from the library.
    /// </summary>
    [AllowAnonymous]
    [HttpPost("{id:guid}/library/{photoId:guid}")]
    public async Task<IActionResult> UseLibraryPhoto(Guid id, Guid photoId, [FromQuery] string? trackingToken, CancellationToken cancellationToken)
    {
        var order = await FindOrderAsync(id, trackingToken, cancellationToken);
        var photo = order is null ? null : (await LibraryAsync(order, cancellationToken)).FirstOrDefault(item => item.Id == photoId);
        if (photo is null) return NotFound("This photo is no longer in your library.");
        var fileName = photo.EditedFile ?? (photo.IsPrivate ? photo.FileUrl : null);
        if (fileName is null) return Ok(new { photo.FileUrl, photo.FileName });
        await using var content = privateStorage.Open(fileName);
        if (content is null) return NotFound("This photo file is no longer available.");
        return Ok(new { fileUrl = await storage.SaveAsync(content, Path.GetExtension(fileName), cancellationToken), photo.FileName });
    }

    [AllowAnonymous]
    [HttpPost("{id:guid}/photos")]
    [EnableRateLimiting("travel-book-upload")]
    [RequestSizeLimit(PhotoIntake.MaxRequestBytes)]
    [Consumes("multipart/form-data")]
    public async Task<IActionResult> UploadPhoto(Guid id, IFormFile? uploadFile,
        [FromForm] string? trackingToken, CancellationToken cancellationToken)
    {
        var book = await db.TravelBooks.FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (book is null || !await CanEditAsync(book, trackingToken, cancellationToken)) return NotFound();
        if (book.Status != TravelBookStatus.Draft) return Conflict("This book has been submitted for printing.");
        if (uploadFile is null || uploadFile.Length == 0) return BadRequest("Select an image to upload.");
        if (uploadFile.Length > PhotoIntake.MaxPhotoBytes) return BadRequest("Photos must be 50 MB or smaller.");

        var extension = await UploadedFileType.DetectAsync(uploadFile, false, cancellationToken);
        if (extension is null) return BadRequest("Upload a valid JPEG, PNG, or WebP image.");
        await using var upload = uploadFile.OpenReadStream();
        var fileUrl = await storage.SaveAsync(upload, extension, cancellationToken);
        return Ok(new { fileUrl, fileName = Path.GetFileName(uploadFile.FileName) });
    }

    [AllowAnonymous]
    [HttpPost("{id:guid}/submit-for-print")]
    public async Task<IActionResult> SubmitForPrint(Guid id, [FromQuery] string? trackingToken, CancellationToken cancellationToken)
    {
        var book = await db.TravelBooks.Include(x => x.Pages).FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (book is null || !await CanEditAsync(book, trackingToken, cancellationToken)) return NotFound();
        if (book.Status == TravelBookStatus.SubmittedForPrint) return Ok(book);
        var order = await OrdersController.WithDetails(db.Orders).FirstAsync(x => x.Id == book.OrderId, cancellationToken);
        if (!OrderFlow.IsBeingDesigned(order)) return Conflict("This order is not open for design.");
        var savedPages = book.Pages.Select(page => page.PageNumber).ToHashSet();
        var missingPages = Enumerable.Range(1, book.PageCount).Where(page => !savedPages.Contains(page)).ToArray();
        if (missingPages.Length > 0) return BadRequest(new { message = "Save every page before submitting.", missingPages });
        var hasContent = book.Pages.Any(page =>
        {
            using var layout = JsonDocument.Parse(page.LayoutJson);
            return layout.RootElement.TryGetProperty("objects", out var objects) &&
                objects.ValueKind == JsonValueKind.Array && objects.GetArrayLength() > 0;
        });
        if (!hasContent) return BadRequest("Add at least one photo, text item, or template before submitting for print.");

        book.Status = TravelBookStatus.SubmittedForPrint;
        book.SubmittedAt = DateTime.UtcNow;
        book.UpdatedAt = DateTime.UtcNow;
        // The balance comes after the design, like for every other product.
        OrderFlow.Settle(order, book);
        await notifications.TravelBookSubmittedAsync(order, book, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        return Ok(book);
    }

    private async Task<Order?> FindOrderAsync(Guid bookId, string? trackingToken, CancellationToken cancellationToken)
    {
        var order = await db.Orders.AsNoTracking().FirstOrDefaultAsync(x => db.TravelBooks.Any(book => book.Id == bookId && book.OrderId == x.Id), cancellationToken);
        return order is not null && await CanAccessAsync(order, trackingToken, cancellationToken) ? order : null;
    }

    private async Task<List<Photo>> LibraryAsync(Order order, CancellationToken cancellationToken)
    {
        var photos = await library.ForOrderAsync(order, cancellationToken);
        // The event library's private photos need a sign-in. The order's private link only covers the order.
        if (!access.IsCustomer(order)) photos.RemoveAll(photo => photo.IsPrivate && photo.OrderId != order.Id);
        return photos;
    }

    private async Task<bool> CanEditAsync(TravelBook book, string? trackingToken, CancellationToken cancellationToken)
    {
        var order = await db.Orders.FirstOrDefaultAsync(x => x.Id == book.OrderId, cancellationToken);
        return order is not null && await CanAccessAsync(order, trackingToken, cancellationToken);
    }

    private Task<bool> CanAccessAsync(Order order, string? trackingToken, CancellationToken cancellationToken) =>
        access.CanOpenAsync(order, cancellationToken, string.IsNullOrWhiteSpace(trackingToken) ? null : trackingToken);

    private static bool ValidPageCount(int pageCount) =>
        pageCount is >= MinimumPageCount and <= MaximumPageCount && pageCount % 4 == 0;

    private static int? ParsePurchasedPageCount(string? optionsJson)
    {
        if (string.IsNullOrWhiteSpace(optionsJson)) return null;
        try
        {
            using var document = JsonDocument.Parse(optionsJson);
            if (document.RootElement.ValueKind != JsonValueKind.Array) return null;
            foreach (var option in document.RootElement.EnumerateArray())
                if (option.TryGetProperty("PageCount", out var pageCount) || option.TryGetProperty("pageCount", out pageCount))
                    return pageCount.TryGetInt32(out var value) ? value : null;
        }
        catch (JsonException)
        {
            return null;
        }
        return null;
    }

    private async Task<int?> GetPurchasedPageCountAsync(Guid orderId, CancellationToken cancellationToken)
    {
        var optionsJson = await (from item in db.OrderItems.AsNoTracking()
                                 join product in db.Products.AsNoTracking() on item.ProductId equals product.Id
                                 where item.OrderId == orderId && product.Type == ProductType.TravelBook
                                 select item.OptionsJson).FirstOrDefaultAsync(cancellationToken);
        return ParsePurchasedPageCount(optionsJson);
    }
}
