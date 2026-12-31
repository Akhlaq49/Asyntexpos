using Microsoft.EntityFrameworkCore;
using ReactPosApi.Data;
using ReactPosApi.Models;
using ReactPosApi.Services;
using Xunit;

namespace ReactPosApi.UnitTests.INVT;

/// <summary>Categories, brands and units of a phone and accessories shop (Services/INVT/ShopLookupSeed.cs)</summary>
public class ShopLookupSeedTests
{
    [Fact]
    public async Task A_company_gets_the_lists_once_and_keeps_its_own()
    {
        using var t = new TestDb();
        // what the shop has already: Mobile Stock In made these, and one it deleted
        t.Db.Categories.Add(new Category { Name = "Cables", Slug = "cables" });
        t.Db.Brands.Add(new Brand { Value = "apple", Label = "Apple" });
        t.Db.Units.Add(new Unit { Value = "pcs", Label = "pieces" });
        var gone = new Brand { Value = "nokia", Label = "Nokia" };
        t.Db.Brands.Add(gone);
        t.Db.SaveChanges();
        t.Db.Brands.Remove(gone);
        t.Db.SaveChanges();

        var added = await ShopLookupSeed.SeedAllAsync(t.Create(0));
        Assert.True(added > 0);
        Assert.Equal(0, await ShopLookupSeed.SeedAllAsync(t.Create(0)));

        var db = t.Fresh();
        Assert.Equal(ShopLookupSeed.Categories.Length, db.Categories.Count());
        Assert.Single(db.Categories, c => c.Name == "Cables");
        Assert.DoesNotContain(db.Categories, c => c.Name == "Mobile Phones" || c.Name == "Accessories");
        Assert.Contains(db.Categories, c => c.Name == "Chargers & Adapters" && c.Slug == "chargers-adapters");
        Assert.Single(db.Brands, b => b.Value == "apple");
        Assert.DoesNotContain(db.Brands, b => b.Value == "nokia");          // deleted by the shop: not back
        Assert.Contains(db.Brands, b => b.Value == "one-plus" || b.Value == "oneplus");
        Assert.Single(db.Units, u => u.Value == "pcs");
        Assert.Contains(db.Units, u => u.Value == "box" && u.Label == "Box");
        Assert.All(db.Categories, c => Assert.Equal(t.TenantId, c.TenantId));
    }
}
