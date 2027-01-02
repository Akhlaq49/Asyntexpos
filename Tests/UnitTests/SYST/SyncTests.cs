using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using ReactPosApi.Data;
using ReactPosApi.Models;
using ReactPosApi.Services;
using ReactPosApi.Services.Sync;
using Xunit;

namespace ReactPosApi.UnitTests.SYST;

/// <summary>The offline desktop app's sync (Services/SYST/Sync): ids made offline, the snapshot, the change records</summary>
public class SyncTests : IDisposable
{
    private readonly List<string> _files = new();

    private sealed class FixedTenant : ITenantProvider { public int TenantId { get; init; } }

    /// <summary>A database in a file (the import opens its own connection to it)</summary>
    private AppDbContext FileDb(int tenantId, IHttpContextAccessor? http = null, string? file = null)
    {
        if (file == null)
        {
            file = Path.Combine(Path.GetTempPath(), $"nova-sync-{Guid.NewGuid():N}.db");
            _files.Add(file);
        }
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlite($"Data Source={file}").Options,
            new FixedTenant { TenantId = tenantId }, http);
        db.Database.EnsureCreated();
        return db;
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        foreach (var f in _files)
            try { File.Delete(f); } catch (IOException) { }
    }

    // ── ids made offline ────────────────────────────────────────────────────────────────────────────────────

    private static readonly Dictionary<int, int> Map = new() { [1_000_000_001] = 41, [1_020_000_001] = 77 };

    [Fact]
    public void Path_and_query_ids_made_offline_become_the_servers()
    {
        var r = new IdRewriter(Map);
        Assert.Equal("/api/sales/41/payments", r.Path("/api/sales/1000000001/payments"));
        Assert.Equal("/api/sales/5", r.Path("/api/sales/5"));
        Assert.Equal("?customerId=77&page=1", r.Query("?customerId=1020000001&page=1"));
        Assert.Empty(r.Missing);
    }

    [Fact]
    public async Task Json_ids_are_rewritten_anywhere_and_amounts_are_left_alone()
    {
        var r = new IdRewriter(Map);
        var body = Encoding.UTF8.GetBytes("""{"customerId":1020000001,"items":[{"productId":1000000001,"quantity":2,"price":1500000000}],"note":"1000000001","ids":"1000000001,3"}""");
        var json = JsonDocument.Parse(await r.BodyAsync(body, "application/json; charset=utf-8")).RootElement;
        Assert.Equal(77, json.GetProperty("customerId").GetInt32());
        Assert.Equal(41, json.GetProperty("items")[0].GetProperty("productId").GetInt32());
        Assert.Equal(1500000000, json.GetProperty("items")[0].GetProperty("price").GetInt64());   // not an id, not mapped
        Assert.Equal("41,3", json.GetProperty("ids").GetString());
        Assert.Empty(r.Missing);
    }

    [Fact]
    public async Task An_id_made_offline_that_never_reached_the_server_is_reported()
    {
        var r = new IdRewriter(Map);
        await r.BodyAsync(Encoding.UTF8.GetBytes("""{"saleId":1040000009,"amount":1040000009}"""), "application/json");
        Assert.Equal(new[] { 1040000009 }, r.Missing);
        r.Path("/api/products/1000000099");
        Assert.Contains(1000000099, r.Missing);
    }

    [Fact]
    public async Task Multipart_fields_are_rewritten_and_files_copied_byte_for_byte()
    {
        var file = new byte[] { 0, 1, 2, 255, 13, 10, 45, 45, 7 };
        using var form = new MultipartFormDataContent("XyZb0undary");
        form.Add(new StringContent("1020000001"), "categoryId");
        form.Add(new StringContent("Charger"), "productName");
        form.Add(new ByteArrayContent(file), "images", "photo.jpg");
        var body = await form.ReadAsByteArrayAsync();

        var r = new IdRewriter(Map);
        var rewritten = await r.BodyAsync(body, form.Headers.ContentType!.ToString());
        var reader = new Microsoft.AspNetCore.WebUtilities.MultipartReader("XyZb0undary", new MemoryStream(rewritten!));
        var fields = new Dictionary<string, byte[]>();
        while (await reader.ReadNextSectionAsync() is { } section)
        {
            var name = Microsoft.Net.Http.Headers.ContentDispositionHeaderValue.Parse(section.ContentDisposition).Name.Value!.Trim('"');
            using var ms = new MemoryStream();
            await section.Body.CopyToAsync(ms);
            fields[name] = ms.ToArray();
        }
        Assert.Equal("77", Encoding.UTF8.GetString(fields["categoryId"]));
        Assert.Equal("Charger", Encoding.UTF8.GetString(fields["productName"]));
        Assert.Equal(file, fields["images"]);
    }

    [Fact]
    public void Added_rows_are_matched_table_by_table_in_order_and_a_count_that_differs_is_not_guessed()
    {
        var local = new List<TraceRow> { new("SALE_HEAD", 1_000_000_001), new("SALE_ITEM", 1_020_000_001), new("SALE_ITEM", 1_020_000_002), new("ACCT_JRNL", 1_040_000_001) };
        var server = new List<TraceRow> { new("SALE_HEAD", 18), new("SALE_ITEM", 30), new("SALE_ITEM", 31), new("ACCT_JRNL", 50), new("ACCT_JRNL", 51) };
        var pairs = LocalIds.Pair(local, server).ToDictionary(p => p.LocalId, p => p.ServerId);
        Assert.Equal(18, pairs[1_000_000_001]);
        Assert.Equal(30, pairs[1_020_000_001]);
        Assert.Equal(31, pairs[1_020_000_002]);
        Assert.False(pairs.ContainsKey(1_040_000_001));   // 1 here, 2 there: left unmatched
    }

    // ── the clock ───────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void While_a_change_is_applied_the_clock_reads_the_time_it_was_made()
    {
        var made = new DateTime(2026, 12, 30, 9, 15, 0, DateTimeKind.Utc);
        using (AppClock.At(made))
            Assert.Equal(made, AppClock.UtcNow);
        Assert.True((DateTime.UtcNow - AppClock.UtcNow).Duration() < TimeSpan.FromSeconds(5));
    }

    // ── the snapshot ────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task The_snapshot_carries_a_company_s_rows_only_and_the_import_starts_new_ids_in_the_offline_bands()
    {
        int mine;
        using (var setup = FileDb(0))
        {
            setup.Tenants.AddRange(new Tenant { Name = "Nova", Email = "nova@local" }, new Tenant { Name = "Other", Email = "other@local" });
            setup.SaveChanges();
            mine = setup.Tenants.Single(t => t.Name == "Nova").Id;
            var other = setup.Tenants.Single(t => t.Name == "Other").Id;
            setup.Products.AddRange(
                new Product { TenantId = mine, ProductName = "iPhone 15", Price = 199999.99m, Quantity = 2 },
                new Product { TenantId = mine, ProductName = "Old cover", Price = 500m },
                new Product { TenantId = other, ProductName = "Not ours", Price = 1m });
            setup.SaveChanges();
            // a deleted one travels too (it is marked, not gone)
            var cover = setup.Products.IgnoreQueryFilters().Single(p => p.ProductName == "Old cover");
            setup.Products.Remove(cover);
            setup.SaveChanges();
        }

        using var source = FileDb(mine, file: _files[0]);
        using var stream = new MemoryStream();
        await SyncSnapshot.ExportAsync(source, mine, stream);
        using var snapshot = JsonDocument.Parse(stream.ToArray());

        using var target = FileDb(mine);
        var bands = new Dictionary<string, int>();
        var result = SyncSnapshot.Import(target, snapshot, bands);
        Assert.Equal(mine, result.Tenant);

        using var check = FileDb(mine, file: _files[1]);
        var products = check.Products.IgnoreQueryFilters().OrderBy(p => p.Id).ToList();
        Assert.Equal(new[] { "iPhone 15", "Old cover" }, products.Select(p => p.ProductName));
        Assert.Equal(199999.99m, products[0].Price);
        Assert.Single(check.Products);   // the deleted one is still deleted
        Assert.Single(check.Tenants.IgnoreQueryFilters());

        // a product added here now gets an id of its band
        check.Products.Add(new Product { ProductName = "Made offline", Price = 10m });
        check.SaveChanges();
        var made = check.Products.Single(p => p.ProductName == "Made offline").Id;
        Assert.True(LocalIds.IsLocal(made));
        Assert.Equal(LocalIds.BandStart(bands[DbNames.InvtProd]) + 1, made);
    }

    // ── a new version of the desktop app ────────────────────────────────────────────────────────────────────

    [Fact]
    public void A_new_database_version_keeps_the_data_and_the_changes_waiting()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"nova-desk-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        var file = Path.Combine(dir, ReactPosApi.Services.Sync.Desktop.DesktopMode.DatabaseFile);
        _files.Add(file);
        using (var db = FileDb(1, file: file))
        {
            ReactPosApi.Services.Sync.Desktop.DesktopDatabase.Prepare(db, dir);
            db.Products.Add(new Product { ProductName = "Cable", Price = 300.5m });
            db.SyncOutbox.Add(new SyncOutboxOp { Method = "POST", Path = "/api/products", MadeAtUtc = DateTime.UtcNow });
            db.SaveChanges();
            // an older version made it: the old table had a column this one dropped
            db.Database.ExecuteSqlRaw("ALTER TABLE INVT_PROD ADD COLUMN OldColumn TEXT NULL;");
        }
        File.WriteAllText(Path.Combine(dir, "schema.hash"), "AN-OLDER-VERSION");
        SqliteConnection.ClearAllPools();

        using (var db = FileDb(1, file: file))
            ReactPosApi.Services.Sync.Desktop.DesktopDatabase.Prepare(db, dir);
        SqliteConnection.ClearAllPools();

        using var check = FileDb(1, file: file);
        Assert.Equal(300.5m, check.Products.Single().Price);
        Assert.Single(check.SyncOutbox);
        Assert.Single(Directory.GetFiles(dir, "nova-pos.before-*.db"));
    }

    // ── a change and its record ─────────────────────────────────────────────────────────────────────────────

    private sealed class Recorder : ISyncSaveHook
    {
        public readonly List<TraceRow> Trace = new();
        public bool Added;
        public void BeforeSave(AppDbContext db)
        {
            if (Added) return;
            db.SyncOutbox.Add(new SyncOutboxOp { Method = "POST", Path = "/api/products", MadeAtUtc = DateTime.UtcNow });
            Added = true;
        }
        public void AfterSave(IReadOnlyList<EntityEntry> added) => Trace.AddRange(SyncSaveHook.Rows(added));
    }

    [Fact]
    public void A_change_is_recorded_with_its_first_save_and_the_rows_it_adds_are_noted()
    {
        int tenant;
        using (var setup = FileDb(0))
        {
            setup.Tenants.Add(new Tenant { Name = "Nova", Email = "nova@local" });
            setup.SaveChanges();
            tenant = setup.Tenants.Single().Id;
        }
        var http = new HttpContextAccessor { HttpContext = new DefaultHttpContext() };
        var recorder = new Recorder();
        SyncSaveHook.Set(http.HttpContext!, recorder);

        using var db = FileDb(tenant, http, _files[0]);
        db.Products.Add(new Product { ProductName = "Cable", Price = 300m });
        db.SaveChanges();
        db.Products.Add(new Product { ProductName = "Charger", Price = 900m });
        db.SaveChanges();

        Assert.Single(db.SyncOutbox);   // one record for the whole change
        var ids = db.Products.OrderBy(p => p.Id).Select(p => p.Id).ToList();
        Assert.Equal(ids, recorder.Trace.Where(t => t.T == DbNames.InvtProd).Select(t => t.Id));
        Assert.DoesNotContain(recorder.Trace, t => t.T == DbNames.SystOutb);
    }

    [Fact]
    public void A_save_that_fails_leaves_no_record()
    {
        var http = new HttpContextAccessor { HttpContext = new DefaultHttpContext() };
        var recorder = new Recorder();
        SyncSaveHook.Set(http.HttpContext!, recorder);
        using var db = FileDb(1, http);
        db.Database.ExecuteSqlRaw("CREATE TRIGGER no_products BEFORE INSERT ON INVT_PROD BEGIN SELECT RAISE(ABORT, 'refused'); END;");
        db.Products.Add(new Product { ProductName = "Cable", Price = 300m });
        Assert.ThrowsAny<DbUpdateException>(() => db.SaveChanges());
        db.ChangeTracker.Clear();
        Assert.Empty(db.SyncOutbox);
    }
}
