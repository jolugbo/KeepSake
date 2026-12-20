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
    public async Task<IActionResult> GetAll([FromQuery] bool onlyActive = true) =>
        Ok(await db.Products.AsNoTracking()
            .Where(x => !onlyActive || x.IsActive)
            .OrderBy(x => x.Type)
            .Select(product => new
            {
                product.Id,
                product.Type,
                product.Name,
                product.Description,
                product.IsActive,
                product.BasePrice,
                priceRules = product.PriceRules.Where(rule => rule.IsActive).OrderBy(rule => rule.Name).Select(rule => new
                {
                    rule.Id,
                    rule.Name,
                    rule.Parameter,
                    rule.PriceAdjustment
                }).ToList()
            }).ToListAsync());

    [AllowAnonymous]
    [HttpGet("{id:guid}/price")]
    public async Task<IActionResult> CalculatePrice(Guid id, [FromQuery] int quantity = 1, [FromQuery] Guid[]? priceRuleIds = null)
    {
        var product = await db.Products.Include(x => x.PriceRules).FirstOrDefaultAsync(x => x.Id == id);
        if (product is null) return NotFound();
        if (quantity is < 1 or > 100) return BadRequest("Quantity must be between 1 and 100.");
        var selectedIds = priceRuleIds ?? [];
        var selectedRules = product.PriceRules.Where(rule => rule.IsActive && selectedIds.Contains(rule.Id)).ToList();
        if (selectedRules.Count != selectedIds.Distinct().Count()) return BadRequest("One or more selected options are unavailable.");
        var adjustments = selectedRules.Sum(x => x.PriceAdjustment);
        var unitPrice = product.BasePrice + adjustments;
        if (unitPrice < 0) return BadRequest("Selected options make the product price negative.");
        return Ok(new
        {
            productId = id,
            quantity,
            unitPrice,
            total = unitPrice * quantity,
            selectedOptions = selectedRules.Select(rule => new { rule.Id, rule.Name, rule.Parameter, rule.PriceAdjustment })
        });
    }

    [Authorize(Roles = "SuperAdmin,Admin")]
    [HttpPost]
    public async Task<IActionResult> Create(Product product)
    {
        db.Products.Add(product);
        await db.SaveChangesAsync();
        return CreatedAtAction(nameof(GetAll), new { }, product);
    }

    [Authorize(Roles = "SuperAdmin,Admin")]
    [HttpPut("{id:guid}")]
    public async Task<IActionResult> Update(Guid id, Product request)
    {
        var item = await db.Products.FindAsync(id);
        if (item is null) return NotFound();
        item.Name = request.Name;
        item.Description = request.Description;
        item.BasePrice = request.BasePrice;
        item.IsActive = request.IsActive;
        item.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        return Ok(item);
    }

    [Authorize(Roles = "SuperAdmin,Admin")]
    [HttpPost("{id:guid}/rules")]
    public async Task<IActionResult> AddRule(Guid id, PriceRule rule)
    {
        if (!await db.Products.AnyAsync(x => x.Id == id)) return NotFound();
        rule.ProductId = id;
        db.PriceRules.Add(rule);
        await db.SaveChangesAsync();
        return Ok(rule);
    }
}
