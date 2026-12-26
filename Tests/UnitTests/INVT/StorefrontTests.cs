using ReactPosApi.Models;
using ReactPosApi.Services;
using Xunit;

namespace ReactPosApi.UnitTests.INVT;

/// <summary>The public website's inventory (Services/INVT/StorefrontService.cs)</summary>
public class StorefrontTests
{
    private static Product Phone(TestDb t, string name, decimal price = 50000, bool show = true, string brand = "Apple")
    {
        var p = new Product { ProductName = name, Price = price, ProductType = "single", IsMobileDevice = true, Brand = brand, RamGb = 6, StorageGb = 128, ShowOnWebsite = show };
        t.Db.Products.Add(p);
        t.Db.SaveChanges();
        return p;
    }

    private static void Unit(TestDb t, Product p, string status = DeviceUnitStatus.InStock, string condition = DeviceUnitCondition.Used, string? color = "Black", decimal? health = 91, string? pta = null)
    {
        t.Db.DeviceUnits.Add(new DeviceUnit
        {
            ProductId = p.Id, Status = status, Condition = condition, Color = color, BatteryHealthPercent = health,
            Imei = "356789012345678", SerialNumber = "SER123", PurchaseCost = 40000, SupplierName = "Acme", PtaStatus = pta,
        });
        t.Db.SaveChanges();
    }

    [Fact]
    public async Task Lists_items_in_stock_with_phones_counted_by_unit()
    {
        using var t = new TestDb();
        var y17 = Phone(t, "Vivo Y17s");
        Unit(t, y17, condition: DeviceUnitCondition.Used, color: "Black", health: 88);
        Unit(t, y17, condition: DeviceUnitCondition.New, color: "Green", health: null);
        Unit(t, y17, condition: DeviceUnitCondition.Used, color: "black");
        Unit(t, y17, status: DeviceUnitStatus.Sold);
        var soldOut = Phone(t, "Vivo Y03t");
        Unit(t, soldOut, status: DeviceUnitStatus.Sold);
        t.Db.Products.Add(new Product { ProductName = "Charger", Price = 900, Quantity = 12, ProductType = "single", Color = "White", ShowOnWebsite = true });
        t.Db.Products.Add(new Product { ProductName = "Cover", Price = 400, Quantity = 0, ProductType = "single", ShowOnWebsite = true });
        t.Db.Products.Add(new Product { ProductName = "Not picked", Price = 700, Quantity = 5, ProductType = "single" });
        Unit(t, Phone(t, "Not picked phone", show: false));
        t.Db.SaveChanges();

        var items = await new StorefrontService(t.Fresh()).GetItemsAsync();

        Assert.Equal(new[] { "Charger", "Vivo Y17s" }, items.Select(i => i.Name).OrderBy(n => n));
        var phone = items.Single(i => i.Name == "Vivo Y17s");
        Assert.True(phone.IsPhone);
        Assert.Equal(3, phone.InStock);
        Assert.Equal(new[] { "Used", "New" }, phone.Conditions);
        Assert.Equal(new[] { "Black", "Green" }, phone.Colors);   // same color in another case is one color
        Assert.Equal(3, phone.Units.Count);
        Assert.Equal(88, phone.Units[0].BatteryHealthPercent);
        Assert.Equal(6, phone.RamGb);
        var charger = items.Single(i => i.Name == "Charger");
        Assert.Equal(12, charger.InStock);
        Assert.Equal(new[] { "White" }, charger.Colors);
        Assert.Equal(900, charger.Price);
    }

    [Fact]
    public async Task Phones_other_than_iphones_are_never_listed()
    {
        using var t = new TestDb();
        var vivo = Phone(t, "Vivo Y17s", brand: "Vivo");
        Unit(t, vivo);
        var iphone = Phone(t, "iPhone 13 128GB", brand: "");
        Unit(t, iphone);

        Assert.Equal(new[] { "iPhone 13 128GB" }, (await new StorefrontService(t.Fresh()).GetItemsAsync()).Select(i => i.Name));
        Assert.Null(await new StorefrontService(t.Fresh()).GetItemAsync(vivo.Id));
        Assert.False((await new WebsiteProductService(t.Fresh()).GetAllAsync()).Single(x => x.Id == vivo.Id).Sellable);
    }

