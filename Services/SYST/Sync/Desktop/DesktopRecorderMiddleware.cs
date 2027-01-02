using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using ReactPosApi.Data;
using ReactPosApi.Models;

namespace ReactPosApi.Services.Sync.Desktop;

/// <summary>
/// Desktop app: every change made here (an API request that saves something) is kept in SYST_OUTB, saved in the
/// same transaction as the change itself, to be sent to the server at the next sync. Also:
/// <list type="bullet">
/// <item>changes wait for each other and for a running sync (<see cref="DesktopSyncService.WriteGate"/>), so they
/// are kept in the order they were saved</item>
/// <item>Website Products goes to the server straight away as well (the website reads the server); without internet
/// it goes at the next sync. The answer says which: header X-Website-Live "sent" or "queued"</item>
/// <item>sign-in: a good sign-in here also signs in at the server with the same password, for the sync</item>
/// <item>the assistant and WhatsApp need the internet: they are in the web POS</item>
/// </list>
/// After UseAuthentication (it needs the user), before the endpoints.
/// </summary>
public sealed class DesktopRecorderMiddleware
{
    private static readonly string[] NotRecorded = { "/api/auth/login", "/api/auth/register", "/api/desktop", "/api/sync" };
    private static readonly string[] OnlineOnly = { "/api/agent", "/api/whatsapp" };
    public const string WebsiteHeader = "X-Website-Live";
    private const long MaxBody = 64L * 1024 * 1024;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly RequestDelegate _next;
    private readonly ILogger<DesktopRecorderMiddleware> _log;

    public DesktopRecorderMiddleware(RequestDelegate next, ILogger<DesktopRecorderMiddleware> log)
    {
        _next = next;
        _log = log;
    }

