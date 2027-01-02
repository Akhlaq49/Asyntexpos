using System.Collections.Concurrent;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using ReactPosApi.Data;
using ReactPosApi.Models;

namespace ReactPosApi.Services.Sync;

/// <summary>A change made offline in the desktop app, as it sends it</summary>
public sealed class SyncOpEnvelope
{
    public string OpId { get; set; } = "";
    public string? DeviceId { get; set; }
    public string Method { get; set; } = "";
    public string Path { get; set; } = "";
    public string? Query { get; set; }
    public string? ContentType { get; set; }
    /// <summary>The request body, base64</summary>
    public string? Body { get; set; }
    public DateTime MadeAtUtc { get; set; }
    public int UserId { get; set; }
}

/// <summary>What the server answered a change</summary>
public sealed class SyncOpResult
{
    public string OpId { get; set; } = "";
    public int Status { get; set; }
    public string? Body { get; set; }
    public List<TraceRow> Trace { get; set; } = new();
    /// <summary>Applied before: this is the answer it got then</summary>
    public bool Replayed { get; set; }
}

/// <summary>One company's changes are applied one at a time, and the snapshot is not taken in the middle of one</summary>
public static class SyncLocks
{
    private static readonly ConcurrentDictionary<int, SemaphoreSlim> Locks = new();
    public static SemaphoreSlim Of(int tenantId) => Locks.GetOrAdd(tenantId, _ => new SemaphoreSlim(1, 1));
}

/// <summary>
/// Server: POST /api/sync/apply. Applies one change made offline in the desktop app by running the request it
/// recorded through this app's own pipeline - the same controllers, rules and ledger as a change made online - as
/// the user who made it and at the time it was made. So stock, IMEIs and balances are checked against what the
/// server has now: a phone sold online meanwhile is refused here, not sold twice.
/// <list type="bullet">
/// <item>once only: the change's record (SYST_SYNC) is saved in the same transaction as the change; sent again, the
/// stored answer is returned and nothing runs</item>
/// <item>one at a time per company (<see cref="SyncLocks"/>)</item>
/// <item>the answer lists the rows the change added, so the desktop app can match its ids to the server's</item>
/// </list>
/// Must come before the second UseRouting (Program.cs): the rewritten request is routed again.
/// </summary>
public sealed class SyncApplyMiddleware
{
    public const string Route = "/api/sync/apply";
    private static readonly string[] Methods = { "POST", "PUT", "PATCH", "DELETE" };
    /// <summary>Never applied from a desktop app</summary>
    private static readonly string[] Refused = { "/api/sync", "/api/desktop", "/api/auth/login", "/api/auth/register", "/api/agent", "/api/whatsapp" };
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly RequestDelegate _next;
    private readonly IServiceScopeFactory _scopes;
    private readonly IOptionsMonitor<JwtBearerOptions> _jwt;
    private readonly ILogger<SyncApplyMiddleware> _log;

    public SyncApplyMiddleware(RequestDelegate next, IServiceScopeFactory scopes, IOptionsMonitor<JwtBearerOptions> jwt, ILogger<SyncApplyMiddleware> log)
    {
        _next = next;
        _scopes = scopes;
        _jwt = jwt;
        _log = log;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        if (!HttpMethods.IsPost(context.Request.Method) || !context.Request.Path.Equals(Route, StringComparison.OrdinalIgnoreCase))
        {
            await _next(context);
            return;
        }

        // the caller: checked here, not by the authentication middleware - it would remember this caller for the
        // rewritten request too
        var caller = Caller(context);
        if (caller == null || !int.TryParse(caller.FindFirstValue("TenantId"), out var tenantId) || tenantId <= 0)
        {
            await Problem(context, StatusCodes.Status401Unauthorized, "Sign in to the server first.");
            return;
        }

        SyncOpEnvelope? op;
        try { op = await JsonSerializer.DeserializeAsync<SyncOpEnvelope>(context.Request.Body, Json); }
        catch (JsonException) { op = null; }
        var refusal = Check(op);
        if (refusal != null)
        {
            await Problem(context, StatusCodes.Status400BadRequest, refusal);
            return;
        }

        var gate = SyncLocks.Of(tenantId);
        await gate.WaitAsync();
        try
        {
            var result = await ApplyAsync(context, op!, tenantId, caller);
            if (result == null) return;   // answered already (the user may not make changes)
            context.Response.StatusCode = StatusCodes.Status200OK;
            context.Response.ContentType = "application/json";
            await JsonSerializer.SerializeAsync(context.Response.Body, result, Json);
        }
        finally
        {
            gate.Release();
        }
    }