    [Fact]
    public async Task Only_picked_products_show_and_a_hidden_price_is_left_out()
    {
        using var t = new TestDb();
        var hidden = Phone(t, "Price on request");
        Unit(t, hidden);
        var notPicked = Phone(t, "Not on website", show: false);
        Unit(t, notPicked);
        t.Db.Products.Add(new Product { ProductName = "No price yet", Price = 0, Quantity = 5, ProductType = "single", ShowOnWebsite = true });
        t.Db.SaveChanges();

        var service = new WebsiteProductService(t.Create(t.TenantId));
        await service.UpdateAsync(new() { ProductIds = { hidden.Id }, ShowPrice = false });
        var list = await service.GetAllAsync();
        Assert.False(list.Single(x => x.Id == hidden.Id).ShowPrice);
        Assert.True(list.Single(x => x.Id == hidden.Id).ShowOnWebsite);
        Assert.Equal(1, list.Single(x => x.Id == notPicked.Id).InStock);

        var items = await new StorefrontService(t.Create(t.TenantId)).GetItemsAsync();
        Assert.Equal(new[] { "No price yet", "Price on request" }, items.Select(i => i.Name).OrderBy(n => n));
        Assert.All(items, i => Assert.Null(i.Price));
        Assert.Null(await new StorefrontService(t.Create(t.TenantId)).GetItemAsync(notPicked.Id));

        await service.UpdateAsync(new() { ProductIds = { notPicked.Id }, ShowOnWebsite = true });
        Assert.NotNull(await new StorefrontService(t.Create(t.TenantId)).GetItemAsync(notPicked.Id));
        await Assert.ThrowsAsync<BusinessRuleException>(() => service.UpdateAsync(new() { ProductIds = { 99999 }, ShowOnWebsite = true }));
    }

    [Fact]
    public async Task Never_shows_cost_supplier_imei_or_serial()
    {
        using var t = new TestDb();
        var p = Phone(t, "Vivo Y17s");
        Unit(t, p);

        var item = await new StorefrontService(t.Create(t.TenantId)).GetItemAsync(p.Id);

        var json = System.Text.Json.JsonSerializer.Serialize(item);
        Assert.DoesNotContain("356789012345678", json);
        Assert.DoesNotContain("SER123", json);
        Assert.DoesNotContain("40000", json);
        Assert.DoesNotContain("Acme", json);
    }

    [Fact]
    public async Task A_sold_out_item_is_not_found_and_other_shops_stock_is_not_seen()
    {
        using var t = new TestDb();
        var p = Phone(t, "Vivo Y03t");
        Unit(t, p, status: DeviceUnitStatus.Sold);

        Assert.Null(await new StorefrontService(t.Create(t.TenantId)).GetItemAsync(p.Id));
        Assert.Empty(await new StorefrontService(t.Create(t.TenantId + 1)).GetItemsAsync());
        Assert.Empty(await new StorefrontService(t.Create(0)).GetItemsAsync());   // no shop set: nothing
    }

    [Fact]
    public async Task Each_iphone_unit_shows_its_PTA_status()
    {
        using var t = new TestDb();
        var p = Phone(t, "Apple iPhone 13 128GB");
        Unit(t, p, pta: "PTA");
        Unit(t, p, pta: "JV");
        Unit(t, p, pta: " ");

        var phone = (await new StorefrontService(t.Fresh()).GetItemsAsync()).Single();

        Assert.Equal(new string?[] { "PTA", "JV", null }, phone.Units.OrderBy(u => u.Id).Select(u => u.PtaStatus));
    }
}
