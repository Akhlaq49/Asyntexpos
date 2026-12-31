using Microsoft.EntityFrameworkCore;
using ReactPosApi.DTOs;
using ReactPosApi.Models;
using ReactPosApi.Services;
using Xunit;
using static ReactPosApi.UnitTests.ACCT.Seed;
using C = ReactPosApi.Services.LedgerChart;

namespace ReactPosApi.UnitTests.INVT;

/// <summary>Remove from stock (DeviceUnitService.RemoveFromStockAsync): the phone leaves stock, its cost is a loss</summary>
public class RemoveFromStockTests
{
    private static ReceiveMobileUnitDto Phone(string serial, string imei, decimal cost) => new()
    {
        SerialNumber = serial, Imei = imei, PurchasePrice = cost, SalePrice = 60000, Color = "Black",
        Specs = new MobileSpecsDto { Brand = "vivo", Model = "V2310", RamGb = 8, StorageGb = 256 },
    };

    private static async Task ReceiveAsync(TestDb t, params ReceiveMobileUnitDto[] phones) =>
        await new DeviceUnitService(t.Fresh()).ReceiveAsync(new ReceiveMobileStockDto { SupplierName = "Acme", Date = Day, Units = phones.ToList() }, "tester");

    [Fact]
    public async Task A_removed_phone_leaves_stock_and_its_cost_is_a_loss_in_the_ledger()
    {
        using var t = new TestDb();
        await ReceiveAsync(t, Phone("SN1", "356938035643809", 50000), Phone("SN2", "356938035643817", 52000));
        var unit = t.Fresh().DeviceUnits.Single(u => u.SerialNumber == "SN2");
        Assert.Equal(102000, Balance(t.Fresh(), C.Stock));

        var dto = await new DeviceUnitService(t.Fresh()).RemoveFromStockAsync(unit.Id, "  Screen broken, can't be sold  ", "admin");

        Assert.Equal(DeviceUnitStatus.Removed, dto.Status);
        Assert.Equal("Screen broken, can't be sold", dto.RemovedReason);
        Assert.Equal("admin", dto.RemovedBy);
        var db = t.Fresh();
        Assert.Equal(1, db.Products.Single().Quantity);
        Assert.Single(db.DeviceUnits, u => u.Status == DeviceUnitStatus.InStock);
        // the ledger: 52,000 out of Stock, into Stock written off (loss); the purchase and the supplier's bill are unchanged
        Assert.Equal(50000, Balance(db, C.Stock));
        Assert.Equal(52000, Balance(db, C.StockLoss));
        Assert.Equal(-102000, Balance(db, C.Payable));
        var e = Entry(db, VoucherType.StockRemoval, unit.Id);
        Assert.Equal(52000, e[C.StockLoss]);
        Assert.Equal(-52000, e[C.Stock]);
        AssertAllBalanced(db);
    }

    [Fact]
    public async Task A_reason_is_needed_and_only_a_phone_in_stock_can_be_removed()
    {
        using var t = new TestDb();
        await ReceiveAsync(t, Phone("SN1", "356938035643809", 50000));
        var id = t.Fresh().DeviceUnits.Single().Id;

        var e = await Assert.ThrowsAsync<BusinessRuleException>(() => new DeviceUnitService(t.Fresh()).RemoveFromStockAsync(id, " ", "admin"));
        Assert.Contains("Write why", e.Message);
        Assert.Equal(DeviceUnitStatus.InStock, t.Fresh().DeviceUnits.Single().Status);

        await new DeviceUnitService(t.Fresh()).RemoveFromStockAsync(id, "Lost", "admin");
        e = await Assert.ThrowsAsync<BusinessRuleException>(() => new DeviceUnitService(t.Fresh()).RemoveFromStockAsync(id, "Lost again", "admin"));
        Assert.Contains("already taken out", e.Message);
        Assert.Equal(50000, Balance(t.Fresh(), C.StockLoss));   // booked once
    }

    [Fact]
    public async Task A_removed_phone_can_be_received_again_later()
    {
        using var t = new TestDb();
        await ReceiveAsync(t, Phone("SN1", "356938035643809", 50000));
        var id = t.Fresh().DeviceUnits.Single().Id;
        await new DeviceUnitService(t.Fresh()).RemoveFromStockAsync(id, "Test entry", "admin");
        await ReceiveAsync(t, Phone("SN1", "356938035643809", 50000));
        Assert.Single(t.Fresh().DeviceUnits, u => u.Status == DeviceUnitStatus.InStock);
    }

    [Fact]
    public async Task The_rebuilt_ledger_books_the_same_loss()
    {
        using var t = new TestDb();
        await ReceiveAsync(t, Phone("SN1", "356938035643809", 50000), Phone("SN2", "356938035643817", 52000));
        var id = t.Fresh().DeviceUnits.Single(u => u.SerialNumber == "SN1").Id;
        await new DeviceUnitService(t.Fresh()).RemoveFromStockAsync(id, "Damaged", "admin");
        await new LedgerPoster(t.Fresh()).RebuildAsync(CancellationToken.None);
        var db = t.Fresh();
        Assert.Equal(50000, Balance(db, C.StockLoss));
        Assert.Equal(52000, Balance(db, C.Stock));
        AssertAllBalanced(db);
    }
}
