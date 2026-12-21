using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ReactPosApi.Controllers;
using ReactPosApi.DTOs;
using ReactPosApi.Models;
using ReactPosApi.Services;
using Xunit;
using static ReactPosApi.UnitTests.ACCT.Seed;
using C = ReactPosApi.Services.LedgerChart;

namespace ReactPosApi.UnitTests.PRCH;

/// <summary>Paying a supplier on account (Services/PRCH/SupplierAccountService.cs) and the purchase fixes around it</summary>
public class SupplierAccountTests
{
    private static PurchasesController Controller(ReactPosApi.Data.AppDbContext db) =>
        new(db) { ControllerContext = new ControllerContext { HttpContext = new Microsoft.AspNetCore.Http.DefaultHttpContext() } };

    private static SaveSupplierPaymentDto Pay(decimal amount, string supplier = "Acme", string method = "Cash", List<SupplierAllocationInputDto>? to = null) =>
        new() { SupplierName = supplier, Amount = amount, Method = method, Date = Day.AddDays(5), Allocations = to };

    [Fact]
    public async Task Payment_on_account_pays_the_oldest_bills_first_and_keeps_the_rest_as_an_advance()
    {
        using var t = new TestDb();
        var pid = Product(t.Db);
        var older = Purchase(t.Db, pid, 3, 100, Day);              // 300
        var newer = Purchase(t.Db, pid, 5, 100, Day.AddDays(1));   // 500
        Purchase(t.Db, pid, 1, 100, Day, supplier: "Other");       // another supplier's bill is left alone

        var account = await new SupplierAccountService(t.Db).PayAsync(Pay(1000), "tester");

        t.Fresh();
        Assert.Equal(300, t.Db.Purchases.Single(p => p.Id == older.Id).Paid);
        Assert.Equal("Paid", t.Db.Purchases.Single(p => p.Id == older.Id).PaymentStatus);
        Assert.Equal(500, t.Db.Purchases.Single(p => p.Id == newer.Id).Paid);
        Assert.Equal(200, account.Payments.Single().Unallocated);
        Assert.Equal(-200, account.Balance.Balance);       // the supplier holds Rs 200 of ours
        Assert.Empty(account.OpenBills);
        Assert.Equal("SP-0001", account.Payments.Single().Reference);
    }

    [Fact]
    public async Task The_money_is_posted_once_from_the_payment_not_from_its_shares()
    {
        using var t = new TestDb();
        var pid = Product(t.Db);
        Purchase(t.Db, pid, 3, 100, Day);
        Purchase(t.Db, pid, 5, 100, Day.AddDays(1));
        var account = await new SupplierAccountService(t.Db).PayAsync(Pay(1000, method: "Bank Transfer"), null);

        var e = Entry(t.Db, VoucherType.SupplierPayment, account.Payments.Single().Id);
        Assert.Equal(1000, e[C.Payable]);
        Assert.Equal(-1000, e[C.Bank]);
        Assert.Equal(0, t.Db.JournalEntries.Count(j => j.VoucherType == VoucherType.PurchasePayment));
        Assert.Equal(-1000, Balance(t.Db, C.Bank));
        Assert.Equal(1000 - 800, Balance(t.Db, C.Payable));   // bills 800 credited, paid 1000: 200 ahead
        AssertAllBalanced(t.Db);
    }

    [Fact]
    public async Task Chosen_bills_are_paid_as_chosen_and_checked()
    {
        using var t = new TestDb();
        var pid = Product(t.Db);
        var older = Purchase(t.Db, pid, 3, 100, Day);
        var newer = Purchase(t.Db, pid, 5, 100, Day.AddDays(1));
        var service = new SupplierAccountService(t.Db);

        await Assert.ThrowsAsync<PurchaseOrderException>(() => service.PayAsync(Pay(1000, to: new() { new() { PurchaseId = newer.Id, Amount = 600 } }), null));
        await Assert.ThrowsAsync<PurchaseOrderException>(() => service.PayAsync(Pay(100, to: new() { new() { PurchaseId = newer.Id, Amount = 200 } }), null));

        await service.PayAsync(Pay(200, to: new() { new() { PurchaseId = newer.Id, Amount = 200 } }), null);
        t.Fresh();
        Assert.Equal(0, t.Db.Purchases.Single(p => p.Id == older.Id).Paid);
        Assert.Equal(200, t.Db.Purchases.Single(p => p.Id == newer.Id).Paid);
        Assert.Equal("Partial", t.Db.Purchases.Single(p => p.Id == newer.Id).PaymentStatus);
    }

