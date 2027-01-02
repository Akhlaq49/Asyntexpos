using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using ReactPosApi.Data;

namespace ReactPosApi.Services.Sync.Desktop;

/// <summary>
/// Desktop app: the SQLite database, made from the model. A new version of the app with other tables or columns
/// gets a new database, and everything in the old one - the shop's data and the changes waiting for the sync - is
/// copied into it, column by column where the names match. The old file is kept beside it.
/// </summary>
public static class DesktopDatabase
{
    private const string HashFile = "schema.hash";

    public static void Prepare(AppDbContext db, string dataDir)
    {
        var script = db.Database.GenerateCreateScript();
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(script)));
        var hashPath = Path.Combine(dataDir, HashFile);
        var dbPath = Path.Combine(dataDir, DesktopMode.DatabaseFile);
        var known = File.Exists(hashPath) ? File.ReadAllText(hashPath).Trim() : null;

        if (File.Exists(dbPath) && known != null && known != hash)
        {
            SqliteConnection.ClearAllPools();
            var old = Path.Combine(dataDir, $"nova-pos.before-{DateTime.Now:yyyyMMdd-HHmmss}.db");
            File.Move(dbPath, old);
            foreach (var side in new[] { "-wal", "-shm" })
                if (File.Exists(dbPath + side)) File.Move(dbPath + side, old + side);
            db.Database.EnsureCreated();
            CopyFrom(db, old);
        }
        else
        {
            db.Database.EnsureCreated();
        }
        db.Database.ExecuteSqlRaw("PRAGMA journal_mode = WAL;");
        File.WriteAllText(hashPath, hash);
    }

    private static void CopyFrom(AppDbContext db, string oldFile)
    {
        using var connection = new SqliteConnection(db.Database.GetConnectionString());
        connection.Open();
        Exec(connection, "PRAGMA foreign_keys = OFF;");
        Exec(connection, $"ATTACH DATABASE '{oldFile.Replace("'", "''")}' AS old;");
        using (var tx = connection.BeginTransaction())
        {
            foreach (var table in Names(connection, "main", "SELECT name FROM main.sqlite_master WHERE type = 'table' AND name NOT LIKE 'sqlite_%'"))
            {
                var mine = Names(connection, "main", $"SELECT name FROM pragma_table_info('{table}', 'main')");
                var theirs = Names(connection, "old", $"SELECT name FROM pragma_table_info('{table}', 'old')").ToHashSet(StringComparer.Ordinal);
                var common = mine.Where(theirs.Contains).Select(c => $"\"{c}\"").ToList();
                if (common.Count == 0) continue;
                var cols = string.Join(", ", common);
                Exec(connection, $"INSERT INTO main.\"{table}\" ({cols}) SELECT {cols} FROM old.\"{table}\";", tx);
            }
            if (Names(connection, "old", "SELECT name FROM old.sqlite_master WHERE name = 'sqlite_sequence'").Count > 0)
            {
                Exec(connection, "DELETE FROM main.sqlite_sequence;", tx);
                Exec(connection, "INSERT INTO main.sqlite_sequence (name, seq) SELECT name, seq FROM old.sqlite_sequence;", tx);
            }
            tx.Commit();
        }
        Exec(connection, "DETACH DATABASE old;");
        Exec(connection, "PRAGMA foreign_keys = ON;");
    }

    private static List<string> Names(SqliteConnection connection, string _, string sql)
    {
        using var cmd = connection.CreateCommand();
        cmd.CommandText = sql;
        using var reader = cmd.ExecuteReader();
        var names = new List<string>();
        while (reader.Read()) names.Add(reader.GetString(0));
        return names;
    }

    private static void Exec(SqliteConnection connection, string sql, SqliteTransaction? tx = null)
    {
        using var cmd = connection.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }
}
