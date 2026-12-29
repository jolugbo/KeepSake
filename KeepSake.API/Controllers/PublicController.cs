using System.Text.Json.Serialization;
using KeepSake.API.Services;
using KeepSake.Domain;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;

namespace KeepSake.API.Controllers;

[ApiController]
[Route("api/v1/public")]
[AllowAnonymous]
public sealed class PublicController(KeepSakeDbContext db, NotificationService notifications) : ControllerBase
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

    public sealed record EnquiryRequest(
        [property: JsonConverter(typeof(JsonStringEnumConverter<EnquiryKind>))] EnquiryKind Kind, string? Name, string? Email, string? Phone, string? ProductName, int? Quantity, string? Message);

    /// <summary>A quote request for a larger quantity or an unpriced product, or a question from the help page.</summary>
    [HttpPost("enquiries")]
    [EnableRateLimiting("account")]
    public async Task<IActionResult> SendEnquiry(EnquiryRequest request, CancellationToken cancellationToken)
    {
        static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        var (name, email, phone, product, message) = (Clean(request.Name), Clean(request.Email), Clean(request.Phone), Clean(request.ProductName), Clean(request.Message));
        if (!Enum.IsDefined(request.Kind)) return BadRequest("Unknown kind of message.");
        if (name is null || name.Length > 200) return BadRequest("Enter your name.");
        if (email is null || email.Length > 254 || !new System.ComponentModel.DataAnnotations.EmailAddressAttribute().IsValid(email)) return BadRequest("Enter a valid email address.");
        if (phone?.Length > 40) return BadRequest("Phone number must be 40 characters or fewer.");
        if (message?.Length > 2000) return BadRequest("Keep your message under 2,000 characters.");
        if (request.Kind == EnquiryKind.Quote && (product is null || product.Length > 120 || request.Quantity is not (>= 1 and <= 1_000_000)))
            return BadRequest("Choose a product and say how many copies you need.");
        if (request.Kind == EnquiryKind.Question && message is null) return BadRequest("Write your question.");
        var enquiry = new Enquiry
        {
            Kind = request.Kind, Name = name, Email = email, Phone = phone, Message = message,
            ProductName = request.Kind == EnquiryKind.Quote ? product : null,
            Quantity = request.Kind == EnquiryKind.Quote ? request.Quantity : null
        };
        db.Enquiries.Add(enquiry);
        await notifications.EnquiryReceivedAsync(enquiry, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        return Ok(new { message = "Thank you. We have your message and will answer by email." });
    }

    public sealed record PublicStatsResponse(int Events, int Photos, DateTimeOffset UpdatedAtUtc);
}
