using Microsoft.EntityFrameworkCore;
using ReactPosApi.DTOs;
using ReactPosApi.Models;
using ReactPosApi.Services;
using Xunit;
using static ReactPosApi.UnitTests.ACCT.Seed;
using C = ReactPosApi.Services.LedgerChart;

namespace ReactPosApi.UnitTests.INVT;

/// <summary>Accessories Stock In (Services/INVT/AccessoryStockService.cs): items without an IMEI received by quantity</summary>
public class AccessoryStockTests
{
    private static ReceiveAccessoryStockDto Receive(decimal paid, params ReceiveAccessoryLineDto[] lines) =>
        new() { SupplierName = "Acme", SupplierRef = "INV-77", Date = Day, Paid = paid, PaymentMethod = "Bank", Lines = lines.ToList() };

    private static ReceiveAccessoryLineDto Line(int productId, int qty, decimal cost, decimal? sale = 1000) =>
        new() { ProductId = productId, Quantity = qty, UnitCost = cost, SalePrice = sale };

    [Fact]
    public async Task Receiving_adds_stock_and_records_one_received_purchase_with_its_payment()
    {
        using var t = new TestDb();
        var charger = Product(t.Db, "Charger", price: 900);
        var cover = Product(t.Db, "Cover", price: 400);

        var receipt = await new AccessoryStockService(t.Db).ReceiveAsync(Receive(5000, Line(charger, 10, 600, sale: 950), Line(cover, 20, 150, sale: 450)), "tester");

        t.Fresh();
        Assert.Equal(10, t.Db.Products.Single(p => p.Id == charger).Quantity);
        Assert.Equal(20, t.Db.Products.Single(p => p.Id == cover).Quantity);
        Assert.Equal(950, t.Db.Products.Single(p => p.Id == charger).Price);   // the sale price on the line becomes the product's
        Assert.Equal(450, t.Db.Products.Single(p => p.Id == cover).Price);

        var purchase = t.Db.Purchases.Include(p => p.Items).Single();
        Assert.Equal("ASI-0001", purchase.Reference);
        Assert.Equal("Received", purchase.Status);
        Assert.Equal("Acme", purchase.SupplierName);
        Assert.Equal("INV-77", purchase.SupplierRef);
        Assert.Equal(9000, purchase.Total);
        Assert.Equal(5000, purchase.Paid);
        Assert.Equal(2, purchase.Items!.Count);
        Assert.Equal(6000, purchase.Items.Single(i => i.ProductId == charger).TotalCost);

        var payment = t.Db.PurchasePayments.Single();
        Assert.Equal(5000, payment.Amount);
        Assert.Equal("Bank", payment.Method);
        Assert.Equal("ASI-0001-P1", payment.Reference);

        Assert.Equal(9000, receipt.Total);
        Assert.Equal(10, receipt.Lines.Single(l => l.ProductId == charger).InStock);
        Assert.Equal(600, t.Db.ProductPurchasePrices.Single(p => p.ProductId == charger).PurchasePrice);

        // the purchase posts like any received purchase: stock up, supplier owed
        var e = Entry(t.Db, VoucherType.Purchase, purchase.Id);
        Assert.Equal(9000, e[C.Stock]);
        Assert.Equal(-9000, e[C.Payable]);
        AssertAllBalanced(t.Db);
    }

    [Fact]
    public async Task Next_receipt_gets_the_next_reference_and_adds_to_the_stock()
    {
        using var t = new TestDb();
        var charger = Product(t.Db, "Charger");
        var service = new AccessoryStockService(t.Db);
        await service.ReceiveAsync(Receive(0, Line(charger, 5, 600)), null);
        var second = await service.ReceiveAsync(Receive(0, Line(charger, 3, 650)), null);

        t.Fresh();
        Assert.Equal("ASI-0002", second.Reference);
        Assert.Equal(8, t.Db.Products.Single().Quantity);
        Assert.Equal(0, t.Db.PurchasePayments.Count());
        Assert.Equal(650, t.Db.ProductPurchasePrices.Single().PurchasePrice);   // the latest cost
    }

