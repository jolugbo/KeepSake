using System.Text.Json;
using KeepSake.Domain;
using Microsoft.EntityFrameworkCore;

namespace KeepSake.API.Services;

/// <summary>One approved design that guests of an event can order a copy of.</summary>
public sealed record CopyOffer(Guid SourceItemId, Product Product, ProductOption Option);

/// <summary>Finds the event owner's approved designs. Guests can only order copies of these.</summary>
public sealed class EventCopies(KeepSakeDbContext db)
{
    public async Task<List<CopyOffer>> ForEventAsync(Guid eventId, string ownerId, CancellationToken token)
    {
        if (ownerId.Length == 0) return [];
        var orders = await db.Orders.AsNoTracking().AsSplitQuery().Include(x => x.Items).Include(x => x.Proofs)
            .Where(x => x.EventId == eventId && x.CustomerId == ownerId && x.Status != OrderStatus.Cancelled)
            .OrderBy(x => x.CreatedAt).ToListAsync(token);
        var orderIds = orders.Select(order => order.Id).ToArray();
        var books = await db.TravelBooks.AsNoTracking().Where(book => orderIds.Contains(book.OrderId)).ToDictionaryAsync(book => book.OrderId, token);
        var designed = orders.SelectMany(order => order.Items.OrderBy(item => item.CreatedAt)
            .Where(item => item.DesignKind != DesignKind.Copy && OrderFlow.IsDesigned(order, item, books.GetValueOrDefault(order.Id)))).ToArray();
        var productIds = designed.Select(item => item.ProductId).Distinct().ToArray();
        var products = await db.Products.AsNoTracking().Include(x => x.Options)
            .Where(x => x.IsActive && productIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, token);
        return designed.Select(item => products.TryGetValue(item.ProductId, out var product) && FindOption(product, item) is { } option
            ? new CopyOffer(item.Id, product, option) : null).OfType<CopyOffer>().ToList();
    }

    private static ProductOption? FindOption(Product product, OrderItem item)
    {
        var chosen = JsonSerializer.Deserialize<JsonElement>(item.OptionsJson);
        if (chosen.ValueKind != JsonValueKind.Array || chosen.GetArrayLength() == 0) return null;
        var key = chosen[0].TryGetProperty("key", out var keyValue) ? keyValue.GetString() : null;
        int? pages = chosen[0].TryGetProperty("pageCount", out var pageValue) && pageValue.ValueKind == JsonValueKind.Number ? pageValue.GetInt32() : null;
        // An admin may have replaced the option since. The same number of pages still fits the design.
        return product.Options.FirstOrDefault(option => option.Key == key && option.PageCount == pages)
            ?? (pages is null ? null : product.Options.FirstOrDefault(option => option.PageCount == pages));
    }
}
