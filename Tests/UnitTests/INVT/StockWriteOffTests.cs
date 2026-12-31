using ReactPosApi.DTOs;
using ReactPosApi.Models;
using ReactPosApi.Services;
using Xunit;
using static ReactPosApi.UnitTests.ACCT.Seed;
using C = ReactPosApi.Services.LedgerChart;

namespace ReactPosApi.UnitTests.INVT;

/// <summary>Remove from stock for accessories (AccessoryStockService.WriteOffAsync): the items leave stock at their average cost, a loss</summary>
public class StockWriteOffTests
{
    private static async Task<int> TwoPurchasesAsync(TestDb t)
    {
        var charger = Product(t.Fresh(), "Charger", price: 900);
        foreach (var cost in new[] { 100m, 200m })
            await new AccessoryStockService(t.Fresh()).ReceiveAsync(new ReceiveAccessoryStockDto
            {
                SupplierName = "Acme", Date = Day, Paid = 0,
                Lines = new() { new ReceiveAccessoryLineDto { ProductId = charger, Quantity = 10, UnitCost = cost, SalePrice = 300 } },
            }, "tester");
        return charger;
    }

    [Fact]
    public async Task Items_removed_leave_stock_at_their_average_cost_as_a_loss()
    {
        using var t = new TestDb();
        var charger = await TwoPurchasesAsync(t);
        Assert.Equal(3000, Balance(t.Fresh(), C.Stock));

        var dto = await new AccessoryStockService(t.Fresh()).WriteOffAsync(new WriteOffStockDto { ProductId = charger, Quantity = 4, Reason = " Water damaged " }, "admin");

        Assert.Equal(600, dto.Cost);          // 4 x the average 150
        Assert.Equal(16, dto.InStock);
        Assert.Equal("Water damaged", dto.Reason);
        var db = t.Fresh();
        Assert.Equal(16, db.Products.Single(p => p.Id == charger).Quantity);
        Assert.Equal(2400, Balance(db, C.Stock));
        Assert.Equal(600, Balance(db, C.StockLoss));
        var e = Entry(db, VoucherType.StockWriteOff, dto.Id);
        Assert.Equal(600, e[C.StockLoss]);
        Assert.Equal(-600, e[C.Stock]);
        AssertAllBalanced(db);

        // the rebuilt ledger books the same loss
        await new LedgerPoster(t.Fresh()).RebuildAsync(CancellationToken.None);
        db = t.Fresh();
        Assert.Equal(600, Balance(db, C.StockLoss));
        Assert.Equal(2400, Balance(db, C.Stock));
        AssertAllBalanced(db);
    }

    [Fact]
    public async Task A_reason_is_needed_no_more_than_in_stock_and_never_a_phone()
    {
        using var t = new TestDb();
        var charger = await TwoPurchasesAsync(t);
        var service = new AccessoryStockService(t.Fresh());

        Assert.Contains("Write why", (await Assert.ThrowsAsync<BusinessRuleException>(() => service.WriteOffAsync(new WriteOffStockDto { ProductId = charger, Quantity = 1, Reason = " " }, null))).Message);
        Assert.Contains("Only 20", (await Assert.ThrowsAsync<BusinessRuleException>(() => service.WriteOffAsync(new WriteOffStockDto { ProductId = charger, Quantity = 21, Reason = "Lost" }, null))).Message);
        Assert.Contains("at least 1", (await Assert.ThrowsAsync<BusinessRuleException>(() => service.WriteOffAsync(new WriteOffStockDto { ProductId = charger, Quantity = 0, Reason = "Lost" }, null))).Message);

        var db = t.Fresh();
        var phone = new Product { ProductName = "Vivo V2310", IsMobileDevice = true, ProductType = "single", Price = 1, Quantity = 1 };
        db.Products.Add(phone);
        await db.SaveChangesAsync();
        Assert.Contains("IMEI", (await Assert.ThrowsAsync<BusinessRuleException>(() => new AccessoryStockService(t.Fresh()).WriteOffAsync(new WriteOffStockDto { ProductId = phone.Id, Quantity = 1, Reason = "Lost" }, null))).Message);

        Assert.Empty(t.Fresh().StockWriteOffs);
        Assert.Equal(20, t.Fresh().Products.Single(p => p.Id == charger).Quantity);
    }
}
