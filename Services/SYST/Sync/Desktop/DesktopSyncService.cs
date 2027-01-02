using System.IdentityModel.Tokens.Jwt;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using ReactPosApi.Data;
using ReactPosApi.Models;

namespace ReactPosApi.Services.Sync.Desktop;

/// <summary>How a sync ended</summary>
public static class SyncOutcome
{
    /// <summary>Every change reached the server and the data here is the server's now</summary>
    public const string Done = "Done";
    /// <summary>The server can't be reached: nothing lost, the changes wait</summary>
    public const string Offline = "Offline";
    /// <summary>Sign in to the server (its password) first</summary>
    public const string SignIn = "SignIn";
    /// <summary>The server refused a change: it waits with its reason, the ones after it too</summary>
    public const string Refused = "Refused";
    /// <summary>A sync is running already</summary>
    public const string Busy = "Busy";
}

public sealed record SyncFailedOp(int Id, string Method, string Path, string? UserName, DateTime MadeAtUtc, string? Error);

public sealed record SyncRunResult(string Outcome, string Message, int Sent, int Waiting, SyncFailedOp? Failed, DateTime? LastSyncUtc);

/// <summary>
/// Desktop app: the sync. Changes made here go to the server first, oldest first, each one once; then the server's
/// data replaces the data here, so what the shop sees is what the server has, changes from the web POS included.
/// <list type="bullet">
/// <item>while it runs, no change is made here (<see cref="WriteGate"/>): nothing made during a sync is lost in the replace</item>
/// <item>a change the server refuses stops the sync there: the data here is not replaced while a change still waits</item>
/// <item>ids of rows added here are put right in the later changes that use them (<see cref="IdRewriter"/>)</item>
/// </list>
/// </summary>
public sealed class DesktopSyncService
{
    public const string KeyDevice = "device.id", KeyInitialized = "initialized", KeyTenant = "tenant.id",
        KeyLiveToken = "live.token", KeyLiveEmail = "live.email", KeyLiveUser = "live.user", KeyBands = "id.bands",
        KeyLastSync = "last.sync.utc";

    private readonly IServiceScopeFactory _scopes;
    private readonly LiveApiClient _live;
    private readonly ILogger<DesktopSyncService> _log;

    public DesktopSyncService(IServiceScopeFactory scopes, LiveApiClient live, ILogger<DesktopSyncService> log)
    {
        _scopes = scopes;
        _live = live;
        _log = log;
    }

    /// <summary>One change at a time here, and none while a sync runs</summary>
    public SemaphoreSlim WriteGate { get; } = new(1, 1);

    private int _running;
    public bool Running => Volatile.Read(ref _running) == 1;

    // ── settings ────────────────────────────────────────────────────────────────────────────────────────────

    public static async Task<string?> GetAsync(AppDbContext db, string name) =>
        (await db.SyncSettings.AsNoTracking().FirstOrDefaultAsync(s => s.Name == name))?.Value;

    public static async Task SetAsync(AppDbContext db, string name, string? value)
    {
        var row = await db.SyncSettings.FirstOrDefaultAsync(s => s.Name == name);
        if (row == null) db.SyncSettings.Add(new SyncSetting { Name = name, Value = value });
        else row.Value = value;
        await db.SaveChangesAsync();
    }

    public static async Task<string> DeviceIdAsync(AppDbContext db)
    {
        var id = await GetAsync(db, KeyDevice);
        if (id != null) return id;
        id = Guid.NewGuid().ToString();
        await SetAsync(db, KeyDevice, id);
        return id;
    }

    /// <summary>The server sign-in kept here, while it is good for at least another minute</summary>
    public async Task<string?> LiveTokenAsync()
    {
        using var scope = _scopes.CreateScope();
        var token = await GetAsync(scope.ServiceProvider.GetRequiredService<AppDbContext>(), KeyLiveToken);
        return Usable(token) ? token : null;
    }

    private static bool Usable(string? token)
    {
        if (string.IsNullOrEmpty(token)) return false;
        try { return new JwtSecurityTokenHandler().ReadJwtToken(token).ValidTo > DateTime.UtcNow.AddMinutes(1); }
        catch (ArgumentException) { return false; }
    }