    public async Task InvokeAsync(HttpContext context, DesktopSyncService sync, LiveApiClient live, IServiceScopeFactory scopes)
    {
        var request = context.Request;
        var path = request.Path;

        if (OnlineOnly.Any(p => path.StartsWithSegments(p, StringComparison.OrdinalIgnoreCase)))
        {
            context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            await context.Response.WriteAsJsonAsync(new { message = "This needs the internet: use it in the web POS." });
            return;
        }

        if (HttpMethods.IsPost(request.Method) && path.Equals("/api/auth/login", StringComparison.OrdinalIgnoreCase))
        {
            await SignInAsync(context, sync);
            return;
        }

        var changes = HttpMethods.IsPost(request.Method) || HttpMethods.IsPut(request.Method) || HttpMethods.IsPatch(request.Method) || HttpMethods.IsDelete(request.Method);
        if (!changes || !path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase)
            || NotRecorded.Any(p => path.StartsWithSegments(p, StringComparison.OrdinalIgnoreCase))
            || context.User.Identity?.IsAuthenticated != true
            || !int.TryParse(context.User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
        {
            await _next(context);
            return;
        }

        if (request.ContentLength > MaxBody)
        {
            context.Response.StatusCode = StatusCodes.Status413PayloadTooLarge;
            await context.Response.WriteAsJsonAsync(new { message = "This is too large to keep for the sync (64 MB at most)." });
            return;
        }

        if (!await sync.WriteGate.WaitAsync(TimeSpan.FromSeconds(20)))
        {
            context.Response.StatusCode = StatusCodes.Status423Locked;
            await context.Response.WriteAsJsonAsync(new { message = "A sync is running. Try again in a moment." });
            return;
        }
        try
        {
            request.EnableBuffering(MaxBody);
            using var copy = new MemoryStream();
            await request.Body.CopyToAsync(copy);
            request.Body.Position = 0;
            var body = copy.ToArray();

            var hook = new RecordingHook(new SyncOutboxOp
            {
                Method = request.Method.ToUpperInvariant(),
                Path = path.Value ?? "",
                Query = request.QueryString.HasValue ? request.QueryString.Value : null,
                ContentType = request.ContentType,
                Body = body.Length == 0 ? null : body,
                UserId = userId,
                UserName = context.User.FindFirstValue(ClaimTypes.Name),
                MadeAtUtc = DateTime.UtcNow,
            });

            if (HttpMethods.IsPut(request.Method) && path.Equals("/api/website-products", StringComparison.OrdinalIgnoreCase))
            {
                var sent = await SendWebsiteAsync(body, sync, live, scopes);
                context.Response.Headers[WebsiteHeader] = sent ? "sent" : "queued";
            }

            SyncSaveHook.Set(context, hook);
            try
            {
                await _next(context);
            }
            finally
            {
                SyncSaveHook.Set(context, null);
            }

            if (hook.Added)
            {
                using var scope = scopes.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                var row = await db.SyncOutbox.FirstOrDefaultAsync(o => o.OpId == hook.Op.OpId);
                if (row != null)
                {
                    row.Trace = SyncSaveHook.Serialize(hook.Trace);
                    row.LocalStatus = context.Response.StatusCode;
                    await db.SaveChangesAsync();
                }
            }
        }
        finally
        {
            sync.WriteGate.Release();
        }
    }

    /// <summary>
    /// The website change at the server now. It is kept for the sync as well: sent again it sets the same thing,
    /// and it keeps its place after changes made before it that are still waiting.
    /// </summary>
    private async Task<bool> SendWebsiteAsync(byte[] body, DesktopSyncService sync, LiveApiClient live, IServiceScopeFactory scopes)
    {
        try
        {
            var token = await sync.LiveTokenAsync();
            if (token == null) return false;
            Dictionary<int, int> map;
            using (var scope = scopes.CreateScope())
                map = await scope.ServiceProvider.GetRequiredService<AppDbContext>().SyncIdMaps.AsNoTracking().ToDictionaryAsync(m => m.LocalId, m => m.ServerId);
            var rewriter = new IdRewriter(map);
            var rewritten = await rewriter.BodyAsync(body, "application/json");
            // a product made here and not synced yet is not on the server: all of it goes at the sync
            if (rewriter.Missing.Count > 0 || rewritten == null) return false;
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            await live.PutWebsiteAsync(token, rewritten, cts.Token);
            return true;
        }
        catch (Exception e)
        {
            _log.LogInformation("Website Products not sent to the server now ({Reason}): it goes at the next sync", e.Message);
            return false;
        }
    }

    /// <summary>
    /// Sign-in here. When it works, the same email and password sign in at the server too (in the background) for the
    /// sync. When it doesn't - the password was changed, or the user was added, on the web POS - the server is asked:
    /// if it knows them, the data is synced and the sign-in tried again.
    /// </summary>
    private async Task SignInAsync(HttpContext context, DesktopSyncService sync)
    {
        var request = context.Request;
        request.EnableBuffering();
        string? email = null, password = null;
        try
        {
            var node = await JsonNode.ParseAsync(request.Body);
            email = node?["email"]?.GetValue<string>();
            password = node?["password"]?.GetValue<string>();
        }
        catch (Exception) { }

        var (status, answer) = await RunCapturedAsync(context);
        if (status is >= 200 and < 300)
        {
            await WriteAsync(context, status, answer);
            if (!string.IsNullOrEmpty(email) && !string.IsNullOrEmpty(password))
                _ = Task.Run(async () =>
                {
                    try
                    {
                        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
                        await sync.SignInLiveAsync(email, password, cts.Token);
                    }
                    catch (Exception e) { _log.LogInformation("Server sign-in not made now ({Reason})", e.Message); }
                });
            return;
        }

        if (status == StatusCodes.Status401Unauthorized && !string.IsNullOrEmpty(email) && !string.IsNullOrEmpty(password)
            && await sync.InitializedAsync())
        {
            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(90));
                var signIn = await sync.SignInLiveAsync(email, password, cts.Token);
                var result = await sync.SyncAsync(signIn.Token, cts.Token);
                if (result.Outcome == SyncOutcome.Done)
                {
                    // the data was replaced: nothing read before may be used again
                    context.RequestServices.GetService<AppDbContext>()?.ChangeTracker.Clear();
                    (status, answer) = await RunCapturedAsync(context);
                }
            }
            catch (Exception e) { _log.LogInformation("Sign-in at the server did not help ({Reason})", e.Message); }
        }
        await WriteAsync(context, status, answer);
    }

    /// <summary>The rest of the pipeline, its answer kept aside (it may be run again)</summary>
    private async Task<(int Status, byte[] Body)> RunCapturedAsync(HttpContext context)
    {
        var original = context.Response.Body;
        using var buffer = new MemoryStream();
        context.Request.Body.Position = 0;
        context.Response.Body = buffer;
        try
        {
            await _next(context);
        }
        finally
        {
            context.Response.Body = original;
        }
        var status = context.Response.StatusCode;
        if (!context.Response.HasStarted)
        {
            var type = context.Response.ContentType;
            context.Response.Clear();
            context.Response.ContentType = type;
        }
        return (status, buffer.ToArray());
    }

    private static async Task WriteAsync(HttpContext context, int status, byte[] body)
    {
        context.Response.StatusCode = status;
        context.Response.ContentType ??= "application/json";
        await context.Response.Body.WriteAsync(body);
    }

    /// <summary>Adds the change's record with its first save, and notes the rows it adds</summary>
    private sealed class RecordingHook : ISyncSaveHook
    {
        public SyncOutboxOp Op { get; }
        public bool Added { get; private set; }
        public List<TraceRow> Trace { get; } = new();

        public RecordingHook(SyncOutboxOp op) => Op = op;

        public void BeforeSave(AppDbContext db)
        {
            if (Added) return;
            db.SyncOutbox.Add(Op);
            Added = true;
        }

        public void AfterSave(IReadOnlyList<EntityEntry> added) => Trace.AddRange(SyncSaveHook.Rows(added));
    }
}
