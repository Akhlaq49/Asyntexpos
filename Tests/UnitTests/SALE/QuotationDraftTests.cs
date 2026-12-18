using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ReactPosApi.Controllers;
using ReactPosApi.DTOs;
using ReactPosApi.Models;
using ReactPosApi.Services;
using Xunit;

namespace ReactPosApi.UnitTests.SALE;

/// <summary>Draft quotations (Controllers/SALE/QuotationDraftsController.cs): saved with a name and no number,
/// merged into one final quotation that gets the next number</summary>
public class QuotationDraftTests
{
    private static QuotationDraftsController Controller(TestDb t, string role = RoleCatalog.Admin, int userId = 1)
    {
        var user = new ClaimsPrincipal(new ClaimsIdentity(new[]
        {
            new Claim(ClaimTypes.NameIdentifier, userId.ToString()), new Claim(ClaimTypes.Name, $"User {userId}"), new Claim(ClaimTypes.Role, role),
        }, "test"));
        return new QuotationDraftsController(t.Db) { ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = user } } };
    }

    private static JsonElement Form(string customer, decimal total, params (int ProductId, string Name, int Qty)[] lines) =>
        JsonSerializer.SerializeToElement(new
        {
            customerName = customer, grandTotal = total,
            items = lines.Select(l => new { productId = l.ProductId, productName = l.Name, quantity = l.Qty }).ToArray(),
        });

    private static CreateQuotationDto Final(string customer, params (string Name, int Qty, decimal Price)[] lines) => new()
    {
        CustomerName = customer, ProductName = lines[0].Name, Status = "Pending",
        Items = lines.Select(l => new CreateQuotationItemDto { ProductId = 0, ProductName = l.Name, Quantity = l.Qty, PurchasePrice = l.Price, UnitCost = l.Price, TotalCost = l.Price * l.Qty }).ToList(),
    };

    private static int IdOf(IActionResult r) => (int)((OkObjectResult)r).Value!.GetType().GetProperty("Id")!.GetValue(((OkObjectResult)r).Value)!;

    [Fact]
    public async Task A_draft_is_saved_with_its_name_and_no_quotation_is_made()
    {
        using var t = new TestDb();
        var r = await Controller(t).Create(new("Ahmad house ground floor quotation", Form("Ahmad", 1500, (0, "Switch", 3)), null));
        Assert.IsType<OkObjectResult>(r);
        var d = await t.Fresh().QuotationDrafts.SingleAsync();
        Assert.Equal("Ahmad house ground floor quotation", d.Name);
        Assert.Equal("Ahmad", d.CustomerName);
        Assert.Equal(1500, d.GrandTotal);
        Assert.Equal(1, d.ItemCount);
        Assert.Equal(QuotationDraftStatus.Open, d.Status);
        Assert.Empty(await t.Db.Quotations.ToListAsync());
    }

    [Fact]
    public async Task A_draft_needs_a_name()
    {
        using var t = new TestDb();
        var r = await Controller(t).Create(new("  ", Form("Ahmad", 0, (0, "Switch", 1)), null));
        Assert.IsType<BadRequestObjectResult>(r);
    }

    [Fact]
    public async Task Merged_drafts_become_one_final_quotation_with_the_next_number_and_are_kept_as_history()
    {
        using var t = new TestDb();
        var c = Controller(t);
        var g = IdOf(await c.Create(new("Ahmad ground floor", Form("Ahmad", 100, (0, "Switch", 1)), null)));
        var f = IdOf(await c.Create(new("Ahmad first floor", Form("Ahmad", 200, (0, "Switch", 2)), null)));
        var service = new QuotationService(t.Db);
        await service.CreateAsync(Final("Someone", ("Lamp", 1, 10)));   // QT-0001 already used

        var r = await Controller(t).Finalize(new(new() { g, f }, Final("Ahmad", ("Switch", 3, 100))), service);

        var ok = Assert.IsType<OkObjectResult>(r);
        var reference = (string)ok.Value!.GetType().GetProperty("Reference")!.GetValue(ok.Value)!;
        Assert.Equal("QT-0002", reference);
        var db = t.Fresh();
        var q = await db.Quotations.Include(x => x.Items).SingleAsync(x => x.Reference == "QT-0002");
        Assert.Equal(3, q.Items.Single().Quantity);
        var drafts = await db.QuotationDrafts.ToListAsync();
        Assert.All(drafts, d => { Assert.Equal(QuotationDraftStatus.Merged, d.Status); Assert.Equal("QT-0002", d.MergedInto); Assert.Equal(q.Id, d.MergedIntoQuotationId); });
        // merged drafts are history: not listed as open, can't be merged again
        var open = (IEnumerable<object>)((OkObjectResult)await Controller(t).GetAll()).Value!;
        Assert.Empty(open);
        Assert.IsType<BadRequestObjectResult>(await Controller(t).Finalize(new(new() { g }, Final("Ahmad", ("Switch", 1, 100))), new QuotationService(t.Db)));
    }

    [Fact]
    public async Task A_failed_final_quotation_leaves_the_drafts_open()
    {
        using var t = new TestDb();
        var g = IdOf(await Controller(t).Create(new("Ground", Form("Ahmad", 100, (0, "Switch", 1)), null)));
        var service = new QuotationService(t.Db);
        await service.CreateAsync(new CreateQuotationDto { Reference = "TAKEN", CustomerName = "x", ProductName = "x", Items = Final("x", ("x", 1, 1)).Items });
        var dto = Final("Ahmad", ("Switch", 1, 100)); dto.Reference = "TAKEN";   // reference already used: refused

        Assert.IsType<BadRequestObjectResult>(await Controller(t).Finalize(new(new() { g }, dto), service));
        Assert.Equal(QuotationDraftStatus.Open, (await t.Fresh().QuotationDrafts.SingleAsync()).Status);
    }

    [Fact]
    public async Task Drafts_saved_as_one_combined_draft_are_marked_merged_into_it()
    {
        using var t = new TestDb();
        var c = Controller(t);
        var g = IdOf(await c.Create(new("Ground", Form("Ahmad", 100, (0, "Switch", 1)), null)));
        var f = IdOf(await c.Create(new("First", Form("Ahmad", 100, (0, "Switch", 1)), null)));
        await Controller(t).Create(new("Ground + first", Form("Ahmad", 200, (0, "Switch", 2)), new() { g, f }));

        var drafts = await t.Fresh().QuotationDrafts.ToListAsync();
        Assert.Equal("Ground + first", drafts.Single(d => d.Status == QuotationDraftStatus.Open).Name);
        Assert.All(drafts.Where(d => d.Id == g || d.Id == f), d => Assert.Equal("Ground + first", d.MergedInto));
    }

    [Fact]
    public async Task Staff_only_see_their_own_drafts()
    {
        using var t = new TestDb();
        await Controller(t, "Manager", userId: 5).Create(new("Mine", Form("A", 1, (0, "x", 1)), null));
        await Controller(t, "Manager", userId: 6).Create(new("Theirs", Form("B", 1, (0, "x", 1)), null));

        var mine = (IEnumerable<object>)((OkObjectResult)await Controller(t, "Manager", userId: 5).GetAll()).Value!;
        Assert.Single(mine);
        var all = (IEnumerable<object>)((OkObjectResult)await Controller(t, RoleCatalog.Admin, userId: 1).GetAll()).Value!;
        Assert.Equal(2, all.Count());
        var theirs = (await t.Fresh().QuotationDrafts.SingleAsync(d => d.Name == "Theirs")).Id;
        Assert.IsType<NotFoundResult>(await Controller(t, "Manager", userId: 5).Get(theirs));
    }
}
