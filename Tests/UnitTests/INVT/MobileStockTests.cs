using Microsoft.EntityFrameworkCore;
using ReactPosApi.DTOs;
using ReactPosApi.Models;
using ReactPosApi.Services;
using Xunit;
using static ReactPosApi.UnitTests.ACCT.Seed;

namespace ReactPosApi.UnitTests.INVT;

/// <summary>Mobile Stock In (Services/INVT/DeviceUnitService.cs): phones received by serial / IMEI, sold and returned</summary>
public class MobileStockTests
{
    private static ReceiveMobileUnitDto Phone(string serial, string? imei = null, decimal cost = 50000, decimal? sale = 60000,
        string model = "V2310", int ram = 8, int storage = 256) => new()
    {
        SerialNumber = serial, Imei = imei, PurchasePrice = cost, SalePrice = sale, Color = "Black",
        Specs = new MobileSpecsDto { Brand = "vivo", Model = model, RamGb = ram, StorageGb = storage, Chipset = "MT6789", OperatingSystem = "Android 15", RearCamera = "50 MP + 2 MP" },
        BatteryHealthPercent = 98, OsVersion = "Android 15",
    };

    private static ReceiveMobileStockDto Receive(params ReceiveMobileUnitDto[] units) =>
        new() { SupplierName = "Acme", Date = Day, Paid = 0, Units = units.ToList() };

    [Fact]
    public async Task Receiving_phones_makes_the_product_the_units_and_one_received_purchase()
    {
        using var t = new TestDb();
        var receipt = await new DeviceUnitService(t.Db).ReceiveAsync(Receive(Phone("SN1", "356938035643809"), Phone("SN2", cost: 52000)), "tester");

        t.Fresh();
        var product = t.Db.Products.Single();
        Assert.True(product.IsMobileDevice);
        Assert.Equal("vivo V2310 8GB/256GB", product.ProductName);
        Assert.Equal("vivo", product.Brand);
        Assert.Equal(8, product.RamGb);
        Assert.Equal("MT6789", product.Chipset);
        Assert.Equal(2, product.Quantity);
        Assert.Equal(60000, product.Price);
        Assert.Null(product.Category);                 // no "Mobile Phones" category
        Assert.Empty(t.Db.Categories);
        Assert.True(t.Db.Brands.Any(b => b.Value == "vivo"));

        var purchase = t.Db.Purchases.Include(p => p.Items).Single();
        Assert.Equal("MSI-0001", purchase.Reference);
        Assert.Equal("Received", purchase.Status);
        Assert.Equal(102000, purchase.Total);
        Assert.Equal(2, purchase.Items!.Count);
        Assert.Equal(new[] { "vivo V2310 8GB/256GB" }, receipt.ProductsCreated);

        var units = t.Db.DeviceUnits.OrderBy(u => u.Id).ToList();
        Assert.Equal(2, units.Count);
        Assert.All(units, u => Assert.Equal(DeviceUnitStatus.InStock, u.Status));
        Assert.Equal("356938035643809", units[0].Imei);
        Assert.Equal(purchase.Id, units[0].PurchaseId);
        Assert.Equal(52000, units[1].PurchaseCost);
        // the purchase price follows the latest received purchase
        Assert.Equal(52000, t.Db.ProductPurchasePrices.Single().PurchasePrice);
        AssertAllBalanced(t.Db);
    }

    private static ReceiveMobileUnitDto Iphone(string serial, string? pta) => new()
    {
        SerialNumber = serial, PurchasePrice = 150000, SalePrice = 175000, Color = "Sierra Blue", PtaStatus = pta,
        Specs = new MobileSpecsDto { Brand = "Apple", Model = "iPhone 13 Pro", StorageGb = 256 },
    };

    [Theory]
    [InlineData("PTA", "PTA")]
    [InlineData("non pta", "Non-PTA")]
    [InlineData("Non-PTA", "Non-PTA")]
    [InlineData("jv", "JV")]
    public async Task An_iphone_keeps_its_PTA_status(string given, string kept)
    {
        using var t = new TestDb();
        await new DeviceUnitService(t.Db).ReceiveAsync(Receive(Iphone("F2LX1", given), Phone("SN1")), null);
        t.Fresh();
        var unit = t.Db.DeviceUnits.Single(u => u.SerialNumber == "F2LX1");
        Assert.Equal(kept, unit.PtaStatus);
        // an Android phone has none
        Assert.Null(t.Db.DeviceUnits.Single(u => u.SerialNumber == "SN1").PtaStatus);
        Assert.Equal(kept, (await new DeviceUnitService(t.Db).ListAsync(null, null, null)).Single(u => u.SerialNumber == "F2LX1").PtaStatus);
    }

