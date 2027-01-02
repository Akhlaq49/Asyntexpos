using System.Security.Cryptography;

namespace ReactPosApi.Services.Sync.Desktop;

/// <summary>Settings of the offline desktop app (section "Desktop")</summary>
public sealed class DesktopOptions
{
    public bool Enabled { get; set; }
    /// <summary>Where the app keeps its data: the database, uploaded pictures, its sign-in key</summary>
    public string DataDir { get; set; } = "";
    /// <summary>The server's API, where changes are synced: https://POSbackend.novaphonesbwp.com/api/</summary>
    public string LiveApiUrl { get; set; } = "";
    /// <summary>The POS pages (the frontend's build), served from here</summary>
    public string? WebRoot { get; set; }
}

/// <summary>
/// The backend as the offline desktop app runs it (the desktop shell starts it with NOVA_DESKTOP_DATA set): its data
/// in SQLite in the user's folder, its own sign-in key, and the POS pages served from here. Everything else is the
/// same backend as the server's.
/// </summary>
public static class DesktopMode
{
    public const string DataVariable = "NOVA_DESKTOP_DATA";
    public const string WebVariable = "NOVA_DESKTOP_WEB";
    public const string DatabaseFile = "nova-pos.db";

    /// <summary>The data folder when running as the desktop app, else null</summary>
    public static string? DataDir()
    {
        var dir = Environment.GetEnvironmentVariable(DataVariable);
        if (string.IsNullOrWhiteSpace(dir)) return null;
        dir = Path.GetFullPath(dir);
        Directory.CreateDirectory(Path.Combine(dir, "wwwroot", "uploads"));
        return dir;
    }

    /// <summary>
    /// Settings: appsettings.json and appsettings.Desktop.json next to the program (the content root is the data
    /// folder, where uploads go), then the database file and the sign-in key of this computer
    /// </summary>
    public static void Configure(WebApplicationBuilder builder, string dataDir)
    {
        var programDir = AppContext.BaseDirectory;
        builder.Configuration.AddJsonFile(Path.Combine(programDir, "appsettings.json"), optional: true, reloadOnChange: false);
        builder.Configuration.AddJsonFile(Path.Combine(programDir, "appsettings.Desktop.json"), optional: true, reloadOnChange: false);
        // the shell's settings (Desktop__LiveApiUrl ...) still win over the files
        builder.Configuration.AddEnvironmentVariables();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Desktop:Enabled"] = "true",
            ["Desktop:DataDir"] = dataDir,
            ["Desktop:WebRoot"] = Environment.GetEnvironmentVariable(WebVariable) ?? builder.Configuration["Desktop:WebRoot"],
            ["ConnectionStrings:DefaultConnection"] = $"Data Source={Path.Combine(dataDir, DatabaseFile)};Cache=Shared;Default Timeout=30",
            ["Jwt:Key"] = SigningKey(dataDir),
            ["Jwt:Issuer"] = "NovaPOS.Desktop",
            ["Jwt:Audience"] = "NovaPOS.Desktop",
        });
    }

    /// <summary>This computer's own key for its sign-ins: made once, kept in the data folder</summary>
    private static string SigningKey(string dataDir)
    {
        var file = Path.Combine(dataDir, "signing.key");
        if (File.Exists(file))
        {
            var key = File.ReadAllText(file).Trim();
            if (key.Length >= 64) return key;
        }
        var made = Convert.ToBase64String(RandomNumberGenerator.GetBytes(64));
        File.WriteAllText(file, made);
        return made;
    }
}
