using ReactPosApi.DTOs;
using ReactPosApi.Models;
using ReactPosApi.Services;
using Xunit;
using static ReactPosApi.UnitTests.ACCT.Seed;

namespace ReactPosApi.UnitTests.SALE;

/// <summary>Warranty chosen at Mobile Stock In, and Sales > Warranted items (Services/SALE/WarrantedItemsService.cs)</summary>
public class WarrantedItemsTests
{
    private static ReceiveMobileUnitDto Phone(string serial, string? warranty) => new()
    {
        SerialNumber = serial, PurchasePrice = 50000, SalePrice = 60000, Color = "Black", Warranty = warranty,
        Specs = new MobileSpecsDto { Brand = "vivo", Model = "V2310", RamGb = 8, StorageGb = 256 },
    };

    private static ReceiveMobileStockDto Receive(params ReceiveMobileUnitDto[] units) =>
        new() { SupplierName = "Acme", Date = Day, Units = units.ToList() };

    private static void Warranties(TestDb t)
    {
        t.Db.Warranties.Add(new Warranty { Name = "Shop warranty", Duration = 6, Period = "Month" });
        t.Db.Warranties.Add(new Warranty { Name = "One year", Duration = 1, Period = "Year" });
        t.Db.SaveChanges();
    }

    [Fact]
    public async Task A_phone_keeps_its_warranty_and_it_runs_from_the_day_it_is_sold()
    {
        using var t = new TestDb();
        Warranties(t);
        await new DeviceUnitService(t.Db).ReceiveAsync(Receive(Phone("SN1", "shop warranty"), Phone("SN2", null)), null);
        t.Fresh();
        var units = await new DeviceUnitService(t.Db).ListAsync(null, null, null);
        Assert.Equal("Shop warranty (6 Months)", units.Single(u => u.SerialNumber == "SN1").Warranty);
        Assert.Null(units.Single(u => u.SerialNumber == "SN2").Warranty);

        var productId = t.Db.Products.Single().Id;
        await new SaleService(t.Db).CreateAsync(new CreateSaleDto
        {
            CustomerName = "Ali", GrandTotal = 120000, Status = "Completed",
            Items = { new CreateSaleItemDto { ProductId = productId, ProductName = "vivo", Quantity = 2, UnitCost = 60000, TotalCost = 120000, SerialNumbers = new() { "SN1", "SN2" } } },
        });
        t.Fresh();

        var list = await new WarrantedItemsService(t.Db).ListAsync();
        var row = Assert.Single(list);
        var sale = t.Db.Sales.Single();
        Assert.Equal(("Phone", "SN1", "Ali", "Shop warranty (6 Months)"), (row.Kind, row.SerialNumber, row.CustomerName, row.Warranty));
        Assert.Equal(sale.SaleDate.Date, row.StartsAt);
        Assert.Equal(sale.SaleDate.Date.AddMonths(6), row.EndsAt);
    }

    [Fact]
    public async Task A_warranty_that_is_not_on_the_warranties_page_is_refused()
    {
        using var t = new TestDb();
        Warranties(t);
        var ex = await Assert.ThrowsAsync<BusinessRuleException>(() => new DeviceUnitService(t.Db).ReceiveAsync(Receive(Phone("SN1", "Lifetime")), null));
        Assert.Contains("Lifetime", ex.Message);
        t.Fresh();
        Assert.Empty(t.Db.DeviceUnits);
    }

    [Fact]
    public async Task An_accessory_sold_is_listed_with_its_products_warranty_and_unsold_or_unwarranted_ones_are_not()
    {
        using var t = new TestDb();
        Warranties(t);
        var charger = Product(t.Db, "Charger", 2000);
        var cable = Product(t.Db, "Cable", 500);
        var c = t.Db.Products.Single(p => p.Id == charger);
        c.Warranty = "One year"; c.Quantity = 10;
        t.Db.Products.Single(p => p.Id == cable).Quantity = 10;
        t.Db.SaveChanges();

        await new SaleService(t.Db).CreateAsync(new CreateSaleDto
        {
            CustomerName = "Walk-in", GrandTotal = 4500, Status = "Completed",
            Items =
            {
                new CreateSaleItemDto { ProductId = charger, ProductName = "Charger", Quantity = 2, UnitCost = 2000, TotalCost = 4000 },
                new CreateSaleItemDto { ProductId = cable, ProductName = "Cable", Quantity = 1, UnitCost = 500, TotalCost = 500 },
            },
        });
        t.Fresh();

        var row = Assert.Single(await new WarrantedItemsService(t.Db).ListAsync());
        Assert.Equal(("Accessory", "Charger", 2, "One year (1 Year)"), (row.Kind, row.ProductName, row.Quantity, row.Warranty));
        Assert.Equal(row.StartsAt.AddYears(1), row.EndsAt);
    }
}