    /// <summary>Signs in at the server and keeps the sign-in (not the password)</summary>
    public async Task<LiveSignIn> SignInLiveAsync(string email, string password, CancellationToken ct)
    {
        var signIn = await _live.SignInAsync(email, password, ct);
        using var scope = _scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await SetAsync(db, KeyLiveToken, signIn.Token);
        await SetAsync(db, KeyLiveEmail, signIn.Email);
        await SetAsync(db, KeyLiveUser, signIn.UserId.ToString());
        return signIn;
    }

    // ── first start ─────────────────────────────────────────────────────────────────────────────────────────

    public async Task<bool> InitializedAsync()
    {
        using var scope = _scopes.CreateScope();
        return await GetAsync(scope.ServiceProvider.GetRequiredService<AppDbContext>(), KeyInitialized) == "true";
    }

    /// <summary>First start: the shop's data from the server, with a server sign-in</summary>
    public async Task SetupAsync(string email, string password, CancellationToken ct)
    {
        await WriteGate.WaitAsync(ct);
        try
        {
            var signIn = await SignInLiveAsync(email, password, ct);
            await PullAsync(signIn.Token, ct);
            using var scope = _scopes.CreateScope();
            await SetAsync(scope.ServiceProvider.GetRequiredService<AppDbContext>(), KeyInitialized, "true");
        }
        finally
        {
            WriteGate.Release();
        }
    }

    // ── the sync ────────────────────────────────────────────────────────────────────────────────────────────

    public async Task<SyncRunResult> SyncAsync(string token, CancellationToken ct)
    {
        if (Interlocked.CompareExchange(ref _running, 1, 0) != 0)
            return await ResultAsync(SyncOutcome.Busy, "A sync is running already.", 0, null);
        try
        {
            // a change being saved finishes first; none starts until the sync is over
            if (!await WriteGate.WaitAsync(TimeSpan.FromSeconds(60), ct))
                return await ResultAsync(SyncOutcome.Busy, "A change is still being saved: try again.", 0, null);
            try
            {
                return await PushThenPullAsync(token, ct);
            }
            finally
            {
                WriteGate.Release();
            }
        }
        finally
        {
            Volatile.Write(ref _running, 0);
        }
    }

