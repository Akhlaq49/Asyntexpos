using System.Data.Common;
using System.Globalization;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using ReactPosApi.Data;

namespace ReactPosApi.Services.Sync;

/// <summary>
/// A company's whole data, table by table, as the server has it: the desktop app replaces its own with it after
/// every sync. Tables and columns come from the model, so a new table or column travels without changes here.
/// <code>{"tenantId":3,"madeAtUtc":"...","tables":[{"name":"INVT_PROD","columns":["Id",...],"rows":[[1,...],...]}]}</code>
/// </summary>
public static class SyncSnapshot
{
    /// <summary>Tables of the model that hold data, the sync's own bookkeeping left out</summary>
    public static IEnumerable<ITable> Tables(DbContext db) =>
        db.Model.GetRelationalModel().Tables
            .Where(t => t.Schema == null || t.Schema == "dbo")
            .Where(t => !t.EntityTypeMappings.Any(m => SyncSaveHook.IsSyncType(m.TypeBase.ClrType)))
            .OrderBy(t => t.Name, StringComparer.Ordinal);

    /// <summary>
    /// The company's rows: tables with a TenantId its own rows, the companies table its own row, and reference
    /// tables without a company (pictures of phone models) all of them
    /// </summary>
    private static (string Where, bool Filtered) Filter(ITable table)
    {
        if (table.Name == DbNames.SystTnnt) return ("[Id] = @tenant", true);
        if (table.Columns.Any(c => c.Name == "TenantId")) return ("[TenantId] = @tenant", true);
        return ("1 = 1", false);
    }

    public static async Task ExportAsync(AppDbContext db, int tenantId, Stream output, CancellationToken ct = default)
    {
        await using var json = new Utf8JsonWriter(output);
        json.WriteStartObject();
        json.WriteNumber("tenantId", tenantId);
        json.WriteString("madeAtUtc", DateTime.UtcNow);
        json.WriteStartArray("tables");

        var connection = db.Database.GetDbConnection();
        var opened = connection.State != System.Data.ConnectionState.Open;
        if (opened) await connection.OpenAsync(ct);
        try
        {
            // one consistent picture: a sale and its lines as of the same moment (the data is small: the locks
            // last a moment)
            await using var tx = await connection.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
            foreach (var table in Tables(db))
            {
                var columns = table.Columns.Select(c => c.Name).ToList();
                var (where, _) = Filter(table);
                await using var cmd = connection.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = $"SELECT {string.Join(", ", columns.Select(Quote))} FROM {Quote(table.Name)} WHERE {where}";
                var p = cmd.CreateParameter(); p.ParameterName = "@tenant"; p.Value = tenantId; cmd.Parameters.Add(p);

                json.WriteStartObject();
                json.WriteString("name", table.Name);
                json.WriteStartArray("columns");
                foreach (var c in columns) json.WriteStringValue(c);
                json.WriteEndArray();
                json.WriteStartArray("rows");
                await using (var reader = await cmd.ExecuteReaderAsync(ct))
                {
                    while (await reader.ReadAsync(ct))
                    {
                        json.WriteStartArray();
                        for (var i = 0; i < columns.Count; i++) WriteValue(json, reader.IsDBNull(i) ? null : reader.GetValue(i));
                        json.WriteEndArray();
                    }
                }
                json.WriteEndArray();
                json.WriteEndObject();
                await json.FlushAsync(ct);
            }
            await tx.CommitAsync(ct);
        }
        finally
        {
            if (opened) await connection.CloseAsync();
        }
        json.WriteEndArray();
        json.WriteEndObject();
    }

    private static string Quote(string name) => "[" + name.Replace("]", "]]") + "]";

    private static void WriteValue(Utf8JsonWriter json, object? value)
    {
        switch (value)
        {
            case null: json.WriteNullValue(); break;
            case bool b: json.WriteBooleanValue(b); break;
            case int i: json.WriteNumberValue(i); break;
            case long l: json.WriteNumberValue(l); break;
            case short s: json.WriteNumberValue(s); break;
            case byte by: json.WriteNumberValue(by); break;
            case decimal d: json.WriteNumberValue(d); break;
            case double db: json.WriteNumberValue(db); break;
            case float f: json.WriteNumberValue(f); break;
            case DateTime dt: json.WriteStringValue(dt.ToString("yyyy-MM-ddTHH:mm:ss.fffffff", CultureInfo.InvariantCulture)); break;
            case DateTimeOffset dto: json.WriteStringValue(dto.ToString("o", CultureInfo.InvariantCulture)); break;
            case Guid g: json.WriteStringValue(g.ToString()); break;
            case byte[] bytes: json.WriteBase64StringValue(bytes); break;
            case TimeSpan ts: json.WriteStringValue(ts.ToString("c", CultureInfo.InvariantCulture)); break;
            default: json.WriteStringValue(Convert.ToString(value, CultureInfo.InvariantCulture)); break;
        }
    }

    /// <summary>What an import did</summary>
    public sealed record ImportResult(int Tenant, int Tables, int Rows);

