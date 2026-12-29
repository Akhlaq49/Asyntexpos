using Microsoft.Extensions.Configuration;
using ReactPosApi.DTOs;
using ReactPosApi.Models;
using ReactPosApi.Services;
using Xunit;

namespace ReactPosApi.UnitTests.INVT;

/// <summary>Pictures of iPhone models (Services/INVT/PhoneImageCatalog.cs)</summary>
public class PhoneImageCatalogTests
{
    private const string Base = "https://pos.example";

    [Theory]
    [InlineData("iPhone 13 Pro Max", null, "iphone 13 pro max")]
    [InlineData(null, "Apple iPhone 13 4GB/128GB", "iphone 13")]
    [InlineData("iPhone14,5", "Apple iPhone14,5 4GB/128GB", "iphone 13")]
    [InlineData("iPhone18,3", "Apple iPhone18,3 8GB/256GB", "iphone 17")]
    [InlineData("iPhone18,2", null, "iphone 17 pro max")]
    [InlineData("iPhone18,4", null, "iphone air")]
    [InlineData("iPhone XS Max", null, "iphone xs max")]
    [InlineData("iPhone SE (3rd generation)", null, "iphone se")]
    [InlineData("iPhone 16e", null, "iphone 16e")]
    [InlineData("iPhone Air", null, "iphone air")]
    [InlineData("iPhone Fold", null, "iphone duo")]
    [InlineData("V2310", "vivo V2310 8GB/256GB", null)]
    public void Reads_the_model_key(string? model, string? name, string? key) =>
        Assert.Equal(key, PhoneImageCatalog.KeyFor(model, name));

    [Fact]
    public void Every_model_has_a_picture_and_a_unique_key()
    {
        Assert.Equal(PhoneImageCatalog.Models.Length, PhoneImageCatalog.Models.Select(m => PhoneImageCatalog.Key(m.ModelName)).Distinct().Count());
        Assert.All(PhoneImageCatalog.Models, m => Assert.Equal(PhoneImageCatalog.Key(m.ModelName), PhoneImageCatalog.KeyFor(m.ModelName, null)));
        Assert.All(PhoneImageCatalog.Models, m => Assert.StartsWith("https://commons.wikimedia.org/wiki/File:", m.Source));
    }

    [Fact]
    public async Task Seeding_twice_keeps_one_row_per_model()
    {
        using var t = new TestDb();
        await PhoneImageCatalog.SeedAsync(t.Db);
        await PhoneImageCatalog.SeedAsync(t.Fresh());
        Assert.Equal(PhoneImageCatalog.Models.Length, t.Fresh().PhoneModelImages.Count());
        Assert.Equal("/iphone-catalog/iphone-13-pro.png", t.Db.PhoneModelImages.Single(r => r.ModelKey == "iphone 13 pro max").ImagePath);
    }

    private static ReceiveMobileStockDto Receive(params ReceiveMobileUnitDto[] units) =>
        new() { SupplierName = "Acme", Paid = 0, Units = units.ToList() };

    private static ReceiveMobileUnitDto IPhone(string serial, string model = "iPhone 13 Pro", int storage = 128) => new()
    {
        SerialNumber = serial, PurchasePrice = 150000, SalePrice = 175000, PtaStatus = "PTA",
        Specs = new MobileSpecsDto { Brand = "Apple", Model = model, StorageGb = storage, RamGb = 6, ProductName = $"Apple {model} 6GB/{storage}GB" },
    };

    [Fact]
    public async Task A_received_iPhone_gets_its_models_picture_once()
    {
        using var t = new TestDb();
        await PhoneImageCatalog.SeedAsync(t.Db);
        var config = new Microsoft.Extensions.Configuration.ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["ProductCatalog:ImageBaseUrl"] = Base + "/" }).Build();

        await new DeviceUnitService(t.Fresh(), config).ReceiveAsync(Receive(IPhone("SN1"), IPhone("SN2")), "tester");
        await new DeviceUnitService(t.Fresh(), config).ReceiveAsync(Receive(IPhone("SN3")), "tester");   // same product again

        var db = t.Fresh();
        var product = db.Products.Single();
        var image = db.ProductImages.Single();
        Assert.Equal(product.Id, image.ProductId);
        Assert.Equal(Base + "/iphone-catalog/iphone-13-pro.png", image.ImagePath);
        Assert.Equal(t.TenantId, image.TenantId);
    }

    [Fact]
    public async Task A_product_with_its_own_picture_keeps_it_and_other_phones_get_none()
    {
        using var t = new TestDb();
        await PhoneImageCatalog.SeedAsync(t.Db);
        var own = new Product { ProductName = "Apple iPhone 15 128GB", Model = "iPhone 15", Brand = "Apple", IsMobileDevice = true, ProductType = "single", Price = 1 };
        var vivo = new Product { ProductName = "vivo V2310 8GB/256GB", Model = "V2310", Brand = "Vivo", IsMobileDevice = true, ProductType = "single", Price = 1 };
        var old = new Product { ProductName = "Apple iPhone 12 64GB", Model = "iPhone 12", Brand = "Apple", IsMobileDevice = true, ProductType = "single", Price = 1 };
        t.Db.Products.AddRange(own, vivo, old);
        t.Db.SaveChanges();
        t.Db.ProductImages.Add(new ProductImage { ProductId = own.Id, ImagePath = "/uploads/products/mine.jpg" });
        t.Db.SaveChanges();

        // on start, phones received before the catalog get their picture (any company)
        Assert.Equal(1, await PhoneImageCatalog.BackfillAsync(t.Create(0), Base));
        Assert.Equal(0, await PhoneImageCatalog.BackfillAsync(t.Create(0), Base));

        var images = t.Fresh().ProductImages.ToList();
        Assert.Equal("/uploads/products/mine.jpg", images.Single(i => i.ProductId == own.Id).ImagePath);
        Assert.Equal(Base + "/iphone-catalog/iphone-12.png", images.Single(i => i.ProductId == old.Id).ImagePath);
        Assert.DoesNotContain(images, i => i.ProductId == vivo.Id);
    }
}
