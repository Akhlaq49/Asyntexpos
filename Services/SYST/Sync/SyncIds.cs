using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Net.Http.Headers;
using ReactPosApi.Models;

namespace ReactPosApi.Services.Sync;

/// <summary>
/// Ids of rows added in the desktop app while offline. Every table counts from its own band above 1,000,000,000
/// (the server's own ids are far below), so an id says by itself that it was made offline, and no two tables share
/// one: an id alone finds its server id.
/// </summary>
public static class LocalIds
{
    public const int Base = 1_000_000_000;
    public const int BandSize = 20_000_000;

    public static bool IsLocal(long value) => value >= Base && value <= int.MaxValue;

    /// <summary>The first id of band <paramref name="index"/> (0 = the first table)</summary>
    public static long BandStart(int index) => Base + (long)index * BandSize;

    /// <summary>Tables that fit: 1,000,000,000 + n x 20,000,000 stays under 2,147,483,647</summary>
    public const int MaxBands = 57;

    /// <summary>
    /// The server id of each row a change added here: the two lists of added rows are matched table by table in
    /// order (the same code added them on both sides). A table whose count differs is left out: its rows are not
    /// matched rather than matched wrongly, and a later change that needs one of them is stopped.
    /// </summary>
    public static List<SyncIdMap> Pair(IReadOnlyList<TraceRow> local, IReadOnlyList<TraceRow> server)
    {
        var result = new List<SyncIdMap>();
        var serverByTable = server.GroupBy(r => r.T).ToDictionary(g => g.Key, g => g.Select(r => r.Id).ToList());
        foreach (var table in local.GroupBy(r => r.T))
        {
            var mine = table.Select(r => r.Id).ToList();
            if (!serverByTable.TryGetValue(table.Key, out var theirs) || theirs.Count != mine.Count) continue;
            for (var i = 0; i < mine.Count; i++)
                if (IsLocal(mine[i]))
                    result.Add(new SyncIdMap { TableName = table.Key, LocalId = mine[i], ServerId = theirs[i] });
        }
        return result;
    }
}

/// <summary>
/// Puts the server's ids in place of offline ids in a recorded request: its path, query and body (JSON, a form or
/// a multipart form with files). An offline id with no server id yet, where an id is expected, is listed in
/// <see cref="Missing"/>: the change depends on one that has not reached the server.
/// </summary>
public sealed class IdRewriter
{
    private readonly IReadOnlyDictionary<int, int> _map;
    public HashSet<int> Missing { get; } = new();

    public IdRewriter(IReadOnlyDictionary<int, int> map) => _map = map;

