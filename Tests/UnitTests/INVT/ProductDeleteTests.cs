using Microsoft.EntityFrameworkCore;
using ReactPosApi.DTOs;
using ReactPosApi.Models;
using ReactPosApi.Services;
using Xunit;

namespace ReactPosApi.UnitTests.INVT;

/// <summary>Deleting a product whose phones were received (Services/INVT/ProductService.cs DeleteAsync)</summary>
public class ProductDeleteTests
{
    private static ReceiveMobileUnitDto Phone(string serial, string imei) => new()
    {
        SerialNumber = serial, Imei = imei, PurchasePrice = 50000, SalePrice = 60000, Color = "Black",
        Specs = new MobileSpecsDto { Brand = "vivo", Model = "V2310", RamGb = 8, StorageGb = 256 },
    };

    private static async Task<int> ReceiveAsync(TestDb t, params ReceiveMobileUnitDto[] phones)
    {
        await new DeviceUnitService(t.Fresh()).ReceiveAsync(new ReceiveMobileStockDto { SupplierName = "Acme", Units = phones.ToList() }, "tester");
        return t.Fresh().Products.Single().Id;
    }

    [Fact]
    public async Task A_product_whose_phones_are_sold_is_deleted_and_its_history_stays()
    {
        using var t = new TestDb();
        var id = await ReceiveAsync(t, Phone("SN1", "356938035643809"));
        var unit = t.Db.DeviceUnits.Single();
        unit.Status = DeviceUnitStatus.Sold;
        t.Db.SaveChanges();

        Assert.Equal((true, (string?)null), await new ProductService(t.Fresh(), null!).DeleteAsync(id));

        var db = t.Fresh();
        Assert.Empty(db.Products);
        Assert.Single(db.DeviceUnits);                        // the phone sold is still on record
        Assert.Single(db.Purchases);
        Assert.NotEmpty(await new DeviceUnitService(db).ListAsync(null, null, null));
    }

    [Fact]
    public async Task A_product_with_phones_in_stock_is_not_deleted_and_says_how_to_take_them_out()
    {
        using var t = new TestDb();
        var id = await ReceiveAsync(t, Phone("SN1", "356938035643809"), Phone("SN2", "356938035643817"));

        var (ok, error) = await new ProductService(t.Fresh(), null!).DeleteAsync(id);
        Assert.False(ok);
        Assert.Contains("2 phone(s) of this product are still in stock", error);
        Assert.Contains("356938035643809", error);
        Assert.Contains("Remove from stock", error);
        Assert.Single(t.Fresh().Products);
        Assert.Equal(2, t.Fresh().DeviceUnits.Count(u => u.Status == DeviceUnitStatus.InStock));

        // once both are out of stock (removed), the product can go
        foreach (var unitId in t.Fresh().DeviceUnits.Select(u => u.Id).ToList()) await new DeviceUnitService(t.Fresh()).RemoveFromStockAsync(unitId, "Test entry", "tester");
        Assert.Equal((true, (string?)null), await new ProductService(t.Fresh(), null!).DeleteAsync(id));
    }

    [Fact]
    public async Task A_product_never_stocked_is_deleted_as_before()
    {
        using var t = new TestDb();
        var p = new Product { ProductName = "Earbuds", ProductType = "single", Price = 1500, Quantity = 3 };
        t.Db.Products.Add(p);
        t.Db.SaveChanges();
        Assert.Equal((true, (string?)null), await new ProductService(t.Fresh(), null!).DeleteAsync(p.Id));
        Assert.Empty(t.Fresh().Products);
        Assert.False(await new ProductService(t.Fresh(), null!).DeleteAsync(p.Id) is (true, _));
    }
}
