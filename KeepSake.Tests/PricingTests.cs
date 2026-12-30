using KeepSake.API.Services;
using KeepSake.Domain;

namespace KeepSake.Tests;

/// <summary>The client's price list: what a customer is charged, and when the launch price applies.</summary>
public sealed class PricingTests
{
    private static readonly DateTime Today = new(2027, 2, 26, 12, 0, 0, DateTimeKind.Utc);

    private static Dictionary<string, string> Launch(string? start, string? end)
    {
        var settings = new Dictionary<string, string>();
        if (start is not null) settings["launch.startDate"] = start;
        if (end is not null) settings["launch.endDate"] = end;
        return settings;
    }

    private static Product Photobook() => new()
    {
        Type = ProductType.HardcoverPhotobook,
        Options =
        [
            new() { Key = "24", Name = "24 pages", PageCount = 24, RegularPrice = 60000m, LaunchPrice = 50000m, SortOrder = 0 },
            new() { Key = "36", Name = "36 pages", PageCount = 36, RegularPrice = 75000m, LaunchPrice = 60000m, SortOrder = 1 },
            new() { Key = "48", Name = "48 pages", PageCount = 48, RegularPrice = 90000m, LaunchPrice = 70000m, SortOrder = 2 }
        ]
    };

    private static Product Magazine() => new()
    {
        Type = ProductType.PreEventMagazine,
        MinimumQuantity = 100,
        Options =
        [
            new() { Key = "12", Name = "12 pages", PageCount = 12, RegularPrice = 4000m, SortOrder = 0 },
            new() { Key = "16", Name = "16 pages", PageCount = 16, RegularPrice = 5000m, SortOrder = 1 },
            new() { Key = "20", Name = "20 pages", PageCount = 20, RegularPrice = 6000m, SortOrder = 2 }
        ]
    };

    [Theory]
    [InlineData("2027-02-26", "2027-03-26", "2027-02-26", true)]   // first day
    [InlineData("2027-02-26", "2027-03-26", "2027-03-10", true)]
    [InlineData("2027-02-26", "2027-03-26", "2027-03-26", true)]   // last day
    [InlineData("2027-02-26", "2027-03-26", "2027-03-27", false)]  // the day after
    [InlineData("2027-02-26", "2027-03-26", "2027-02-25", false)]  // the day before
    public void The_launch_price_runs_from_the_first_to_the_last_day_inclusive(string start, string end, string day, bool active) =>
        Assert.Equal(active, ProductPricing.IsLaunchPriceActive(Launch(start, end), DateTime.Parse(day + "T23:59:00Z").ToUniversalTime()));

    [Fact]
    public void Without_launch_dates_or_with_unreadable_ones_the_regular_price_applies()
    {
        Assert.False(ProductPricing.IsLaunchPriceActive(Launch(null, null), Today));
        Assert.False(ProductPricing.IsLaunchPriceActive(Launch("2027-02-26", null), Today));
        Assert.False(ProductPricing.IsLaunchPriceActive(Launch("soon", "later"), Today));
    }

    [Fact]
    public void During_the_launch_each_photobook_size_costs_its_launch_price()
    {
        var prices = ProductPricing.ToResponses(Photobook(), Launch("2027-02-26", "2027-03-26"), Today)
            .ToDictionary(option => option.Key, option => option.CurrentPrice);
        Assert.Equal(50000m, prices["24"]);
        Assert.Equal(60000m, prices["36"]);
        Assert.Equal(70000m, prices["48"]);
    }

    [Fact]
    public void After_the_launch_each_photobook_size_costs_its_regular_price()
    {
        var prices = ProductPricing.ToResponses(Photobook(), Launch("2027-02-26", "2027-03-26"), Today.AddDays(30))
            .ToDictionary(option => option.Key, option => option.CurrentPrice);
        Assert.Equal(60000m, prices["24"]);
        Assert.Equal(75000m, prices["36"]);
        Assert.Equal(90000m, prices["48"]);
    }

    [Fact]
    public void Magazines_have_no_launch_price_so_the_launch_does_not_change_them()
    {
        var launch = ProductPricing.ToResponses(Magazine(), Launch("2027-02-26", "2027-03-26"), Today);
        var regular = ProductPricing.ToResponses(Magazine(), Launch("2027-02-26", "2027-03-26"), Today.AddDays(60));
        Assert.Equal(new[] { 4000m, 5000m, 6000m }, launch.Select(option => option.CurrentPrice));
        Assert.Equal(launch.Select(option => option.CurrentPrice), regular.Select(option => option.CurrentPrice));
        Assert.All(launch, option => Assert.False(option.LaunchPriceActive));
    }

    [Fact]
    public void Options_are_listed_in_the_order_set_by_the_admin()
    {
        var product = Photobook();
        product.Options.Single(option => option.Key == "48").SortOrder = -1;
        Assert.Equal(new[] { "48", "24", "36" }, ProductPricing.ToResponses(product, Launch(null, null), Today).Select(option => option.Key));
    }

    [Fact]
    public void An_option_is_found_by_its_key_or_by_a_page_count_that_is_unique()
    {
        var product = Photobook();
        Assert.Equal("36", ProductPricing.SelectOption(product, null, "36")?.Key);
        Assert.Equal("48", ProductPricing.SelectOption(product, 48, null)?.Key);
        Assert.Equal("24", ProductPricing.SelectOption(product, 24, "24")?.Key);
    }

    [Fact]
    public void A_key_and_page_count_that_disagree_or_an_unknown_size_find_nothing()
    {
        var product = Photobook();
        Assert.Null(ProductPricing.SelectOption(product, 24, "36"));
        Assert.Null(ProductPricing.SelectOption(product, 30, null));
        Assert.Null(ProductPricing.SelectOption(product, null, "60"));
        Assert.Null(ProductPricing.SelectOption(product, null, null));
    }

    [Fact]
    public void Two_options_with_the_same_page_count_are_never_guessed()
    {
        var product = Photobook();
        product.Options.Add(new ProductOption { Key = "36-deluxe", Name = "36 pages deluxe", PageCount = 36, RegularPrice = 95000m });
        Assert.Null(ProductPricing.SelectOption(product, 36, null));
        Assert.Equal("36-deluxe", ProductPricing.SelectOption(product, 36, "36-deluxe")?.Key);
    }

    [Fact]
    public void The_Post_Event_Magazine_has_no_options_until_its_price_is_confirmed()
    {
        var product = new Product { Type = ProductType.PostEventMagazine };
        Assert.Empty(ProductPricing.ToResponses(product, Launch(null, null), Today));
    }
}
