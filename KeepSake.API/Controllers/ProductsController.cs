using KeepSake.API.Services;
using KeepSake.Domain;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace KeepSake.API.Controllers;

[ApiController]
[Route("api/v1/products")]
public sealed class ProductsController(KeepSakeDbContext db) : ControllerBase
{
    [AllowAnonymous]
    [HttpGet]
    public async Task<IActionResult> GetAll([FromQuery] bool onlyActive = true, CancellationToken cancellationToken = default)
    {
        var settings = await ProductPricing.GetSettingsAsync(db, cancellationToken);
        var includeInactive = !onlyActive && (User.IsInRole("SuperAdmin") || User.IsInRole("Admin"));
        var products = await db.Products.AsNoTracking().Include(x => x.Options)
            .Where(x => includeInactive || x.IsActive)
            .OrderBy(x => x.Type).ThenBy(x => x.CreatedAt)
            .ToListAsync(cancellationToken);
        return Ok(products.Select(product =>
            {
                var options = ProductPricing.ToResponses(product, settings, DateTime.UtcNow);
                return new
                {
                    product.Id,
                    product.Type,
                    product.Name,
                    product.Description,
                    product.KindName,
                    product.Specification,
                    product.ImageUrl,
                    product.IsActive,
                    basePrice = options.Count == 0 ? (decimal?)null : options.Min(option => option.CurrentPrice),
                    priceOptions = options,
                    product.MinimumQuantity,
                    product.MaximumQuantity,
                    pricePending = options.Count == 0,
                    vatInclusive = true
                };
            }));
    }

    [AllowAnonymous]
    [HttpGet("{id:guid}/price")]
    public async Task<IActionResult> CalculatePrice(
        Guid id,
        [FromQuery] int quantity = 1,
        [FromQuery] Guid[]? priceRuleIds = null,
        [FromQuery] int? pageCount = null,
        [FromQuery] string? optionKey = null,
        CancellationToken cancellationToken = default)
    {
        var product = await db.Products.AsNoTracking().Include(x => x.Options).FirstOrDefaultAsync(x => x.Id == id && x.IsActive, cancellationToken);
        if (product is null) return NotFound();
        if (quantity < product.MinimumQuantity || quantity > product.MaximumQuantity)
            return BadRequest($"Choose a quantity from {product.MinimumQuantity} to {product.MaximumQuantity}. Larger quantities need a quote.");
        if (priceRuleIds is { Length: > 0 })
            return BadRequest("Select a page-count price option instead.");
        var settings = await ProductPricing.GetSettingsAsync(db, cancellationToken);
        if (product.Options.Count == 0) return Conflict($"The price of {product.Name} is to be confirmed.");
        var option = ProductPricing.SelectOption(product, pageCount, optionKey);
        if (option is null) return BadRequest("Choose one of the available options.");
        var unitPrice = ProductPricing.ToResponses(product, settings, DateTime.UtcNow)
            .Single(current => current.Key == option.Key).CurrentPrice;
        return Ok(new
        {
            productId = id,
            quantity,
            unitPrice,
            total = unitPrice * quantity,
            pageCount = option.PageCount,
            option.Name,
            vatInclusive = true
        });
    }
}
