using KeepSake.Domain;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace KeepSake.API.Controllers;

[ApiController]
[Route("api/v1/travel-books")]
[Authorize]
public sealed class TravelBooksController(KeepSakeDbContext db) : ControllerBase
{
    public sealed record TravelBookRequest(string Title, string TemplateName);
    public sealed record PageRequest(int PageNumber, string LayoutJson);

    [HttpPost("orders/{orderId:guid}")]
    public async Task<IActionResult> Create(Guid orderId, TravelBookRequest request)
    {
        if (!await db.Orders.AnyAsync(x => x.Id == orderId)) return NotFound("Order not found.");
        var book = new TravelBook { OrderId = orderId, Title = request.Title, TemplateName = request.TemplateName };
        db.TravelBooks.Add(book);
        await db.SaveChangesAsync();
        return Created($"/api/v1/travel-books/{book.Id}", book);
    }

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Get(Guid id) =>
        await db.TravelBooks.Include(x => x.Pages).FirstOrDefaultAsync(x => x.Id == id) is { } book
            ? Ok(book) : NotFound();

    [HttpPut("{id:guid}/pages/{pageNumber:int}")]
    public async Task<IActionResult> SavePage(Guid id, int pageNumber, PageRequest request)
    {
        var book = await db.TravelBooks.FindAsync(id);
        if (book is null) return NotFound();
        var page = await db.TravelBookPages.FirstOrDefaultAsync(x => x.TravelBookId == id && x.PageNumber == pageNumber);
        if (page is null)
        {
            page = new TravelBookPage { TravelBookId = id, PageNumber = pageNumber };
            db.TravelBookPages.Add(page);
        }
        page.LayoutJson = request.LayoutJson;
        await db.SaveChangesAsync();
        return Ok(page);
    }
}
