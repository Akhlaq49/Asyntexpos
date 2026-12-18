using System.ComponentModel.DataAnnotations;

namespace ReactPosApi.Models;

/// <summary>
/// A quotation saved as a draft (e.g. one floor of a house, from Drawing to Solution) instead of as a final quotation.
/// It has no quotation number and is not a quotation yet: it is not listed, approved, printed or converted.
/// Several drafts are merged into one final quotation, which then gets the next number (QT-0001, QT-0002 ...).
/// The form as it was filled in is kept as JSON (Payload), so the draft opens again exactly as it was saved.
/// </summary>
public class QuotationDraft : ITenantEntity
{
    public int Id { get; set; }
    public int TenantId { get; set; }

    /// <summary>The name given to it, e.g. "Ahmad house ground floor quotation"</summary>
    [MaxLength(200)]
    public string Name { get; set; } = string.Empty;

    public int? CustomerId { get; set; }
    [MaxLength(100)]
    public string CustomerName { get; set; } = string.Empty;

    /// <summary>shown in the drafts list (the payload holds the lines)</summary>
    public decimal GrandTotal { get; set; }
    public int ItemCount { get; set; }

    /// <summary>The quotation form as it was saved (CreateQuotationDto as JSON)</summary>
    public string Payload { get; set; } = "{}";

    /// <summary>Open, or Merged once it went into a final quotation / another draft (kept as history)</summary>
    [MaxLength(20)]
    public string Status { get; set; } = QuotationDraftStatus.Open;
    public int? MergedIntoQuotationId { get; set; }
    /// <summary>what it went into: the quotation number (QT-0007) or the name of the combined draft</summary>
    [MaxLength(200)]
    public string? MergedInto { get; set; }
    public DateTime? MergedAt { get; set; }

    /// <summary>who made it: staff only see their own drafts (admins see all)</summary>
    public int? CreatedById { get; set; }
    [MaxLength(150)]
    public string? CreatedByName { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

public static class QuotationDraftStatus
{
    public const string Open = "Open", Merged = "Merged";
}
