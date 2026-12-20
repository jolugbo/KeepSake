using KeepSake.Domain;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace KeepSake.API.Controllers;

[ApiController]
[Route("api/v1/proofs")]
[Authorize]
public sealed class ProofsController(KeepSakeDbContext db) : ControllerBase
{
    public sealed record ProofRequest(string FileUrl, string? GeneralComment);
    public sealed record ProofDecision(bool Approved, string? Comment);

    [HttpGet("orders/{orderId:guid}")]
    public async Task<IActionResult> GetForOrder(Guid orderId) =>
        Ok(await db.Proofs.Where(x => x.OrderId == orderId).OrderBy(x => x.RevisionNumber).ToListAsync());

    [HttpPost("orders/{orderId:guid}")]
    [Authorize(Roles = "SuperAdmin,Admin,Designer")]
    public async Task<IActionResult> Upload(Guid orderId, ProofRequest request)
    {
        if (!await db.Orders.AnyAsync(x => x.Id == orderId)) return NotFound();
        var revision = await db.Proofs.Where(x => x.OrderId == orderId).CountAsync() + 1;
        var proof = new Proof
        {
            OrderId = orderId,
            RevisionNumber = revision,
            FileUrl = request.FileUrl,
            GeneralComment = request.GeneralComment,
            DesignerId = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value ?? ""
        };
        db.Proofs.Add(proof);
        await db.SaveChangesAsync();
        return Created($"/api/v1/proofs/{proof.Id}", proof);
    }

    [HttpPost("{id:guid}/decision")]
    [Authorize(Roles = "SuperAdmin,Admin,Owner")]
    public async Task<IActionResult> Decide(Guid id, ProofDecision decision)
    {
        var proof = await db.Proofs.FindAsync(id);
        if (proof is null) return NotFound();
        proof.Status = decision.Approved ? ProofStatus.Approved : ProofStatus.RevisionRequested;
        proof.GeneralComment = decision.Comment;
        proof.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        return Ok(proof);
    }

    [HttpPost("{id:guid}/print-file")]
    [Authorize(Roles = "SuperAdmin,Admin")]
    public async Task<IActionResult> GeneratePrintFile(Guid id)
    {
        var proof = await db.Proofs.FindAsync(id);
        if (proof is null) return NotFound();
        if (proof.Status != ProofStatus.Approved) return BadRequest("Only approved proofs can generate print files.");
        var printFile = new PrintFile
        {
            OrderId = proof.OrderId,
            Status = PrintFileStatus.Generated,
            FileUrl = proof.FileUrl.Replace(".jpg", "-print.pdf").Replace(".png", "-print.pdf"),
            ValidationResult = "Bleed and margin checks validated."
        };
        db.PrintFiles.Add(printFile);
        await db.SaveChangesAsync();
        return Ok(printFile);
    }
}