    /// <summary>
    /// Desktop app: replaces every company table with the snapshot in one transaction, drops the changes that were
    /// applied (or skipped) and their id matches, and starts each table's new ids at its offline band.
    /// Called only when no change is waiting: it would be lost.
    /// </summary>
    public static ImportResult Import(AppDbContext db, JsonDocument snapshot, IDictionary<string, int> bands)
    {
        var root = snapshot.RootElement;
        var tenant = root.GetProperty("tenantId").GetInt32();
        var incoming = root.GetProperty("tables").EnumerateArray().ToDictionary(t => t.GetProperty("name").GetString()!, t => t, StringComparer.Ordinal);

        using var connection = new SqliteConnection(db.Database.GetConnectionString());
        connection.Open();
        Exec(connection, null, "PRAGMA foreign_keys = OFF;");
        var rows = 0;
        var tables = 0;
        try
        {
            using var tx = connection.BeginTransaction();
            var autoIncrement = new HashSet<string>(StringComparer.Ordinal);
            using (var cmd = connection.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.CommandText = "SELECT name FROM sqlite_master WHERE type = 'table' AND sql LIKE '%AUTOINCREMENT%'";
                using var r = cmd.ExecuteReader();
                while (r.Read()) autoIncrement.Add(r.GetString(0));
            }

            foreach (var table in Tables(db))
            {
                Exec(connection, tx, $"DELETE FROM \"{table.Name}\";");
                tables++;
                if (!incoming.TryGetValue(table.Name, out var data)) continue;

                var theirs = data.GetProperty("columns").EnumerateArray().Select(c => c.GetString()!).ToList();
                var mine = table.Columns.ToDictionary(c => c.Name, StringComparer.Ordinal);
                var use = theirs.Select((name, index) => (name, index)).Where(c => mine.ContainsKey(c.name)).ToList();
                // a column this app has and the server not (yet): its default, so NOT NULL columns still fill
                var missing = mine.Values.Where(c => !theirs.Contains(c.Name) && !c.IsNullable).ToList();

                using var insert = connection.CreateCommand();
                insert.Transaction = tx;
                var names = use.Select(c => c.name).Concat(missing.Select(c => c.Name)).ToList();
                insert.CommandText = $"INSERT INTO \"{table.Name}\" ({string.Join(", ", names.Select(n => $"\"{n}\""))}) " +
                                     $"VALUES ({string.Join(", ", names.Select((_, i) => "$p" + i))})";
                var parameters = names.Select((_, i) => insert.Parameters.Add(new SqliteParameter("$p" + i, null))).ToList();
                foreach (var row in data.GetProperty("rows").EnumerateArray())
                {
                    var values = row.EnumerateArray().ToList();
                    for (var i = 0; i < use.Count; i++)
                        parameters[i].Value = Read(values[use[i].index], mine[use[i].name].ProviderClrType) ?? DBNull.Value;
                    for (var i = 0; i < missing.Count; i++)
                        parameters[use.Count + i].Value = DefaultOf(missing[i].ProviderClrType);
                    insert.ExecuteNonQuery();
                    rows++;
                }
            }

            // new rows here get ids of their table's band: they can't be taken for the server's
            var own = Tables(db).Select(t => t.Name).ToHashSet(StringComparer.Ordinal);
            foreach (var name in autoIncrement.Where(own.Contains).OrderBy(n => n, StringComparer.Ordinal))
            {
                if (!bands.TryGetValue(name, out var band))
                {
                    band = bands.Count == 0 ? 0 : bands.Values.Max() + 1;
                    if (band >= LocalIds.MaxBands) throw new InvalidOperationException("Too many tables for the offline id bands.");
                    bands[name] = band;
                }
                Exec(connection, tx, $"DELETE FROM sqlite_sequence WHERE name = '{name}';");
                Exec(connection, tx, $"INSERT INTO sqlite_sequence (name, seq) VALUES ('{name}', {LocalIds.BandStart(band)});");
            }

            Exec(connection, tx, $"DELETE FROM \"{DbNames.SystOutb}\" WHERE \"Status\" IN ('Applied', 'Skipped');");
            Exec(connection, tx, $"DELETE FROM \"{DbNames.SystIdmp}\";");
            tx.Commit();
        }
        finally
        {
            Exec(connection, null, "PRAGMA foreign_keys = ON;");
        }
        return new ImportResult(tenant, tables, rows);
    }

    private static void Exec(SqliteConnection connection, SqliteTransaction? tx, string sql)
    {
        using var cmd = connection.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    private static object? Read(JsonElement v, Type type)
    {
        if (v.ValueKind == JsonValueKind.Null) return null;
        type = Nullable.GetUnderlyingType(type) ?? type;
        if (type == typeof(bool)) return v.ValueKind == JsonValueKind.Number ? v.GetInt32() != 0 : v.GetBoolean();
        if (type == typeof(int)) return v.GetInt32();
        if (type == typeof(long)) return v.GetInt64();
        if (type == typeof(short)) return v.GetInt16();
        if (type == typeof(byte)) return v.GetByte();
        if (type == typeof(decimal)) return v.GetDecimal();
        if (type == typeof(double)) return v.GetDouble();
        if (type == typeof(float)) return v.GetSingle();
        if (type == typeof(DateTime)) return DateTime.Parse(v.GetString()!, CultureInfo.InvariantCulture, DateTimeStyles.None);
        if (type == typeof(DateTimeOffset)) return DateTimeOffset.Parse(v.GetString()!, CultureInfo.InvariantCulture);
        if (type == typeof(Guid)) return Guid.Parse(v.GetString()!).ToString().ToUpperInvariant();
        if (type == typeof(byte[])) return v.GetBytesFromBase64();
        if (type == typeof(TimeSpan)) return TimeSpan.Parse(v.GetString()!, CultureInfo.InvariantCulture);
        return v.ValueKind == JsonValueKind.String ? v.GetString() : v.GetRawText();
    }

    private static object DefaultOf(Type type)
    {
        type = Nullable.GetUnderlyingType(type) ?? type;
        if (type == typeof(string)) return "";
        if (type == typeof(DateTime)) return new DateTime(2000, 1, 1);
        if (type == typeof(byte[])) return Array.Empty<byte>();
        return type.IsValueType ? Activator.CreateInstance(type)! : "";
    }
}
