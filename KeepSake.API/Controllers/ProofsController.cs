using System.Security.Claims;
using KeepSake.API.Services;
using KeepSake.Domain;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace KeepSake.API.Controllers;

[ApiController]
[Route("api/v1/proofs")]
[Authorize]
public sealed class ProofsController(
    KeepSakeDbContext db,
    ProofStorage storage,
    PhotoLibrary library,
    NotificationService notifications) : ControllerBase
{
    private const long MaxProofBytes = 50 * 1024 * 1024;
    public sealed record ProofDecision(bool Approved, string? Comment, bool CheckedDetails = false);
    public sealed record ReopenRequest(string? Reason);

    private string UserId => User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "";
    private bool IsAdmin => User.IsInRole("SuperAdmin") || User.IsInRole("Admin");
    private bool IsAssignedDesigner(Order order) => User.IsInRole("Designer") && order.DesignerId == UserId;
    private bool CanView(Order order) => IsAdmin || order.CustomerId == UserId || IsAssignedDesigner(order);

    private Task<TravelBook?> FindBookAsync(Guid orderId, CancellationToken token) =>
        db.TravelBooks.AsNoTracking().FirstOrDefaultAsync(book => book.OrderId == orderId, token);

    /// <summary>The signed-in designer's jobs. Customer contact and delivery details are left out.</summary>
    [HttpGet("jobs")]
    [Authorize(Roles = "Designer")]
    public async Task<IActionResult> Jobs(CancellationToken cancellationToken)
    {
        var userId = UserId;
        var orders = await db.Orders.AsNoTracking().AsSplitQuery().Include(x => x.Items).Include(x => x.Proofs)
            .Where(x => x.DesignerId == userId && x.Status != OrderStatus.Cancelled)
            .OrderBy(x => x.CreatedAt).ToListAsync(cancellationToken);
        var eventIds = orders.Select(order => order.EventId).ToArray();
        var deadlines = await db.Events.AsNoTracking().Where(item => eventIds.Contains(item.Id) && item.ProofDeadline != null)
            .ToDictionaryAsync(item => item.Id, item => item.ProofDeadline, cancellationToken);
        var photos = new Dictionary<Guid, List<Photo>>();
        var documents = new Dictionary<Guid, List<PhotoDocument>>();
        foreach (var order in orders)
        {
            photos[order.Id] = await library.ForOrderAsync(order, cancellationToken);
            documents[order.Id] = await library.DocumentsForOrderAsync(order, cancellationToken);
        }
        return Ok(orders.Select(order => new
        {
            order.Id,
            order.OrderNumber,
            order.CustomerName,
            order.EventName,
            order.EventDate,
            proofDeadline = order.EventId is { } eventId ? deadlines.GetValueOrDefault(eventId) : null,
            status = order.Status.ToString(),
            canUpload = OrderFlow.IsBeingDesigned(order),
            waitingForContent = order.Status == OrderStatus.WaitingForContent,
            items = order.Items.Where(item => item.DesignKind == DesignKind.Designer).OrderBy(item => item.CreatedAt).Select(item => new
            {
                item.Id,
                item.ProductName,
                item.Quantity,
                options = OrderViews.Options(item),
                proofs = OrderFlow.ProofsFor(order, item).Select(ToResponse)
            }),
            order.ContentText,
            photos = photos[order.Id].Select(PhotoLibrary.ToResponse),
            documents = documents[order.Id].Select(PhotoLibrary.ToResponse)
        }));
    }

    [HttpGet("orders/{orderId:guid}")]
    public async Task<IActionResult> GetForOrder(Guid orderId, CancellationToken cancellationToken)
    {
        var order = await db.Orders.AsNoTracking().Include(x => x.Proofs).FirstOrDefaultAsync(x => x.Id == orderId, cancellationToken);
        return order is null || !CanView(order)
            ? NotFound()
            : Ok(order.Proofs.OrderByDescending(proof => proof.RevisionNumber).Select(ToResponse));
    }

    [HttpGet("{id:guid}/file")]
    public async Task<IActionResult> GetFile(Guid id, CancellationToken cancellationToken)
    {
        var proof = await db.Proofs.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
        var order = proof is null ? null : await db.Orders.AsNoTracking().FirstOrDefaultAsync(x => x.Id == proof.OrderId, cancellationToken);
        if (order is null || !CanView(order)) return NotFound();
        var stream = storage.Open(proof!.FileUrl);
        if (stream is null) return NotFound("This proof file is no longer available.");
        Response.Headers.XContentTypeOptions = "nosniff";
        Response.Headers.CacheControl = "private, no-store";
        return File(stream, UploadedFileType.ContentType(proof.FileUrl), enableRangeProcessing: true);
    }

    [HttpPost("orders/{orderId:guid}")]
    [Authorize(Roles = "SuperAdmin,Admin,Designer")]
    [RequestSizeLimit(MaxProofBytes + 1024 * 1024)]
    [Consumes("multipart/form-data")]
    public async Task<IActionResult> Upload(Guid orderId, IFormFile? uploadFile, [FromForm] string? note, [FromForm] Guid? itemId, CancellationToken cancellationToken)
    {
        var order = await OrdersController.WithDetails(db.Orders).FirstOrDefaultAsync(x => x.Id == orderId, cancellationToken);
        if (order is null || !(IsAdmin || IsAssignedDesigner(order))) return NotFound();
        var designed = order.Items.Where(x => x.DesignKind == DesignKind.Designer).ToArray();
        var item = itemId is null && designed.Length == 1 ? designed[0] : designed.FirstOrDefault(x => x.Id == itemId);
        if (item is null) return BadRequest("Choose the product this proof is for.");
        var earlier = OrderFlow.ProofsFor(order, item).ToArray();
        if (earlier.FirstOrDefault()?.Status == ProofStatus.Approved) return Conflict($"The customer has already approved the {item.ProductName}.");
        if (!OrderFlow.IsBeingDesigned(order)) return Conflict("Proofs need an active order with a paid deposit.");
        if (uploadFile is null || uploadFile.Length == 0) return BadRequest("Choose a proof file.");
        if (uploadFile.Length > MaxProofBytes) return BadRequest("Proof files must be 50 MB or smaller.");
        if (note?.Length > 2000) return BadRequest("Keep the note under 2,000 characters.");
        var extension = await UploadedFileType.DetectAsync(uploadFile, true, cancellationToken);
        if (extension is null) return BadRequest("Upload a PDF, JPEG, PNG or WebP file.");

        await using var content = uploadFile.OpenReadStream();
        var name = Path.GetFileName(uploadFile.FileName);
        var proof = new Proof
        {
            OrderId = orderId,
            OrderItemId = item.Id,
            RevisionNumber = (earlier.FirstOrDefault()?.RevisionNumber ?? 0) + 1,
            FileUrl = await storage.SaveAsync(content, extension, cancellationToken),
            FileName = name.Length > 200 ? name[..200] : name,
            DesignerNote = string.IsNullOrWhiteSpace(note) ? null : note.Trim(),
            DesignerId = UserId
        };
        db.Proofs.Add(proof);
        OrderFlow.Settle(order, await FindBookAsync(orderId, cancellationToken));
        notifications.ProofReady(order, item, proof);
        await db.SaveChangesAsync(cancellationToken);
        return Created($"/api/v1/proofs/{proof.Id}", ToResponse(proof));
    }

    /// <summary>The customer who placed the order approves the newest proof or asks for changes, with one comment.</summary>
    [HttpPost("{id:guid}/decision")]
    public async Task<IActionResult> Decide(Guid id, ProofDecision decision, CancellationToken cancellationToken)
    {
        var proof = await db.Proofs.FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
        var order = proof is null ? null : await OrdersController.WithDetails(db.Orders).FirstOrDefaultAsync(x => x.Id == proof.OrderId, cancellationToken);
        if (order is null || order.CustomerId != UserId) return NotFound();
        if (OrderFlow.IsClosed(order)) return Conflict("This order is closed.");
        if (proof!.Status != ProofStatus.Uploaded) return Conflict("You have already answered this proof.");
        if (order.Proofs.Any(x => x.OrderItemId == proof.OrderItemId && x.RevisionNumber > proof.RevisionNumber)) return Conflict("A newer proof is available. Please review that one.");
        var comment = decision.Comment?.Trim();
        if (comment?.Length > 2000) return BadRequest("Keep the comment under 2,000 characters.");
        if (!decision.Approved && string.IsNullOrWhiteSpace(comment)) return BadRequest("Tell the designer what to change.");
        if (decision.Approved && !decision.CheckedDetails)
            return BadRequest("Confirm that you have checked all names, spellings, dates and photos.");

        var status = decision.Approved ? ProofStatus.Approved : ProofStatus.RevisionRequested;
        proof.Status = status;
        proof.GeneralComment = string.IsNullOrWhiteSpace(comment) ? null : comment;
        proof.DecidedAt = proof.UpdatedAt = DateTime.UtcNow;
        OrderFlow.Settle(order, await FindBookAsync(order.Id, cancellationToken));
        var item = order.Items.First(x => x.Id == proof.OrderItemId);
        var designerId = order.DesignerId ?? proof.DesignerId;
        var designer = await db.Users.FirstOrDefaultAsync(x => x.Id == designerId, cancellationToken);
        await notifications.ProofDecidedAsync(order, item, proof, designer, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        return Ok(ToResponse(proof));
    }

    /// <summary>Takes back an approval before printing, when a mistake is found late. The designer then sends a new proof.</summary>
    [HttpPost("{id:guid}/reopen")]
    [Authorize(Roles = "SuperAdmin,Admin")]
    public async Task<IActionResult> Reopen(Guid id, ReopenRequest request, CancellationToken cancellationToken)
    {
        var proof = await db.Proofs.FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
        var order = proof is null ? null : await OrdersController.WithDetails(db.Orders).FirstOrDefaultAsync(x => x.Id == proof.OrderId, cancellationToken);
        if (order is null) return NotFound();
        if (proof!.Status != ProofStatus.Approved) return Conflict("Only an approved proof can be reopened.");
        if (!OrderFlow.IsBeingDesigned(order) && order.Status is not (OrderStatus.BalanceDue or OrderStatus.ReadyToPrint))
            return Conflict("This order is already being printed.");
        var reason = request.Reason?.Trim();
        if (string.IsNullOrEmpty(reason) || reason.Length > 1000) return BadRequest("Say what has to change, in up to 1,000 characters.");
        proof.Status = ProofStatus.RevisionRequested;
        proof.GeneralComment = $"Reopened by DearMemory: {reason}";
        proof.UpdatedAt = DateTime.UtcNow;
        OrderFlow.Settle(order, await FindBookAsync(order.Id, cancellationToken));
        var item = order.Items.First(x => x.Id == proof.OrderItemId);
        var designer = await db.Users.FirstOrDefaultAsync(x => x.Id == (order.DesignerId ?? proof.DesignerId), cancellationToken);
        await notifications.ProofDecidedAsync(order, item, proof, designer, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        return Ok(ToResponse(proof));
    }

    private static readonly System.Text.Json.JsonSerializerOptions ReportJson = new()
    {
        PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase,
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() }
    };

    /// <summary>
    /// Checks an approved proof against the printer's specification (size, bleed, resolution, colour) and records the result.
    /// The file is not changed. The approved proof itself is what goes to the printer once the check has no errors.
    /// </summary>
    [HttpPost("{id:guid}/print-file")]
    [Authorize(Roles = "SuperAdmin,Admin")]
    public async Task<IActionResult> GeneratePrintFile(Guid id, CancellationToken cancellationToken)
    {
        var proof = await db.Proofs.FindAsync([id], cancellationToken);
        if (proof is null) return NotFound();
        if (proof.Status != ProofStatus.Approved) return BadRequest("Only approved proofs can generate print files.");
        var item = proof.OrderItemId is null ? null
            : await db.OrderItems.AsNoTracking().FirstOrDefaultAsync(x => x.Id == proof.OrderItemId, cancellationToken);
        await using var stream = storage.Open(proof.FileUrl);
        if (stream is null) return NotFound("The proof file is no longer available.");

        var report = await PrintPreflight.CheckAsync(stream, Path.GetExtension(proof.FileUrl),
            PrintPreflight.PageCountFromOptions(item?.OptionsJson), cancellationToken);

        var printFile = await db.PrintFiles.FirstOrDefaultAsync(x => x.OrderId == proof.OrderId && x.FileUrl == proof.FileUrl, cancellationToken);
        if (printFile is null)
        {
            printFile = new PrintFile { OrderId = proof.OrderId, FileUrl = proof.FileUrl };
            db.PrintFiles.Add(printFile);
        }
        printFile.Status = report.Passed ? PrintFileStatus.Generated : PrintFileStatus.Failed;
        printFile.ValidationResult = System.Text.Json.JsonSerializer.Serialize(report, ReportJson);
        printFile.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(cancellationToken);
        return Ok(ToPrintFileResponse(proof, printFile, report));
    }

    /// <summary>The result of the last print file check for this proof, if there is one.</summary>
    [HttpGet("{id:guid}/print-file")]
    [Authorize(Roles = "SuperAdmin,Admin")]
    public async Task<IActionResult> GetPrintFile(Guid id, CancellationToken cancellationToken)
    {
        var proof = await db.Proofs.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (proof is null) return NotFound();
        var printFile = await db.PrintFiles.AsNoTracking()
            .FirstOrDefaultAsync(x => x.OrderId == proof.OrderId && x.FileUrl == proof.FileUrl, cancellationToken);
        if (printFile?.ValidationResult is null) return NotFound("This proof has not been checked yet.");
        var report = System.Text.Json.JsonSerializer.Deserialize<PreflightReport>(printFile.ValidationResult, ReportJson);
        return report is null ? NotFound("This proof has not been checked yet.") : Ok(ToPrintFileResponse(proof, printFile, report));
    }

    private static object ToPrintFileResponse(Proof proof, PrintFile printFile, PreflightReport report) => new
    {
        proofId = proof.Id,
        status = printFile.Status.ToString(),
        passed = report.Passed,
        fileType = report.FileType,
        pageCount = report.PageCount,
        findings = report.Findings.Select(finding => new { level = finding.Level.ToString(), finding.Message, finding.Page }),
        checkedAt = printFile.UpdatedAt ?? printFile.CreatedAt,
        proofFileUrl = $"/api/v1/proofs/{proof.Id}/file"
    };

    internal static object ToResponse(Proof proof) => new
    {
        proof.Id,
        itemId = proof.OrderItemId,
        proof.RevisionNumber,
        status = proof.Status.ToString(),
        proof.DesignerNote,
        proof.GeneralComment,
        proof.FileName,
        isPdf = proof.FileUrl.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase),
        fileUrl = $"/api/v1/proofs/{proof.Id}/file",
        proof.CreatedAt,
        proof.DecidedAt
    };
}
