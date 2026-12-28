using System.Globalization;
using KeepSake.Domain;
using Microsoft.EntityFrameworkCore;

namespace KeepSake.API.Services;

public sealed record ProductPriceOption(string Key, string Name, int? PageCount, decimal RegularPrice, decimal? LaunchPrice);
public sealed record ProductPriceOptionResponse(
    string Key,
    string Name,
    int? PageCount,
    decimal RegularPrice,
    decimal? LaunchPrice,
    decimal CurrentPrice,
    bool LaunchPriceActive);

public static class ProductPricing
{
    private static readonly IReadOnlyDictionary<ProductType, ProductPriceOption[]> OriginalOptions =
        new Dictionary<ProductType, ProductPriceOption[]>
        {
            [ProductType.TravelBook] =
            [
                new("24", "24 pages", 24, 60000m, 50000m),
                new("36", "36 pages", 36, 75000m, 60000m),
                new("48", "48 pages", 48, 90000m, 70000m)
            ],
            [ProductType.HardcoverPhotobook] =
            [
                new("24", "24 pages", 24, 60000m, 50000m),
                new("36", "36 pages", 36, 75000m, 60000m),
                new("48", "48 pages", 48, 90000m, 70000m)
            ],
            [ProductType.PreEventMagazine] =
            [
                new("12", "12 pages", 12, 4000m, null),
                new("16", "16 pages", 16, 5000m, null),
                new("20", "20 pages", 20, 6000m, null)
            ],
            [ProductType.PostEventMagazine] = []
        };

    public static async Task<Dictionary<string, string>> GetSettingsAsync(
        KeepSakeDbContext db,
        CancellationToken cancellationToken) =>
        await db.SiteSettings.AsNoTracking().ToDictionaryAsync(x => x.Key, x => x.Value, cancellationToken);

    private static IReadOnlyList<ProductPriceOption> GetOriginalOptions(
        ProductType type,
        IReadOnlyDictionary<string, string> settings)
    {
        var prefix = $"pricing.{type}.";
        if (type == ProductType.PostEventMagazine)
        {
            if (!bool.TryParse(settings.GetValueOrDefault(prefix + "confirmed"), out var confirmed) || !confirmed ||
                !TryPrice(settings, prefix + "confirmedPrice", out var confirmedPrice) || confirmedPrice <= 0)
                return [];
            return [new ProductPriceOption("confirmed", "Confirmed unit price", null, confirmedPrice, null)];
        }

        if (!OriginalOptions.TryGetValue(type, out var defaults)) return [];
        return defaults.Select(option => new ProductPriceOption(
            option.Key,
            option.Name,
            option.PageCount,
            TryPrice(settings, prefix + option.Key + ".regular", out var regular) ? regular : option.RegularPrice,
            option.LaunchPrice.HasValue
                ? TryPrice(settings, prefix + option.Key + ".launch", out var launch) ? launch : option.LaunchPrice
                : null)).ToArray();
    }

    /// <summary>
    /// Copies the prices that used to live in code and site settings into the database, once.
    /// After this, admins own every product's options.
    /// </summary>
    public static async Task MoveOptionsToDatabaseAsync(KeepSakeDbContext db, CancellationToken cancellationToken = default)
    {
        const string marker = "catalog.optionsInDatabase";
        var settings = await GetSettingsAsync(db, cancellationToken);
        if (settings.ContainsKey(marker)) return;
        foreach (var product in await db.Products.Include(x => x.Options).ToListAsync(cancellationToken))
        {
            if (product.Type == ProductType.PreEventMagazine) product.MinimumQuantity = 100;
            product.Specification ??= product.Type switch
            {
                ProductType.PreEventMagazine => "Softcover, stapled, A4 portrait (8.25 × 11.85 inches)",
                ProductType.PostEventMagazine => "A4 portrait (8.25 × 11.85 inches)",
                _ => "Hardcover, A4 portrait (8.25 × 11.85 inches)"
            };
            if (product.Options.Count > 0) continue;
            var order = 0;
            foreach (var option in GetOriginalOptions(product.Type, settings))
                db.ProductOptions.Add(new ProductOption
                {
                    ProductId = product.Id, Key = option.Key, Name = option.Name, PageCount = option.PageCount,
                    RegularPrice = option.RegularPrice, LaunchPrice = option.LaunchPrice, SortOrder = order++
                });
        }
        db.SiteSettings.Add(new SiteSetting { Key = marker, Value = "true" });
        await db.SaveChangesAsync(cancellationToken);
    }

    public static IReadOnlyList<ProductPriceOptionResponse> ToResponses(
        Product product,
        IReadOnlyDictionary<string, string> settings,
        DateTime utcNow)
    {
        var launchActive = IsLaunchPriceActive(settings, utcNow);
        return product.Options.OrderBy(option => option.SortOrder).Select(option =>
        {
            var useLaunch = launchActive && option.LaunchPrice.HasValue;
            return new ProductPriceOptionResponse(option.Key, option.Name, option.PageCount, option.RegularPrice,
                option.LaunchPrice, useLaunch ? option.LaunchPrice!.Value : option.RegularPrice, useLaunch);
        }).ToArray();
    }

    public static bool IsLaunchPriceActive(IReadOnlyDictionary<string, string> settings, DateTime utcNow)
    {
        var today = DateOnly.FromDateTime(utcNow);
        return DateOnly.TryParse(settings.GetValueOrDefault("launch.startDate"), CultureInfo.InvariantCulture, out var start) &&
               DateOnly.TryParse(settings.GetValueOrDefault("launch.endDate"), CultureInfo.InvariantCulture, out var end) &&
               start <= today && today <= end;
    }

    private static bool TryPrice(IReadOnlyDictionary<string, string> settings, string key, out decimal price) =>
        decimal.TryParse(settings.GetValueOrDefault(key), NumberStyles.Number, CultureInfo.InvariantCulture, out price);

    public static ProductOption? SelectOption(Product product, int? pageCount, string? optionKey)
    {
        if (optionKey is not null)
            return product.Options.SingleOrDefault(option => option.Key == optionKey &&
                (!pageCount.HasValue || option.PageCount == pageCount));
        if (!pageCount.HasValue) return null;
        var matches = product.Options.Where(option => option.PageCount == pageCount).Take(2).ToArray();
        return matches.Length == 1 ? matches[0] : null;
    }

    public static async Task SaveSettingsAsync(
        KeepSakeDbContext db,
        IReadOnlyDictionary<string, string> values,
        CancellationToken cancellationToken)
    {
        var existing = await db.SiteSettings
            .Where(item => values.Keys.Contains(item.Key))
            .ToDictionaryAsync(item => item.Key, cancellationToken);
        foreach (var (key, value) in values)
        {
            if (existing.TryGetValue(key, out var setting))
            {
                setting.Value = value;
                setting.UpdatedAt = DateTime.UtcNow;
            }
            else
            {
                db.SiteSettings.Add(new SiteSetting { Key = key, Value = value });
            }
        }
    }
}
