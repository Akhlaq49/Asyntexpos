namespace ReactPosApi.Services.Sync.Desktop;

/// <summary>
/// Desktop app: pictures uploaded on the server (/uploads/...) are fetched from it the first time they are shown
/// and kept in the data folder, so they show offline afterwards. Before UseStaticFiles, which then serves them.
/// </summary>
public sealed class DesktopMediaMiddleware
{
    private readonly RequestDelegate _next;
    private readonly IWebHostEnvironment _env;
    private readonly ILogger<DesktopMediaMiddleware> _log;

    public DesktopMediaMiddleware(RequestDelegate next, IWebHostEnvironment env, ILogger<DesktopMediaMiddleware> log)
    {
        _next = next;
        _env = env;
        _log = log;
    }

    public async Task InvokeAsync(HttpContext context, LiveApiClient live)
    {
        var path = context.Request.Path.Value ?? "";
        if (HttpMethods.IsGet(context.Request.Method) && path.StartsWith("/uploads/", StringComparison.OrdinalIgnoreCase)
            && !path.Contains("..", StringComparison.Ordinal) && !path.Contains('\\'))
        {
            var root = Path.GetFullPath(_env.WebRootPath);
            var file = Path.GetFullPath(Path.Combine(root, path.TrimStart('/').Replace('/', Path.DirectorySeparatorChar)));
            if (file.StartsWith(root, StringComparison.OrdinalIgnoreCase) && !File.Exists(file))
            {
                try
                {
                    using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
                    var bytes = await live.MediaAsync(path, cts.Token);
                    if (bytes != null)
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                        await File.WriteAllBytesAsync(file + ".part", bytes);
                        File.Move(file + ".part", file, overwrite: true);
                    }
                }
                catch (Exception e) { _log.LogDebug("Picture {Path} not fetched ({Reason})", path, e.Message); }
            }
        }
        await _next(context);
    }
}
