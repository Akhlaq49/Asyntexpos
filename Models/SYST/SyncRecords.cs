using System.ComponentModel.DataAnnotations;

namespace ReactPosApi.Models;

// Offline desktop app and its sync with the server (Services/SYST/Sync). Not company records: no TenantId, really deleted.

/// <summary>
/// Desktop app: one change made offline, in the order it was made. The request is kept as it came in, so on sync the
/// server runs it through the same code and rules as a change made online. Table SYST_OUTB.
/// </summary>
public class SyncOutboxOp
{
    [Key] public int Id { get; set; }
    /// <summary>The change's own id: the server applies a change once however many times it is sent</summary>
    [MaxLength(36)] public string OpId { get; set; } = Guid.NewGuid().ToString();
    [MaxLength(10)] public string Method { get; set; } = "";
    [MaxLength(400)] public string Path { get; set; } = "";
    [MaxLength(2000)] public string? Query { get; set; }
    [MaxLength(200)] public string? ContentType { get; set; }
    public byte[]? Body { get; set; }
    /// <summary>Who made it (the same user id on the server: users come from it)</summary>
    public int UserId { get; set; }
    [MaxLength(150)] public string? UserName { get; set; }
    public DateTime MadeAtUtc { get; set; }
    /// <summary>Pending, Applied, Failed, Skipped</summary>
    [MaxLength(10)] public string Status { get; set; } = SyncStatus.Pending;
    /// <summary>The rows the change added here, in order: [{"t":"INVT_PROD","id":1000000001}]</summary>
    public string? Trace { get; set; }
    public int? LocalStatus { get; set; }
    /// <summary>Why the server refused it</summary>
    public string? Error { get; set; }
    public DateTime? TriedAtUtc { get; set; }
}

public static class SyncStatus
{
    public const string Pending = "Pending", Applied = "Applied", Failed = "Failed", Skipped = "Skipped";
}

/// <summary>Desktop app: a row added offline and the id the server gave the same row. Table SYST_IDMP.</summary>
public class SyncIdMap
{
    [Key] public int Id { get; set; }
    [MaxLength(20)] public string TableName { get; set; } = "";
    public int LocalId { get; set; }
    public int ServerId { get; set; }
}

/// <summary>Desktop app: its settings (device id, the server sign-in, last sync ...). Table SYST_DSKT.</summary>
public class SyncSetting
{
    [Key, MaxLength(50)] public string Name { get; set; } = "";
    public string? Value { get; set; }
}

/// <summary>
/// Server: a change from a desktop app that was applied, with what it answered, so sending it again (the answer was
/// lost on the way) gives the same answer and changes nothing. Table SYST_SYNC (Database/SYST/Sync.sql).
/// </summary>
public class SyncAppliedOp
{
    [Key, MaxLength(36)] public string OpId { get; set; } = "";
    public int TenantId { get; set; }
    [MaxLength(36)] public string? DeviceId { get; set; }
    public DateTime AppliedAtUtc { get; set; }
    public int? ResponseStatus { get; set; }
    public string? ResponseBody { get; set; }
    public string? Trace { get; set; }
}
