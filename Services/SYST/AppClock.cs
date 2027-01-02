namespace ReactPosApi;

/// <summary>
/// The time the app stamps on what it saves. Normally the real time; while the server applies a change made
/// offline in the desktop app (Services/SYST/Sync), it is the time the change was made there, so an offline sale
/// keeps the hour it was sold instead of the hour it was synced.
/// </summary>
public static class AppClock
{
    private static readonly AsyncLocal<DateTime?> Override = new();

    public static DateTime UtcNow => Override.Value ?? DateTime.UtcNow;
    public static DateTime Now => Override.Value is { } utc ? TimeZoneInfo.ConvertTimeFromUtc(utc, TimeZoneInfo.Local) : DateTime.Now;
    public static DateTime Today => Now.Date;

    /// <summary>Until the returned scope is disposed, the clock reads <paramref name="utc"/> in this async flow</summary>
    public static IDisposable At(DateTime utc)
    {
        var before = Override.Value;
        Override.Value = DateTime.SpecifyKind(utc, DateTimeKind.Utc);
        return new Restore(before);
    }

    private sealed class Restore(DateTime? before) : IDisposable
    {
        public void Dispose() => Override.Value = before;
    }
}