    private async Task<SyncRunResult> PushThenPullAsync(string token, CancellationToken ct)
    {
        var sent = 0;
        using (var scope = _scopes.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var device = await DeviceIdAsync(db);
            var map = await db.SyncIdMaps.AsNoTracking().ToDictionaryAsync(m => m.LocalId, m => m.ServerId, ct);
            var waiting = await db.SyncOutbox
                .Where(o => o.Status == SyncStatus.Pending || o.Status == SyncStatus.Failed)
                .OrderBy(o => o.Id).Select(o => o.Id).ToListAsync(ct);

            foreach (var id in waiting)
            {
                var op = await db.SyncOutbox.FirstAsync(o => o.Id == id, ct);
                op.TriedAtUtc = DateTime.UtcNow;

                var rewriter = new IdRewriter(map);
                var path = rewriter.Path(op.Path);
                var query = rewriter.Query(op.Query);
                var body = await rewriter.BodyAsync(op.Body, op.ContentType);
                if (rewriter.Missing.Count > 0)
                {
                    op.Status = SyncStatus.Failed;
                    op.Error = "This change uses a record made here that has not reached the server (a change before it was refused or skipped). Skip this change too, or the earlier one first.";
                    await db.SaveChangesAsync(ct);
                    return await ResultAsync(SyncOutcome.Refused, op.Error, sent, op);
                }

                SyncOpResult answer;
                try
                {
                    answer = await _live.ApplyAsync(token, new SyncOpEnvelope
                    {
                        OpId = op.OpId, DeviceId = device, Method = op.Method, Path = path, Query = query,
                        ContentType = op.ContentType, Body = body == null ? null : Convert.ToBase64String(body),
                        MadeAtUtc = DateTime.SpecifyKind(op.MadeAtUtc, DateTimeKind.Utc), UserId = op.UserId,
                    }, ct);
                }
                catch (LiveSignInNeededException e)
                {
                    await db.SaveChangesAsync(ct);
                    return await ResultAsync(SyncOutcome.SignIn, e.Message, sent, null);
                }
                catch (LiveRefusedException e)
                {
                    op.Status = SyncStatus.Failed;
                    op.Error = e.Message;
                    await db.SaveChangesAsync(ct);
                    return await ResultAsync(SyncOutcome.Refused, e.Message, sent, op);
                }
                catch (Exception e) when (e is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
                {
                    // the change may or may not have been applied: sent again, the server answers without applying it twice
                    await db.SaveChangesAsync(ct);
                    return await ResultAsync(SyncOutcome.Offline, "The server can't be reached. The changes are kept here and go at the next sync.", sent, null);
                }

                if (answer.Status is < 200 or >= 300)
                {
                    op.Status = SyncStatus.Failed;
                    op.Error = answer.Status == StatusCodes.Status404NotFound
                        ? "The record this change is for is not on the server any more: it was deleted (or changed) on the web POS. Skip this change."
                        : LiveApiClient.MessageOf(answer.Body, $"The server refused this change ({answer.Status}).");
                    await db.SaveChangesAsync(ct);
                    return await ResultAsync(SyncOutcome.Refused, op.Error, sent, op);
                }

                foreach (var pair in LocalIds.Pair(SyncSaveHook.Deserialize(op.Trace), answer.Trace))
                {
                    if (map.ContainsKey(pair.LocalId)) continue;
                    map[pair.LocalId] = pair.ServerId;
                    db.SyncIdMaps.Add(pair);
                }
                op.Status = SyncStatus.Applied;
                op.Error = null;
                await db.SaveChangesAsync(ct);
                sent++;
            }
        }

        try
        {
            await PullAsync(token, ct);
        }
        catch (LiveSignInNeededException e)
        {
            return await ResultAsync(SyncOutcome.SignIn, e.Message, sent, null);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            return await ResultAsync(SyncOutcome.Offline, "The changes reached the server, but its data did not come back: press Sync again.", sent, null);
        }
        return await ResultAsync(SyncOutcome.Done, sent == 0 ? "Up to date with the server." : $"{sent} change(s) sent to the server. Up to date.", sent, null);
    }

    /// <summary>The server's data in place of the data here (only when no change is waiting: checked again here)</summary>
    private async Task PullAsync(string token, CancellationToken ct)
    {
        using var snapshot = await _live.SnapshotAsync(token, ct);
        using var scope = _scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        if (await db.SyncOutbox.AnyAsync(o => o.Status == SyncStatus.Pending || o.Status == SyncStatus.Failed, ct))
            throw new InvalidOperationException("Changes are still waiting: the data here was not replaced.");

        var bandsJson = await GetAsync(db, KeyBands);
        var bands = string.IsNullOrEmpty(bandsJson)
            ? new Dictionary<string, int>(StringComparer.Ordinal)
            : new Dictionary<string, int>(JsonSerializer.Deserialize<Dictionary<string, int>>(bandsJson)!, StringComparer.Ordinal);
        var result = SyncSnapshot.Import(db, snapshot, bands);
        await SetAsync(db, KeyBands, JsonSerializer.Serialize(bands));
        await SetAsync(db, KeyTenant, result.Tenant.ToString());
        await SetAsync(db, KeyLastSync, DateTime.UtcNow.ToString("o"));
        _log.LogInformation("Sync: {Rows} rows in {Tables} tables from the server", result.Rows, result.Tables);
    }

    private async Task<SyncRunResult> ResultAsync(string outcome, string message, int sent, SyncOutboxOp? failed)
    {
        using var scope = _scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var waiting = await db.SyncOutbox.CountAsync(o => o.Status == SyncStatus.Pending || o.Status == SyncStatus.Failed);
        var last = await GetAsync(db, KeyLastSync);
        return new SyncRunResult(outcome, message, sent, waiting, failed == null ? null : FailedOf(failed),
            DateTime.TryParse(last, null, System.Globalization.DateTimeStyles.RoundtripKind, out var t) ? t : null);
    }

    public static SyncFailedOp FailedOf(SyncOutboxOp op) =>
        new(op.Id, op.Method, op.Path, op.UserName, DateTime.SpecifyKind(op.MadeAtUtc, DateTimeKind.Utc), op.Error);
}