    [Fact]
    public async Task An_advance_is_used_on_later_bills()
    {
        using var t = new TestDb();
        var pid = Product(t.Db);
        await new SupplierAccountService(t.Db).PayAsync(Pay(400), null);   // nothing owed yet: all of it is an advance
        var bill = Purchase(t.Db, pid, 5, 100, Day.AddDays(6));

        var account = await new SupplierAccountService(t.Fresh()).ApplyAdvanceAsync("Acme", null);
        Assert.Equal(0, account.Payments.Single().Unallocated);
        Assert.Equal(100, account.Balance.Balance);
        t.Fresh();
        Assert.Equal(400, t.Db.Purchases.Single(p => p.Id == bill.Id).Paid);
        Assert.Equal(-400, Balance(t.Db, C.Cash));                        // the money left once, when it was paid
        await Assert.ThrowsAsync<PurchaseOrderException>(() => new SupplierAccountService(t.Db).ApplyAdvanceAsync("Acme", null));
    }

    [Fact]
    public async Task Voiding_a_payment_makes_its_bills_owed_again_and_removes_its_entry()
    {
        using var t = new TestDb();
        var bill = Purchase(t.Db, Product(t.Db), 3, 100, Day);
        var account = await new SupplierAccountService(t.Db).PayAsync(Pay(300), null);
        var id = account.Payments.Single().Id;

        await new SupplierAccountService(t.Fresh()).VoidAsync(id);
        t.Fresh();
        Assert.Equal(0, t.Db.Purchases.Single(p => p.Id == bill.Id).Paid);
        Assert.Equal("Unpaid", t.Db.Purchases.Single(p => p.Id == bill.Id).PaymentStatus);
        Assert.Empty(Entry(t.Db, VoucherType.SupplierPayment, id));
        Assert.Equal(0, Balance(t.Db, C.Cash));
    }

    [Fact]
    public async Task Only_received_bills_of_real_suppliers_count()
    {
        using var t = new TestDb();
        var pid = Product(t.Db);
        Purchase(t.Db, pid, 3, 100, Day, status: "Pending");
        Purchase(t.Db, pid, 3, 100, Day, status: "Cancelled");
        Purchase(t.Db, pid, 3, 100, Day, supplier: "Stock Entry");
        var received = Purchase(t.Db, pid, 2, 100, Day);

        var balance = (await new SupplierAccountService(t.Db).BalancesAsync()).Single(b => b.SupplierName == "Acme");
        Assert.Equal(200, balance.Due);
        Assert.Equal(1, balance.OpenBills);

        var report = await new ReportService(t.Db).GetSupplierDueReportAsync(null, null);
        Assert.Equal(received.Id, Assert.Single(report).Id);
    }

    [Fact]
    public async Task Deleting_a_direct_purchase_removes_its_payments_and_returns_shares_to_the_advance()
    {
        using var t = new TestDb();
        var pid = Product(t.Db);
        var bill = Purchase(t.Db, pid, 3, 100, Day);
        t.Db.PurchasePayments.Add(new PurchasePayment { PurchaseId = bill.Id, Amount = 100, Method = "Cash", Date = Day });
        t.Db.SaveChanges();
        var account = await new SupplierAccountService(t.Db).PayAsync(Pay(200), null);   // pays the remaining 200
        Assert.Equal(-300, Balance(t.Db, C.Cash));

        var result = await Controller(t.Fresh()).DeletePurchase(bill.Id);
        Assert.IsType<OkObjectResult>(result);

        t.Fresh();
        Assert.Empty(t.Db.PurchasePayments.Where(p => p.PurchaseId == bill.Id));
        Assert.Equal(-200, Balance(t.Db, C.Cash));            // the direct payment's entry is gone; the 200 on account still left
        var after = await new SupplierAccountService(t.Db).AccountAsync("Acme");
        Assert.Equal(200, after.Payments.Single().Unallocated);   // and is an advance again
        AssertAllBalanced(t.Db);
    }

    [Fact]
    public async Task Direct_purchase_totals_are_worked_out_on_the_server()
    {
        using var t = new TestDb();
        var pid = Product(t.Db);
        var dto = new CreatePurchaseDto
        {
            SupplierName = "Acme", Reference = "INV-1", Date = Day, Status = "Received", Shipping = 50, Discount = 10,
            Total = 1, Paid = 2000, PaymentMethod = "Bank Transfer",       // a wrong total from the browser is ignored
            Items = new() { new() { ProductId = pid, ProductName = "x", Quantity = 2, PurchasePrice = 100, TaxPercentage = 10, Discount = 5, TotalCost = 1 } },
        };
        var result = await Controller(t.Db).CreatePurchase(dto);
        var created = Assert.IsType<PurchaseDto>(Assert.IsType<CreatedAtActionResult>(result.Result).Value);
        Assert.Equal(105, created.Items!.Single().UnitCost);          // 100 + 10 tax - 5 discount
        Assert.Equal(250, created.Total);                             // 2 x 105 + 50 - 10
        Assert.Equal("Overpaid", created.PaymentStatus);
        Assert.Equal("Bank Transfer", t.Db.PurchasePayments.Single().Method);

        dto.Items[0].Quantity = -1;
        Assert.IsType<BadRequestObjectResult>((await Controller(t.Fresh()).CreatePurchase(dto)).Result);
    }
}