    [Fact]
    public async Task Phones_are_refused_they_come_in_through_mobile_stock_in()
    {
        using var t = new TestDb();
        var phone = new Product { ProductName = "vivo V2310 8GB/256GB", SKU = "VIVO", Price = 60000, ProductType = "single", IsMobileDevice = true };
        t.Db.Products.Add(phone);
        t.Db.SaveChanges();

        var ex = await Assert.ThrowsAsync<BusinessRuleException>(() => new AccessoryStockService(t.Db).ReceiveAsync(Receive(0, Line(phone.Id, 2, 50000)), null));
        Assert.Contains("Mobile Stock In", ex.Message);
        t.Fresh();
        Assert.Equal(0, t.Db.Products.Single().Quantity);
        Assert.Empty(t.Db.Purchases);
    }

    [Theory]
    [InlineData(0, 100, 0, "quantity")]
    [InlineData(2, -1, 0, "cost")]
    [InlineData(2, 0, 0, "purchase price")]
    [InlineData(2, 100, 500, "more than the total")]
    [InlineData(2, 100, -5, "negative")]
    public async Task Bad_lines_and_payments_are_refused_and_nothing_is_saved(int qty, decimal cost, decimal paid, string message)
    {
        using var t = new TestDb();
        var charger = Product(t.Db, "Charger");

        var ex = await Assert.ThrowsAsync<BusinessRuleException>(() => new AccessoryStockService(t.Db).ReceiveAsync(Receive(paid, Line(charger, qty, cost)), null));
        Assert.Contains(message, ex.Message);
        t.Fresh();
        Assert.Equal(0, t.Db.Products.Single().Quantity);
        Assert.Empty(t.Db.Purchases);
    }

    [Fact]
    public async Task A_supplier_and_at_least_one_existing_product_are_needed()
    {
        using var t = new TestDb();
        var charger = Product(t.Db, "Charger");
        var service = new AccessoryStockService(t.Db);

        var noSupplier = Receive(0, Line(charger, 1, 10));
        noSupplier.SupplierName = " ";
        Assert.Contains("supplier", (await Assert.ThrowsAsync<BusinessRuleException>(() => service.ReceiveAsync(noSupplier, null))).Message);
        Assert.Contains("at least one", (await Assert.ThrowsAsync<BusinessRuleException>(() => service.ReceiveAsync(Receive(0), null))).Message);
        Assert.Contains("no longer exists", (await Assert.ThrowsAsync<BusinessRuleException>(() => service.ReceiveAsync(Receive(0, Line(999, 1, 10)), null))).Message);
    }

    [Fact]
    public async Task Adding_or_editing_a_product_never_sets_its_stock_only_stock_in_does()
    {
        using var t = new TestDb();
        var products = new ProductService(t.Db, null!);
        var dto = await products.CreateAsync(new ReactPosApi.Controllers.ProductFormModel { ProductName = "Charger", Quantity = 10, Price = 900 });
        Assert.Equal(0, dto.Quantity);
        Assert.Equal(0, dto.Price);      // no price either: it comes with the stock
        Assert.Empty(t.Db.Purchases);   // no "Opening Stock" purchase at the sale price

        await new AccessoryStockService(t.Db).ReceiveAsync(Receive(0, Line(int.Parse(dto.Id), 4, 600)), "tester");
        t.Fresh();
        var edited = await new ProductService(t.Db, null!).UpdateAsync(int.Parse(dto.Id), new ReactPosApi.Controllers.ProductFormModel { ProductName = "Charger", Quantity = 50, Price = 950 });
        Assert.Equal(4, edited!.Quantity);   // the typed quantity is ignored
        Assert.Equal(950, edited.Price);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(0)]
    [InlineData(-5)]
    public async Task Every_line_needs_a_sale_price(int? sale)
    {
        using var t = new TestDb();
        var charger = Product(t.Db, "Charger", price: 900);

        var ex = await Assert.ThrowsAsync<BusinessRuleException>(() => new AccessoryStockService(t.Db).ReceiveAsync(Receive(0, Line(charger, 2, 600, sale)), null));
        Assert.Contains("sale price", ex.Message);
        t.Fresh();
        Assert.Equal(0, t.Db.Products.Single().Quantity);
        Assert.Equal(900, t.Db.Products.Single().Price);
        Assert.Empty(t.Db.Purchases);
    }
}
