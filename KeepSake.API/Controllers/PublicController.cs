using KeepSake.Domain;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace KeepSake.API.Controllers;

[ApiController]
[Route("api/v1/public")]
[AllowAnonymous]
public sealed class PublicController(KeepSakeDbContext db) : ControllerBase
{
    [HttpGet("stats")]
    [ProducesResponseType(typeof(PublicStatsResponse), StatusCodes.Status200OK)]
    public async Task<ActionResult<PublicStatsResponse>> GetStats(CancellationToken cancellationToken)
    {
        var stats = new PublicStatsResponse(
            await db.Events.CountAsync(cancellationToken),
            await db.Photos.CountAsync(cancellationToken),
            DateTimeOffset.UtcNow);
        return Ok(stats);
    }

    [HttpGet("site-settings")]
    public async Task<IActionResult> GetSiteSettings(CancellationToken cancellationToken)
    {
        var settings = await db.SiteSettings.AsNoTracking().ToDictionaryAsync(x => x.Key, x => x.Value, cancellationToken);
        return Ok(new
        {
            template = settings.GetValueOrDefault("landing.template", "editorial"),
            theme = settings.GetValueOrDefault("landing.theme", "light")
        });
    }

    public sealed record PublicStatsResponse(int Events, int Photos, DateTimeOffset UpdatedAtUtc);
}