    [Fact]
    public async Task An_iphone_goes_to_the_product_of_its_model_and_storage_whatever_RAM_was_typed_before()
    {
        using var t = new TestDb();
        // a product made before, with a RAM typed by hand
        t.Db.Products.Add(new Product { ProductName = "Apple iPhone 13 Pro 256GB", Brand = "Apple", Model = "iPhone 13 Pro", RamGb = 6, StorageGb = 256, IsMobileDevice = true, ProductType = "single", Price = 1 });
        await t.Db.SaveChangesAsync();
        var service = new DeviceUnitService(t.Db);
        Assert.NotNull(await service.MatchAsync("Apple", "iPhone 13 Pro", null, 256));

        var phone = Iphone("F2LX1", "PTA");
        var typedRam = Iphone("F2LX2", "JV");
        typedRam.Specs.RamGb = 8;
        var receipt = await service.ReceiveAsync(Receive(phone, typedRam), null);

        t.Fresh();
        var product = t.Db.Products.Single();
        Assert.Empty(receipt.ProductsCreated);
        Assert.Equal(2, t.Db.DeviceUnits.Count(u => u.ProductId == product.Id));
        Assert.Equal(6, product.RamGb);
    }

    [Fact]
    public async Task A_new_iphone_product_has_no_RAM_in_its_name()
    {
        using var t = new TestDb();
        var phone = Iphone("F2LX1", "Non-PTA");
        phone.Specs.RamGb = 6;
        var receipt = await new DeviceUnitService(t.Db).ReceiveAsync(Receive(phone), null);
        Assert.Equal(new[] { "Apple iPhone 13 Pro 256GB" }, receipt.ProductsCreated);
        t.Fresh();
        Assert.Null(t.Db.Products.Single().RamGb);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Unlocked")]
    public async Task An_iphone_without_a_PTA_status_or_with_another_one_is_refused(string? pta)
    {
        using var t = new TestDb();
        var ex = await Assert.ThrowsAsync<BusinessRuleException>(() => new DeviceUnitService(t.Db).ReceiveAsync(Receive(Iphone("F2LX1", pta)), null));
        Assert.Contains("PTA", ex.Message);
        Assert.Empty(t.Db.DeviceUnits);
    }

    [Fact]
    public async Task An_iphone_without_a_colour_is_refused_and_an_android_is_not()
    {
        using var t = new TestDb();
        var phone = Iphone("F2LX1", "PTA");
        phone.Color = " ";
        var ex = await Assert.ThrowsAsync<BusinessRuleException>(() => new DeviceUnitService(t.Db).ReceiveAsync(Receive(phone), null));
        Assert.Contains("colour", ex.Message);
        var android = Phone("SN1");
        android.Color = null;
        await new DeviceUnitService(t.Db).ReceiveAsync(Receive(android), null);
        Assert.Single(t.Db.DeviceUnits);
    }

    [Fact]
    public async Task The_same_model_goes_to_the_same_product_and_other_storage_to_a_new_one()
    {
        using var t = new TestDb();
        var service = new DeviceUnitService(t.Db);
        await service.ReceiveAsync(Receive(Phone("SN1")), null);
        var second = await service.ReceiveAsync(Receive(Phone("SN2"), Phone("SN3", storage: 128)), null);

        t.Fresh();
        Assert.Equal(2, t.Db.Products.Count());
        Assert.Equal(2, t.Db.Products.Single(p => p.StorageGb == 256).Quantity);
        Assert.Equal("MSI-0002", second.Reference);
        Assert.Equal(new[] { "vivo V2310 8GB/128GB" }, second.ProductsCreated);

        var match = await new DeviceUnitService(t.Db).MatchAsync("Vivo", "V2310", 8, 256);
        Assert.NotNull(match);
        Assert.Equal(2, match!.UnitsInStock);
        Assert.Null(await new DeviceUnitService(t.Db).MatchAsync("vivo", "V2310", 12, 256));
    }

    [Fact]
    public async Task A_phone_in_stock_or_listed_twice_or_without_serial_is_refused()
    {
        using var t = new TestDb();
        var service = new DeviceUnitService(t.Db);
        await service.ReceiveAsync(Receive(Phone("SN1", "356938035643809")), null);

        var again = await Assert.ThrowsAsync<BusinessRuleException>(() => service.ReceiveAsync(Receive(Phone("OTHER", "356938035643809")), null));
        Assert.Contains("already in stock", again.Message);
        await Assert.ThrowsAsync<BusinessRuleException>(() => service.ReceiveAsync(Receive(Phone("SN5"), Phone("sn5")), null));
        await Assert.ThrowsAsync<BusinessRuleException>(() => service.ReceiveAsync(Receive(Phone("", null)), null));
        await Assert.ThrowsAsync<BusinessRuleException>(() => service.ReceiveAsync(Receive(Phone("SN6", "12345")), null));
        await Assert.ThrowsAsync<BusinessRuleException>(() => service.ReceiveAsync(new ReceiveMobileStockDto { Units = { Phone("SN7") } }, null));

        t.Fresh();
        Assert.Equal(1, t.Db.DeviceUnits.Count());
        Assert.Equal(1, t.Db.Products.Single().Quantity);
    }

    [Fact]
    public async Task A_sale_takes_the_chosen_or_oldest_units_and_gives_them_back_when_deleted()
    {
        using var t = new TestDb();
        await new DeviceUnitService(t.Db).ReceiveAsync(Receive(Phone("SN1"), Phone("SN2"), Phone("SN3")), null);
        var productId = t.Db.Products.Single().Id;
        var sales = new SaleService(t.Db);

        var item = new CreateSaleItemDto { ProductId = productId, ProductName = "vivo", Quantity = 1, UnitCost = 60000, TotalCost = 60000 };
        await sales.CreateAsync(new CreateSaleDto { CustomerName = "Walk-in", GrandTotal = 60000, Status = "Completed", Items = { item } });
        await sales.CreateAsync(new CreateSaleDto
        {
            CustomerName = "Walk-in", GrandTotal = 60000, Status = "Completed",
            Items = { new CreateSaleItemDto { ProductId = productId, ProductName = "vivo", Quantity = 1, UnitCost = 60000, TotalCost = 60000, SerialNumbers = new() { "SN3" } } },
        });

        t.Fresh();
        var units = t.Db.DeviceUnits.OrderBy(u => u.Id).ToList();
        Assert.Equal(DeviceUnitStatus.Sold, units[0].Status);       // oldest first
        Assert.Equal(DeviceUnitStatus.InStock, units[1].Status);
        Assert.Equal(DeviceUnitStatus.Sold, units[2].Status);       // chosen by serial
        Assert.Equal(1, t.Db.Products.Single().Quantity);

        await Assert.ThrowsAsync<BusinessRuleException>(() => new SaleService(t.Db).CreateAsync(new CreateSaleDto
        {
            CustomerName = "Walk-in", Items = { new CreateSaleItemDto { ProductId = productId, ProductName = "vivo", Quantity = 1, SerialNumbers = new() { "SN1" } } },
        }));

        t.Fresh();
        var firstSale = t.Db.DeviceUnits.Single(u => u.SerialNumber == "SN1").SaleId!.Value;
        Assert.True(await new SaleService(t.Db).DeleteAsync(firstSale));
        t.Fresh();
        Assert.Equal(DeviceUnitStatus.InStock, t.Db.DeviceUnits.Single(u => u.SerialNumber == "SN1").Status);
        Assert.Null(t.Db.DeviceUnits.Single(u => u.SerialNumber == "SN1").SaleId);
    }

    [Fact]
    public async Task Returning_a_purchase_line_returns_that_phone_and_a_sold_phone_cant_be_returned()
    {
        using var t = new TestDb();
        var receipt = await new DeviceUnitService(t.Db).ReceiveAsync(Receive(Phone("SN1"), Phone("SN2")), null);
        var productId = t.Db.Products.Single().Id;
        var sn2 = t.Db.DeviceUnits.Single(u => u.SerialNumber == "SN2");
        var sn1Line = t.Db.DeviceUnits.Single(u => u.SerialNumber == "SN1").PurchaseItemId!.Value;
        Assert.NotNull(sn2.PurchaseItemId);

        await DeviceUnitService.MarkReturnedAsync(t.Db, receipt.PurchaseId, new[] { (sn2.PurchaseItemId!.Value, (int?)productId, 1) }, "Returned to supplier (PRT-1)");
        t.Fresh();
        Assert.Equal(DeviceUnitStatus.Returned, t.Db.DeviceUnits.Single(u => u.SerialNumber == "SN2").Status);
        Assert.Equal(DeviceUnitStatus.InStock, t.Db.DeviceUnits.Single(u => u.SerialNumber == "SN1").Status);

        // SN1 is sold: its line can't be returned
        await new SaleService(t.Db).CreateAsync(new CreateSaleDto
        {
            CustomerName = "Walk-in", Items = { new CreateSaleItemDto { ProductId = productId, ProductName = "vivo", Quantity = 1 } },
        });
        t.Fresh();
        await Assert.ThrowsAsync<BusinessRuleException>(() => DeviceUnitService.MarkReturnedAsync(t.Db, receipt.PurchaseId, new[] { (sn1Line, (int?)productId, 1) }, "x"));

        await DeviceUnitService.UndoReturnAsync(t.Db, receipt.PurchaseId, new[] { (sn2.PurchaseItemId!.Value, (int?)productId, 1) });
        t.Fresh();
        Assert.Equal(DeviceUnitStatus.InStock, t.Db.DeviceUnits.Single(u => u.SerialNumber == "SN2").Status);
    }

    [Fact]
    public async Task The_colour_set_on_a_phone_product_goes_to_its_phones_without_one_and_the_list_shows_their_colours()
    {
        using var t = new TestDb();
        var product = new Product { ProductName = "Apple iPhone 14 128GB", Brand = "apple", Model = "iPhone 14", StorageGb = 128, IsMobileDevice = true, ProductType = "single", Price = 1, Quantity = 2 };
        t.Db.Products.Add(product);
        await t.Db.SaveChangesAsync();
        t.Db.DeviceUnits.AddRange(
            new DeviceUnit { ProductId = product.Id, SerialNumber = "A1", Status = DeviceUnitStatus.InStock, ReceivedAt = DateTime.UtcNow },
            new DeviceUnit { ProductId = product.Id, SerialNumber = "A2", Color = "Yellow", Status = DeviceUnitStatus.InStock, ReceivedAt = DateTime.UtcNow });
        await t.Db.SaveChangesAsync();
        var id = product.Id;
        t.Fresh();

        await new ProductService(t.Db, null!).UpdateAsync(id, new ReactPosApi.Controllers.ProductFormModel
        {
            ProductName = "Apple iPhone 14 128GB", Brand = "apple", Model = "iPhone 14", Color = "Blue", IsMobileDevice = true, StorageGb = 128, Price = 1,
        });
        t.Fresh();
        Assert.Equal("Blue", t.Db.DeviceUnits.Single(u => u.SerialNumber == "A1").Color);
        Assert.Equal("Yellow", t.Db.DeviceUnits.Single(u => u.SerialNumber == "A2").Color);   // a phone's own colour is kept
        Assert.Equal("/iphone-catalog/iphone-14--blue.webp", t.Db.ProductImages.Single(i => i.ProductId == id).ImagePath);
        var dto = await new ProductService(t.Db, null!).GetByIdAsync(id);
        Assert.Equal(new[] { "Blue", "Yellow" }, dto!.PhoneColors);
    }

    [Fact]
    public async Task A_phone_product_gets_its_stock_only_from_units()
    {
        using var t = new TestDb();
        var service = new ProductService(t.Db, null!);
        var dto = await service.CreateAsync(new ReactPosApi.Controllers.ProductFormModel
        {
            ProductName = "Galaxy S24", IsMobileDevice = true, Quantity = 5, Price = 200000, Brand = "samsung", Model = "SM-S921B", RamGb = 8, StorageGb = 256,
        });
        Assert.Equal(0, dto.Quantity);
        Assert.True(dto.IsMobileDevice);
        Assert.Equal(256, dto.StorageGb);
        Assert.Empty(t.Db.Purchases);   // no opening stock purchase for a phone product
    }
}
