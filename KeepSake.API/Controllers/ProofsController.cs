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

    private string UserId => User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "";
    private bool IsAdmin => User.IsInRole("SuperAdmin") || User.IsInRole("Admin");
    private bool IsAssignedDesigner(Order order) => User.IsInRole("Designer") && order.DesignerId == UserId;
    private bool CanView(Order order) => IsAdmin || order.CustomerId == UserId || IsAssignedDesigner(order);

    /// <summary>The signed-in designer's jobs. Customer contact and delivery details are left out.</summary>
    [HttpGet("jobs")]
    [Authorize(Roles = "Designer")]
    public async Task<IActionResult> Jobs(CancellationToken cancellationToken)
    {
        var userId = UserId;
        var orders = await db.Orders.AsNoTracking().AsSplitQuery().Include(x => x.Items).Include(x => x.Proofs)
            .Where(x => x.DesignerId == userId && x.Status != OrderStatus.Cancelled)
            .OrderBy(x => x.EventDate ?? DateTime.MaxValue).ThenBy(x => x.CreatedAt).ToListAsync(cancellationToken);
        var photos = new Dictionary<Guid, List<Photo>>();
        foreach (var order in orders) photos[order.Id] = await library.ForOrderAsync(order, cancellationToken);
        return Ok(orders.Select(order => new
        {
            order.Id,
            order.OrderNumber,
            order.CustomerName,
            order.EventName,
            order.EventDate,
            status = order.Status.ToString(),
            items = order.Items.Select(item => new { item.ProductName, item.Quantity, options = System.Text.Json.JsonSerializer.Deserialize<System.Text.Json.JsonElement>(item.OptionsJson) }),
            proofs = order.Proofs.OrderByDescending(proof => proof.RevisionNumber).Select(ToResponse),
            order.ContentText,
            photos = photos[order.Id].Select(PhotoLibrary.ToResponse)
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
    public async Task<IActionResult> Upload(Guid orderId, IFormFile? uploadFile, [FromForm] string? note, CancellationToken cancellationToken)
    {
        var order = await db.Orders.Include(x => x.Proofs).FirstOrDefaultAsync(x => x.Id == orderId, cancellationToken);
        if (order is null || !(IsAdmin || IsAssignedDesigner(order))) return NotFound();
        if (order.Status is OrderStatus.Cancelled or OrderStatus.PendingDeposit) return Conflict("Proofs need an active order with a paid deposit.");
        if (order.Proofs.Any(x => x.Status == ProofStatus.Approved)) return Conflict("The customer has already approved a proof for this order.");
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
            RevisionNumber = order.Proofs.Select(x => x.RevisionNumber).DefaultIfEmpty(0).Max() + 1,
            FileUrl = await storage.SaveAsync(content, extension, cancellationToken),
            FileName = name.Length > 200 ? name[..200] : name,
            DesignerNote = string.IsNullOrWhiteSpace(note) ? null : note.Trim(),
            DesignerId = UserId
        };
        db.Proofs.Add(proof);
        notifications.ProofReady(order, proof);
        await db.SaveChangesAsync(cancellationToken);
        return Created($"/api/v1/proofs/{proof.Id}", ToResponse(proof));
    }

    /// <summary>The customer who placed the order approves the newest proof or asks for changes, with one comment.</summary>
    [HttpPost("{id:guid}/decision")]
    public async Task<IActionResult> Decide(Guid id, ProofDecision decision, CancellationToken cancellationToken)
    {
        var proof = await db.Proofs.FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
        var order = proof is null ? null : await db.Orders.Include(x => x.Proofs).FirstOrDefaultAsync(x => x.Id == proof.OrderId, cancellationToken);
        if (order is null || order.CustomerId != UserId) return NotFound();
        if (proof!.Status != ProofStatus.Uploaded) return Conflict("You have already answered this proof.");
        if (order.Proofs.Any(x => x.RevisionNumber > proof.RevisionNumber)) return Conflict("A newer proof is available. Please review that one.");
        var comment = decision.Comment?.Trim();
        if (comment?.Length > 2000) return BadRequest("Keep the comment under 2,000 characters.");
        if (!decision.Approved && string.IsNullOrWhiteSpace(comment)) return BadRequest("Tell the designer what to change.");
        if (decision.Approved && !decision.CheckedDetails)
            return BadRequest("Confirm that you have checked all names, spellings, dates and photos.");

        var status = decision.Approved ? ProofStatus.Approved : ProofStatus.RevisionRequested;
        proof.Status = status;
        proof.GeneralComment = string.IsNullOrWhiteSpace(comment) ? null : comment;
        proof.DecidedAt = proof.UpdatedAt = DateTime.UtcNow;
        var designerId = order.DesignerId ?? proof.DesignerId;
        var designer = await db.Users.FirstOrDefaultAsync(x => x.Id == designerId, cancellationToken);
        await notifications.ProofDecidedAsync(order, proof, designer, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        return Ok(ToResponse(proof));
    }

    [HttpPost("{id:guid}/print-file")]
    [Authorize(Roles = "SuperAdmin,Admin")]
    public async Task<IActionResult> GeneratePrintFile(Guid id)
    {
        var proof = await db.Proofs.FindAsync(id);
        if (proof is null) return NotFound();
        if (proof.Status != ProofStatus.Approved) return BadRequest("Only approved proofs can generate print files.");
        return Problem(statusCode: StatusCodes.Status501NotImplemented, title: "Print files are not generated yet.",
            detail: "CMYK conversion, bleed and margin checks are still to be built. Prepare this file with the printer for now.");
    }

    internal static object ToResponse(Proof proof) => new
    {
        proof.Id,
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