    /// <summary>"productId", "ProductIds", "items[0].productId", "productIds[]"</summary>
    private static bool IdName(string? name)
    {
        if (name == null) return false;
        var bracket = name.IndexOf('[', StringComparison.Ordinal);
        if (bracket >= 0 && name.EndsWith(']')) name = name[..bracket];
        return name.EndsWith("id", StringComparison.OrdinalIgnoreCase) || name.EndsWith("ids", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The server id for <paramref name="value"/>, or null when it is not an offline id</summary>
    private int? Map(long value, bool idExpected)
    {
        if (!LocalIds.IsLocal(value)) return null;
        if (_map.TryGetValue((int)value, out var server)) return server;
        if (idExpected) Missing.Add((int)value);
        return null;
    }

    /// <summary>"12", or "12,13": each offline id replaced</summary>
    private string MapText(string text, bool idExpected)
    {
        var parts = text.Split(',');
        var changed = false;
        for (var i = 0; i < parts.Length; i++)
        {
            if (long.TryParse(parts[i].Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var v) && Map(v, idExpected) is { } s)
            {
                parts[i] = s.ToString(CultureInfo.InvariantCulture);
                changed = true;
            }
        }
        return changed ? string.Join(",", parts) : text;
    }

    public string Path(string path) =>
        string.Join("/", path.Split('/').Select(seg => seg.Length > 0 && seg.All(char.IsAsciiDigit) ? MapText(seg, true) : seg));

    public string? Query(string? query)
    {
        if (string.IsNullOrEmpty(query)) return query;
        var parsed = QueryHelpers.ParseQuery(query);
        var pairs = new List<KeyValuePair<string, string?>>();
        foreach (var (key, values) in parsed)
            foreach (var v in values)
                pairs.Add(new(key, v == null ? null : MapText(v, IdName(key))));
        return QueryString.Create(pairs).Value;
    }

    public async Task<byte[]?> BodyAsync(byte[]? body, string? contentType)
    {
        if (body == null || body.Length == 0 || string.IsNullOrEmpty(contentType)) return body;
        if (!MediaTypeHeaderValue.TryParse(contentType, out var media)) return body;
        var type = media.MediaType.Value ?? "";
        if (type.Contains("json", StringComparison.OrdinalIgnoreCase)) return Json(body);
        if (type.Equals("application/x-www-form-urlencoded", StringComparison.OrdinalIgnoreCase))
            return Encoding.UTF8.GetBytes(Query("?" + Encoding.UTF8.GetString(body))?.TrimStart('?') ?? "");
        if (type.Equals("multipart/form-data", StringComparison.OrdinalIgnoreCase))
            return await MultipartAsync(body, HeaderUtilities.RemoveQuotes(media.Boundary).Value ?? "");
        return body;
    }

    private byte[] Json(byte[] body)
    {
        JsonNode? root;
        try { root = JsonNode.Parse(body); }
        catch (JsonException) { return body; }
        if (root == null) return body;
        root = Walk(root, null);
        return Encoding.UTF8.GetBytes(root?.ToJsonString() ?? "null");
    }

    private JsonNode? Walk(JsonNode? node, string? name)
    {
        switch (node)
        {
            case JsonObject obj:
                foreach (var key in obj.Select(p => p.Key).ToList())
                {
                    var child = obj[key];
                    var walked = Walk(child, key);
                    if (!ReferenceEquals(walked, child)) obj[key] = walked;   // only a new value (a node has one parent)
                }
                return obj;
            case JsonArray arr:
                for (var i = 0; i < arr.Count; i++)
                {
                    var child = arr[i];
                    var walked = Walk(child, name);
                    if (!ReferenceEquals(walked, child)) arr[i] = walked;
                }
                return arr;
            case JsonValue value:
                if (value.TryGetValue<long>(out var n) || (value.TryGetValue<double>(out var d) && d == Math.Floor(d) && (n = (long)d) == d))
                    return Map(n, IdName(name)) is { } s ? JsonValue.Create(s) : node;
                if (value.TryGetValue<string>(out var text) && text.Length > 0 && text.All(c => char.IsAsciiDigit(c) || c == ','))
                {
                    var mapped = MapText(text, IdName(name));
                    return ReferenceEquals(mapped, text) ? node : JsonValue.Create(mapped);
                }
                return node;
            default:
                return node;
        }
    }

    /// <summary>A multipart form: its text fields rewritten, its files copied byte for byte</summary>
    private async Task<byte[]> MultipartAsync(byte[] body, string boundary)
    {
        if (string.IsNullOrEmpty(boundary)) return body;
        var reader = new MultipartReader(boundary, new MemoryStream(body)) { BodyLengthLimit = null, HeadersLengthLimit = 64 * 1024 };
        using var output = new MemoryStream();
        void Write(string s) { var b = Encoding.UTF8.GetBytes(s); output.Write(b, 0, b.Length); }
        MultipartSection? section;
        var any = false;
        while ((section = await reader.ReadNextSectionAsync()) != null)
        {
            any = true;
            Write($"--{boundary}\r\n");
            foreach (var (key, value) in section.Headers ?? new Dictionary<string, Microsoft.Extensions.Primitives.StringValues>())
                Write($"{key}: {value}\r\n");
            Write("\r\n");
            var isFile = ContentDispositionHeaderValue.TryParse(section.ContentDisposition, out var cd)
                         && (cd.FileName.HasValue || cd.FileNameStar.HasValue);
            if (isFile)
                await section.Body.CopyToAsync(output);
            else
            {
                using var sr = new StreamReader(section.Body, Encoding.UTF8);
                var text = await sr.ReadToEndAsync();
                var field = cd == null ? null : HeaderUtilities.RemoveQuotes(cd.Name).Value;
                Write(text.Length > 0 && text.All(c => char.IsAsciiDigit(c) || c == ',') ? MapText(text, IdName(field)) : text);
            }
            Write("\r\n");
        }
        if (!any) return body;
        Write($"--{boundary}--\r\n");
        return output.ToArray();
    }
}
