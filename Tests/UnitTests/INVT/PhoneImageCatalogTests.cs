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

    [Theory]
    [InlineData("iPhone 17", "Sage", "/iphone-catalog/iphone-17--sage.webp")]
    [InlineData("iPhone 13 mini", "(PRODUCT)RED", "/iphone-catalog/iphone-13--product-red.webp")]
    [InlineData("iPhone 11 Pro Max", "Space Grey", "/iphone-catalog/iphone-11-pro--space-gray.webp")]
    [InlineData("iPhone 16 Pro", "Natural", "/iphone-catalog/iphone-16-pro--natural-titanium.webp")]
    [InlineData("iPhone 17 Pro Max", "cosmic orange", "/iphone-catalog/iphone-17-pro--cosmic-orange.webp")]
    [InlineData("iPhone 17", "Mist Blue", null)]        // no photo of this colour: none rather than another colour
    [InlineData("iPhone 17", null, null)]
    [InlineData("V2310", "Black", null)]
    public void Finds_the_photo_of_the_colour(string model, string? color, string? photo) =>
        Assert.Equal(photo, PhoneImageCatalog.PhotoFor(model, null, color));

    [Fact]
    public void Every_colour_photo_is_of_a_known_design_and_has_a_file()
    {
        var designs = PhoneImageCatalog.Models.Select(m => m.Image).ToHashSet();
        Assert.All(PhoneImageCatalog.Colors, c =>
        {
            var parts = c.Image.Split("--");
            Assert.Equal(2, parts.Length);
            Assert.Contains(parts[0], designs);
            Assert.Equal(parts[1], PhoneImageCatalog.Slug(parts[1]));
            Assert.StartsWith("https://commons.wikimedia.org/wiki/File:", c.Source);
        });
        Assert.Equal(PhoneImageCatalog.Colors.Length, PhoneImageCatalog.Colors.Select(c => c.Image).Distinct().Count());
    }

    private static ReceiveMobileStockDto Receive(params ReceiveMobileUnitDto[] units) =>
        new() { SupplierName = "Acme", Paid = 0, Units = units.ToList() };

    private static ReceiveMobileUnitDto IPhone(string serial, string model = "iPhone 13 Pro", int storage = 128, string? color = "Sierra Blue") => new()
    {
        SerialNumber = serial, Color = color, PurchasePrice = 150000, SalePrice = 175000, PtaStatus = "PTA",
        Specs = new MobileSpecsDto { Brand = "Apple", Model = model, StorageGb = storage, RamGb = 6, ProductName = $"Apple {model} 6GB/{storage}GB" },
    };

    [Fact]
    public async Task A_received_iPhone_gets_the_photo_of_its_colour_once()
    {
        using var t = new TestDb();
        await PhoneImageCatalog.SeedAsync(t.Db);
        var config = new Microsoft.Extensions.Configuration.ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["ProductCatalog:ImageBaseUrl"] = Base + "/" }).Build();

        // the first phone's colour has no photo: the second's is used
        await new DeviceUnitService(t.Fresh(), config).ReceiveAsync(Receive(IPhone("SN1", color: "Graphite"), IPhone("SN2")), "tester");
        await new DeviceUnitService(t.Fresh(), config).ReceiveAsync(Receive(IPhone("SN3")), "tester");   // same product again

        var db = t.Fresh();
        var product = db.Products.Single();
        var image = db.ProductImages.Single();
        Assert.Equal(product.Id, image.ProductId);
        Assert.Equal(Base + "/iphone-catalog/iphone-13-pro--sierra-blue.webp", image.ImagePath);
        Assert.Equal(t.TenantId, image.TenantId);
    }

    [Fact]
    public async Task A_phone_in_a_colour_without_a_photo_gets_none()
    {
        using var t = new TestDb();
        await new DeviceUnitService(t.Fresh()).ReceiveAsync(Receive(IPhone("SN1", "iPhone 17", color: "Mist Blue")), "tester");
        Assert.Empty(t.Fresh().ProductImages);
    }

    [Fact]
    public async Task On_start_old_model_pictures_go_and_phones_get_the_photo_of_their_colour()
    {
        using var t = new TestDb();
        var own = new Product { ProductName = "Apple iPhone 15 128GB", Model = "iPhone 15", Brand = "Apple", IsMobileDevice = true, ProductType = "single", Price = 1 };
        var vivo = new Product { ProductName = "vivo V2310 8GB/256GB", Model = "V2310", Brand = "Vivo", IsMobileDevice = true, ProductType = "single", Price = 1 };
        var old = new Product { ProductName = "Apple iPhone 12 64GB", Model = "iPhone 12", Brand = "Apple", IsMobileDevice = true, ProductType = "single", Price = 1 };
        var wrong = new Product { ProductName = "Apple iPhone 17 256GB", Model = "iPhone 17", Brand = "Apple", IsMobileDevice = true, ProductType = "single", Price = 1 };
        var noPhoto = new Product { ProductName = "Apple iPhone 16 128GB", Model = "iPhone 16", Brand = "Apple", IsMobileDevice = true, ProductType = "single", Price = 1, Color = "Teal" };
        t.Db.Products.AddRange(own, vivo, old, wrong, noPhoto);
        t.Db.SaveChanges();
        t.Db.ProductImages.AddRange(
            new ProductImage { ProductId = own.Id, ImagePath = "/uploads/products/mine.jpg" },
            new ProductImage { ProductId = wrong.Id, ImagePath = Base + "/iphone-catalog/iphone-17.png" },     // lavender, phone is white
            new ProductImage { ProductId = noPhoto.Id, ImagePath = Base + "/iphone-catalog/iphone-16.png" });
        t.Db.DeviceUnits.AddRange(
            new DeviceUnit { ProductId = old.Id, SerialNumber = "A1", Color = "Black", Condition = "Used", Status = DeviceUnitStatus.InStock, ReceivedAt = DateTime.UtcNow },
            new DeviceUnit { ProductId = wrong.Id, SerialNumber = "B1", Color = "Lavender", Condition = "Used", Status = DeviceUnitStatus.Sold, ReceivedAt = DateTime.UtcNow.AddDays(-2) },
            new DeviceUnit { ProductId = wrong.Id, SerialNumber = "B2", Color = "White", Condition = "Used", Status = DeviceUnitStatus.InStock, ReceivedAt = DateTime.UtcNow });
        t.Db.SaveChanges();

        Assert.Equal(2, await PhoneImageCatalog.BackfillAsync(t.Create(0), Base));
        Assert.Equal(0, await PhoneImageCatalog.BackfillAsync(t.Create(0), Base));

        var images = t.Fresh().ProductImages.ToList();
        Assert.Equal("/uploads/products/mine.jpg", images.Single(i => i.ProductId == own.Id).ImagePath);
        Assert.Equal(Base + "/iphone-catalog/iphone-12--black.webp", images.Single(i => i.ProductId == old.Id).ImagePath);
        Assert.Equal(Base + "/iphone-catalog/iphone-17--white.webp", images.Single(i => i.ProductId == wrong.Id).ImagePath);
        Assert.DoesNotContain(images, i => i.ProductId == vivo.Id || i.ProductId == noPhoto.Id);
    }
}
