using System.Security.Claims;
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

    [AllowAnonymous]
    [HttpGet("{id:guid}/event-photos")]
    public async Task<IActionResult> GetEventPhotos(Guid id, [FromQuery] string? trackingToken, CancellationToken cancellationToken)
    {
        var book = await db.TravelBooks.FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (book is null) return NotFound();
        var order = await db.Orders.FirstOrDefaultAsync(x => x.Id == book.OrderId, cancellationToken);
        if (order is null || !await CanAccessAsync(order, trackingToken, cancellationToken)) return NotFound();
        if (order.EventId is null) return Ok(Array.Empty<object>());
        var photos = await db.Photos.AsNoTracking()
            .Where(photo => photo.EventId == order.EventId && photo.Status == PhotoStatus.Approved && !photo.IsPrivate)
            .OrderByDescending(photo => photo.CreatedAt)
            .Select(photo => new { photo.Id, photo.FileName, photo.FileUrl })
            .ToListAsync(cancellationToken);
        return Ok(photos);
    }

    [AllowAnonymous]
    [HttpPost("{id:guid}/photos")]
    [EnableRateLimiting("travel-book-upload")]
    [RequestSizeLimit(10 * 1024 * 1024)]
    [Consumes("multipart/form-data")]
    public async Task<IActionResult> UploadPhoto(Guid id, IFormFile? uploadFile,
        [FromForm] string? trackingToken, CancellationToken cancellationToken)
    {
        var book = await db.TravelBooks.FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (book is null || !await CanEditAsync(book, trackingToken, cancellationToken)) return NotFound();
        if (book.Status != TravelBookStatus.Draft) return Conflict("This book has been submitted for printing.");
        if (uploadFile is null || uploadFile.Length == 0) return BadRequest("Select an image to upload.");
        if (uploadFile.Length > 8 * 1024 * 1024) return BadRequest("Images must be 8 MB or smaller.");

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
        var order = await db.Orders.AsNoTracking().FirstAsync(x => x.Id == book.OrderId, cancellationToken);
        if (order.BalanceAmount > 0 && !await db.Payments.AnyAsync(payment =>
                payment.OrderId == order.Id &&
                payment.Purpose == PaymentPurpose.Balance &&
                payment.Status == PaymentStatus.Successful,
                cancellationToken))
            return Conflict("Pay the remaining order balance before submitting this book for hardcopy printing.");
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
        await notifications.TravelBookSubmittedAsync(order, book, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        return Ok(book);
    }

    private async Task<bool> CanEditAsync(TravelBook book, string? trackingToken, CancellationToken cancellationToken)
    {
        var order = await db.Orders.FirstOrDefaultAsync(x => x.Id == book.OrderId, cancellationToken);
        return order is not null && await CanAccessAsync(order, trackingToken, cancellationToken);
    }

    private Task<bool> CanAccessAsync(Order order, string? trackingToken, CancellationToken cancellationToken)
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        var canAccess = !string.IsNullOrEmpty(userId) && userId == order.CustomerId;
        if (!canAccess && !string.IsNullOrWhiteSpace(trackingToken) && !string.IsNullOrWhiteSpace(order.TrackingTokenHash))
            canAccess = string.Equals(
            OrdersController.HashTrackingToken(trackingToken),
            order.TrackingTokenHash,
            StringComparison.Ordinal);
        return Task.FromResult(canAccess);
    }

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
