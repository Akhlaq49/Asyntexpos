using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace ReactPosApi.Services.Sync.Desktop;

/// <summary>The server refused: its reason is the message</summary>
public sealed class LiveRefusedException(string message, int status) : Exception(message)
{
    public int Status { get; } = status;
}

/// <summary>The server sign-in is missing or has expired</summary>
public sealed class LiveSignInNeededException(string message) : Exception(message);

/// <summary>A sign-in at the server</summary>
public sealed record LiveSignIn(string Token, int UserId, string Email, string Name);

/// <summary>
/// Desktop app: the server's API (Desktop:LiveApiUrl). No answer (no internet, the server down) comes out as
/// HttpRequestException or TaskCanceledException.
/// </summary>
public sealed class LiveApiClient
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly HttpClient _http;

    public LiveApiClient(HttpClient http) => _http = http;

    /// <summary>https://server/ - where /uploads/... are</summary>
    private Uri Origin => new(_http.BaseAddress!.GetLeftPart(UriPartial.Authority) + "/");

    public async Task<LiveSignIn> SignInAsync(string email, string password, CancellationToken ct)
    {
        using var response = await _http.PostAsync("auth/login",
            new StringContent(JsonSerializer.Serialize(new { email, password }), Encoding.UTF8, "application/json"), ct);
        var text = await response.Content.ReadAsStringAsync(ct);
        if (!response.IsSuccessStatusCode) throw new LiveRefusedException(MessageOf(text, "The server did not accept this email and password."), (int)response.StatusCode);
        using var doc = JsonDocument.Parse(text);
        var root = doc.RootElement;
        var user = root.GetProperty("user");
        return new LiveSignIn(root.GetProperty("token").GetString()!, user.GetProperty("id").GetInt32(),
            user.TryGetProperty("email", out var e) ? e.GetString() ?? email : email,
            user.TryGetProperty("fullName", out var n) ? n.GetString() ?? "" : "");
    }

    public async Task<SyncOpResult> ApplyAsync(string token, SyncOpEnvelope op, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "sync/apply")
        {
            Content = new StringContent(JsonSerializer.Serialize(op, Json), Encoding.UTF8, "application/json"),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await _http.SendAsync(request, ct);
        var text = await response.Content.ReadAsStringAsync(ct);
        if (response.StatusCode == HttpStatusCode.Unauthorized) throw new LiveSignInNeededException(MessageOf(text, "Sign in to the server again."));
        if (!response.IsSuccessStatusCode) throw new LiveRefusedException(MessageOf(text, $"The server answered {(int)response.StatusCode}."), (int)response.StatusCode);
        return JsonSerializer.Deserialize<SyncOpResult>(text, Json)!;
    }

    public async Task<JsonDocument> SnapshotAsync(string token, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "sync/snapshot");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        if (response.StatusCode == HttpStatusCode.Unauthorized) throw new LiveSignInNeededException("Sign in to the server again.");
        if (!response.IsSuccessStatusCode)
            throw new LiveRefusedException(MessageOf(await response.Content.ReadAsStringAsync(ct), "The server did not send the data."), (int)response.StatusCode);
        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        return await JsonDocument.ParseAsync(stream, default, ct);
    }

    /// <summary>Website Products: show / hide on the website, at the server straight away</summary>
    public async Task PutWebsiteAsync(string token, byte[] body, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Put, "website-products") { Content = new ByteArrayContent(body) };
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await _http.SendAsync(request, ct);
        if (response.StatusCode == HttpStatusCode.Unauthorized) throw new LiveSignInNeededException("Sign in to the server again.");
        if (!response.IsSuccessStatusCode)
            throw new LiveRefusedException(MessageOf(await response.Content.ReadAsStringAsync(ct), "The website was not changed."), (int)response.StatusCode);
    }

    /// <summary>A picture uploaded on the server (/uploads/...), or null</summary>
    public async Task<byte[]?> MediaAsync(string path, CancellationToken ct)
    {
        using var response = await _http.GetAsync(new Uri(Origin, path.TrimStart('/')), ct);
        return response.IsSuccessStatusCode ? await response.Content.ReadAsByteArrayAsync(ct) : null;
    }

    /// <summary>The "message" of an error answer, else the answer itself (short)</summary>
    public static string MessageOf(string? text, string fallback)
    {
        if (string.IsNullOrWhiteSpace(text)) return fallback;
        try
        {
            using var doc = JsonDocument.Parse(text);
            if (doc.RootElement.ValueKind == JsonValueKind.Object)
            {
                foreach (var name in new[] { "message", "title", "error" })
                    if (doc.RootElement.TryGetProperty(name, out var m) && m.ValueKind == JsonValueKind.String && m.GetString() is { Length: > 0 } s)
                        return s;
                if (doc.RootElement.TryGetProperty("errors", out var errors) && errors.ValueKind == JsonValueKind.Object)
                    return string.Join(" ", errors.EnumerateObject().SelectMany(p => p.Value.ValueKind == JsonValueKind.Array ? p.Value.EnumerateArray().Select(v => v.ToString()) : new[] { p.Value.ToString() }));
            }
            if (doc.RootElement.ValueKind == JsonValueKind.String) return doc.RootElement.GetString() ?? fallback;
        }
        catch (JsonException) { }
        var plain = text.Trim();
        return plain.Length > 300 ? plain[..300] : plain;
    }
}