    private static string? Check(SyncOpEnvelope? op)
    {
        if (op == null) return "No change was sent.";
        if (!Guid.TryParse(op.OpId, out _)) return "The change has no valid id.";
        if (!Methods.Contains(op.Method.ToUpperInvariant())) return "Only changes (POST, PUT, PATCH, DELETE) are applied.";
        if (!op.Path.StartsWith("/api/", StringComparison.OrdinalIgnoreCase) || op.Path.Contains("..", StringComparison.Ordinal))
            return "The change is not for this server.";
        if (Refused.Any(r => op.Path.StartsWith(r, StringComparison.OrdinalIgnoreCase))) return "This kind of change is not applied from the desktop app.";
        if (op.Query != null && !op.Query.StartsWith('?') && op.Query.Length > 0) return "The change's query is not valid.";
        return null;
    }

    private ClaimsPrincipal? Caller(HttpContext context)
    {
        var header = context.Request.Headers.Authorization.ToString();
        if (!header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)) return null;
        var parameters = _jwt.Get(JwtBearerDefaults.AuthenticationScheme).TokenValidationParameters;
        try { return new JwtSecurityTokenHandler().ValidateToken(header["Bearer ".Length..].Trim(), parameters, out _); }
        catch (Exception) { return null; }
    }

    private async Task<SyncOpResult?> ApplyAsync(HttpContext context, SyncOpEnvelope op, int tenantId, ClaimsPrincipal caller)
    {
        ClaimsPrincipal runAs;
        using (var scope = _scopes.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var done = await db.SyncAppliedOps.AsNoTracking().FirstOrDefaultAsync(x => x.OpId == op.OpId);
            if (done != null)
            {
                if (done.TenantId != tenantId)
                {
                    await Problem(context, StatusCodes.Status409Conflict, "This change belongs to another company.");
                    return null;
                }
                return new SyncOpResult
                {
                    OpId = op.OpId, Status = done.ResponseStatus ?? StatusCodes.Status200OK, Body = done.ResponseBody,
                    Trace = SyncSaveHook.Deserialize(done.Trace), Replayed = true,
                };
            }

            // as the user who made it offline; users come from the server, so the id is the same here
            var user = await db.Parties.IgnoreQueryFilters().NotDeleted().AsNoTracking()
                .FirstOrDefaultAsync(p => p.Id == op.UserId && p.TenantId == tenantId && p.PasswordHash != null);
            if (user is { IsFrozen: true } || user is { IsActive: false })
            {
                await Problem(context, StatusCodes.Status403Forbidden, $"{user.FullName}'s account is frozen or inactive on the server: their change was not applied.");
                return null;
            }
            runAs = user != null ? new ClaimsPrincipal(new ClaimsIdentity(AuthService.ClaimsOf(user), "DesktopSync")) : caller;
        }

        var hook = new AppliedHook(op.OpId, tenantId, op.DeviceId);
        var (status, body) = await RunAsync(context, op, runAs, hook);

        // the answer, kept with the change's record (saved with the change itself, or now if nothing was saved)
        if (hook.Added || status is >= 200 and < 300)
        {
            using var scope = _scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var row = await db.SyncAppliedOps.FirstOrDefaultAsync(x => x.OpId == op.OpId);
            if (row == null && status is >= 200 and < 300)
                db.SyncAppliedOps.Add(row = new SyncAppliedOp { OpId = op.OpId, TenantId = tenantId, DeviceId = op.DeviceId, AppliedAtUtc = DateTime.UtcNow });
            if (row != null)
            {
                row.ResponseStatus = status;
                row.ResponseBody = body;
                row.Trace = SyncSaveHook.Serialize(hook.Trace);
                await db.SaveChangesAsync();
            }
        }
        return new SyncOpResult { OpId = op.OpId, Status = status, Body = body, Trace = hook.Trace };
    }

    /// <summary>The recorded request, run through the rest of the pipeline in place of this one; its answer is captured</summary>
    private async Task<(int Status, string? Body)> RunAsync(HttpContext context, SyncOpEnvelope op, ClaimsPrincipal user, AppliedHook hook)
    {
        var request = context.Request;
        var response = context.Response;
        var saved = (request.Method, request.Path, request.QueryString, request.Body, request.ContentType, request.ContentLength, response.Body, context.User);
        var bodyBytes = string.IsNullOrEmpty(op.Body) ? Array.Empty<byte>() : Convert.FromBase64String(op.Body);
        var captured = new MemoryStream();

        request.Method = op.Method.ToUpperInvariant();
        request.Path = op.Path;
        request.QueryString = string.IsNullOrEmpty(op.Query) ? QueryString.Empty : new QueryString(op.Query);
        request.Body = new MemoryStream(bodyBytes);
        request.ContentLength = bodyBytes.Length;
        request.ContentType = op.ContentType;
        request.Headers.Remove("Authorization");
        request.Headers.Remove("X-Tenant-Id");
        context.Features.Set<IFormFeature>(null);
        context.User = user;
        context.SetEndpoint(null);
        request.RouteValues.Clear();
        response.Body = captured;
        SyncSaveHook.Set(context, hook);

        int status;
        try
        {
            using (AppClock.At(op.MadeAtUtc))
                await _next(context);
            status = response.StatusCode;
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "Sync: change {OpId} ({Method} {Path}) failed", op.OpId, op.Method, op.Path);
            status = StatusCodes.Status500InternalServerError;
            captured.SetLength(0);
            captured.Write(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new { message = "The server could not apply this change: " + ex.Message }, Json)));
        }
        finally
        {
            SyncSaveHook.Set(context, null);
            (request.Method, request.Path, request.QueryString, request.Body, request.ContentType, request.ContentLength, response.Body, context.User) = saved;
            context.SetEndpoint(null);
            request.RouteValues.Clear();
            if (!response.HasStarted)
            {
                response.Headers.Clear();
                response.StatusCode = StatusCodes.Status200OK;
            }
        }

        var text = Encoding.UTF8.GetString(captured.ToArray());
        return (status, text.Length > 200_000 ? text[..200_000] : text);
    }

    private static async Task Problem(HttpContext context, int status, string message)
    {
        context.Response.StatusCode = status;
        context.Response.ContentType = "application/json";
        await JsonSerializer.SerializeAsync(context.Response.Body, new { message }, Json);
    }

    /// <summary>Saves the change's record with its first save, and notes the rows it adds</summary>
    private sealed class AppliedHook : ISyncSaveHook
    {
        private readonly string _opId;
        private readonly int _tenantId;
        private readonly string? _deviceId;
        public bool Added { get; private set; }
        public List<TraceRow> Trace { get; } = new();

        public AppliedHook(string opId, int tenantId, string? deviceId) => (_opId, _tenantId, _deviceId) = (opId, tenantId, deviceId);

        public void BeforeSave(AppDbContext db)
        {
            if (Added) return;
            db.SyncAppliedOps.Add(new SyncAppliedOp { OpId = _opId, TenantId = _tenantId, DeviceId = _deviceId, AppliedAtUtc = DateTime.UtcNow });
            Added = true;
        }

        public void AfterSave(IReadOnlyList<Microsoft.EntityFrameworkCore.ChangeTracking.EntityEntry> added) => Trace.AddRange(SyncSaveHook.Rows(added));
    }
}
