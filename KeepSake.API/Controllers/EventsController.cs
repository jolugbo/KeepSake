using KeepSake.Domain;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace KeepSake.API.Controllers;

[ApiController]
[Route("api/v1/events")]
[Authorize]
public sealed class EventsController(KeepSakeDbContext db) : ControllerBase
{
    public sealed record EventRequest(string Name, string? Description, DateTime EventDate,
        DateTime? ContentDeadline, DateTime? ProofDeadline);

    [HttpGet]
    public async Task<IActionResult> GetAll([FromQuery] EventStatus? status) =>
        Ok(await db.Events.Where(x => !status.HasValue || x.Status == status).ToListAsync());

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Get(Guid id) =>
        await db.Events.FindAsync(id) is { } item ? Ok(item) : NotFound();

    [HttpPost]
    [Authorize(Roles = "SuperAdmin,Admin,Owner")]
    public async Task<IActionResult> Create(EventRequest request)
    {
        var item = new Event
        {
            Name = request.Name,
            Description = request.Description,
            EventDate = request.EventDate,
            ContentDeadline = request.ContentDeadline,
            ProofDeadline = request.ProofDeadline,
            OwnerId = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value ?? "",
            Status = EventStatus.Draft
        };
        db.Events.Add(item);
        await db.SaveChangesAsync();
        return CreatedAtAction(nameof(Get), new { id = item.Id }, item);
    }

    [HttpPut("{id:guid}")]
    [Authorize(Roles = "SuperAdmin,Admin,Owner")]
    public async Task<IActionResult> Update(Guid id, EventRequest request)
    {
        var item = await db.Events.FindAsync(id);
        if (item is null) return NotFound();
        item.Name = request.Name;
        item.Description = request.Description;
        item.EventDate = request.EventDate;
        item.ContentDeadline = request.ContentDeadline;
        item.ProofDeadline = request.ProofDeadline;
        item.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        return Ok(item);
    }

    [HttpPost("{id:guid}/publish")]
    [Authorize(Roles = "SuperAdmin,Admin")]
    public async Task<IActionResult> Publish(Guid id)
    {
        var item = await db.Events.FindAsync(id);
        if (item is null) return NotFound();
        item.Status = EventStatus.Published;
        await db.SaveChangesAsync();
        return Ok(item);
    }

    [AllowAnonymous]
    [HttpGet("guest/{guestCode}")]
    public async Task<IActionResult> GetGuestPage(string guestCode)
    {
        var item = await db.Events.Include(x => x.Orders).FirstOrDefaultAsync(x => x.GuestCode == guestCode);
        return item is null ? NotFound() : Ok(item);
    }
}
