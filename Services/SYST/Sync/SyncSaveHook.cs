using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using ReactPosApi.Data;
using ReactPosApi.Models;

namespace ReactPosApi.Services.Sync;

/// <summary>A row a change added: its table and id</summary>
public sealed record TraceRow(string T, int Id);

/// <summary>
/// Called by AppDbContext around every save of a request that is being recorded (desktop app) or applied from a
/// desktop app (server). The first save adds the change's own record, so the record and the change are saved in
/// one transaction: both or neither.
/// </summary>
public interface ISyncSaveHook
{
    /// <summary>Before the save: add the change's record to <paramref name="db"/> if this is its first save</summary>
    void BeforeSave(AppDbContext db);

    /// <summary>After the save: the rows it added, with the ids they got</summary>
    void AfterSave(IReadOnlyList<EntityEntry> added);
}

public static class SyncSaveHook
{
    private const string ItemKey = "sync.save-hook";

    public static ISyncSaveHook? From(HttpContext? context) =>
        context != null && context.Items.TryGetValue(ItemKey, out var hook) ? hook as ISyncSaveHook : null;

    public static void Set(HttpContext context, ISyncSaveHook? hook)
    {
        if (hook == null) context.Items.Remove(ItemKey);
        else context.Items[ItemKey] = hook;
    }

    /// <summary>The bookkeeping tables are never part of a change</summary>
    public static bool IsSyncType(Type clr) =>
        clr == typeof(SyncOutboxOp) || clr == typeof(SyncIdMap) || clr == typeof(SyncSetting) || clr == typeof(SyncAppliedOp);

    /// <summary>The rows about to be added whose id the database makes (one int key), in the order EF saves them</summary>
    public static List<EntityEntry> Added(DbContext db) =>
        db.ChangeTracker.Entries()
            .Where(e => e.State == EntityState.Added && !IsSyncType(e.Metadata.ClrType) && GeneratedIntKey(e) != null)
            .ToList();

    /// <summary>The rows of <paramref name="added"/> with their new ids</summary>
    public static List<TraceRow> Rows(IReadOnlyList<EntityEntry> added)
    {
        var rows = new List<TraceRow>(added.Count);
        foreach (var e in added)
        {
            var key = GeneratedIntKey(e);
            if (key == null || e.State == EntityState.Detached) continue;
            if (e.Property(key.Name).CurrentValue is int id && id > 0)
                rows.Add(new TraceRow(e.Metadata.GetTableName() ?? e.Metadata.ClrType.Name, id));
        }
        return rows;
    }

    private static Microsoft.EntityFrameworkCore.Metadata.IProperty? GeneratedIntKey(EntityEntry e)
    {
        var key = e.Metadata.FindPrimaryKey();
        if (key == null || key.Properties.Count != 1) return null;
        var p = key.Properties[0];
        return p.ClrType == typeof(int) && p.ValueGenerated == Microsoft.EntityFrameworkCore.Metadata.ValueGenerated.OnAdd ? p : null;
    }

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    public static string Serialize(IEnumerable<TraceRow> rows) => JsonSerializer.Serialize(rows, Json);
    public static List<TraceRow> Deserialize(string? json) =>
        string.IsNullOrWhiteSpace(json) ? new() : JsonSerializer.Deserialize<List<TraceRow>>(json, Json) ?? new();
}
