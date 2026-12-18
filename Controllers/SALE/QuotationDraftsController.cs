using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ReactPosApi.Data;
using ReactPosApi.DTOs;
using ReactPosApi.Models;
using ReactPosApi.Services;

namespace ReactPosApi.Controllers;

/// <summary>
/// Sales > Quotations > Draft Quotations. A quotation is submitted either as final (a normal quotation with the next
/// number, POST api/quotations) or as a named draft here (e.g. one floor of a house). Drafts have no number; one or
/// more of them are merged into a single final quotation (finalize), which gets the next number in the series, and the
/// drafts are then marked Merged. Staff see only their own drafts (admins see all), as with quotations.
/// </summary>
[Authorize]
[ApiController]
[Route("api/quotation-drafts")]
public class QuotationDraftsController : ControllerBase
{
    private readonly AppDbContext _db;
    public QuotationDraftsController(AppDbContext db) => _db = db;

    private bool IsAdmin => User.FindFirstValue(ClaimTypes.Role) is RoleCatalog.SuperAdmin or RoleCatalog.Admin;
    private int MyId => int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : 0;
    private string MyName => User.FindFirstValue(ClaimTypes.Name) ?? "";
    private IQueryable<QuotationDraft> Visible => IsAdmin ? _db.QuotationDrafts : _db.QuotationDrafts.Where(d => d.CreatedById == MyId);

    /// <summary>name + the quotation form as it is (the same body as POST api/quotations);
    /// sourceDraftIds: drafts combined into this new draft (they are marked Merged)</summary>
    public record SaveDraftDto(string? Name, JsonElement Quotation, List<int>? SourceDraftIds);
    /// <summary>the final quotation made from these drafts</summary>
    public record FinalizeDto(List<int>? DraftIds, CreateQuotationDto? Quotation);

    private static object Summary(QuotationDraft d) => new
    {
        d.Id, d.Name, d.CustomerId, d.CustomerName, d.GrandTotal, d.ItemCount, d.Status, d.MergedInto, d.MergedIntoQuotationId,
        d.MergedAt, d.CreatedByName, d.CreatedAt, d.UpdatedAt,
    };

    /// <summary>Open drafts, newest first; all=true also lists the merged ones (history)</summary>
    [HttpGet]
    public async Task<IActionResult> GetAll([FromQuery] bool all = false)
    {
        var q = Visible;
        if (!all) q = q.Where(d => d.Status == QuotationDraftStatus.Open);
        var list = await q.OrderByDescending(d => d.UpdatedAt).ThenByDescending(d => d.Id).ToListAsync();
        return Ok(list.Select(Summary));
    }

    /// <summary>One draft with the saved quotation form</summary>
    [HttpGet("{id:int}")]
    public async Task<IActionResult> Get(int id)
    {
        var d = await Visible.FirstOrDefaultAsync(x => x.Id == id);
        if (d == null) return NotFound();
        using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(d.Payload) ? "{}" : d.Payload);
        return Ok(new
        {
            d.Id, d.Name, d.CustomerId, d.CustomerName, d.GrandTotal, d.ItemCount, d.Status, d.MergedInto, d.MergedIntoQuotationId,
            d.CreatedByName, d.CreatedAt, d.UpdatedAt, Quotation = doc.RootElement.Clone(),
        });
    }

    [HttpPost]
    public async Task<IActionResult> Create([FromBody] SaveDraftDto dto)
    {
        var problem = Check(dto);
        if (problem != null) return BadRequest(new { message = problem });
        var sources = await OpenDraftsAsync(dto.SourceDraftIds);
        if (sources.Error != null) return BadRequest(new { message = sources.Error });

        var draft = new QuotationDraft { CreatedById = MyId, CreatedByName = MyName, CreatedAt = DateTime.UtcNow };
        Fill(draft, dto);
        _db.QuotationDrafts.Add(draft);
        foreach (var s in sources.Drafts) MarkMerged(s, draft.Name, null);
        await _db.SaveChangesAsync();
        return Ok(Summary(draft));
    }

    /// <summary>The draft saved again (opened from the list, changed, submitted as draft)</summary>
    [HttpPut("{id:int}")]
    public async Task<IActionResult> Update(int id, [FromBody] SaveDraftDto dto)
    {
        var draft = await Visible.FirstOrDefaultAsync(x => x.Id == id);
        if (draft == null) return NotFound();
        if (draft.Status != QuotationDraftStatus.Open) return BadRequest(new { message = $"\"{draft.Name}\" was already merged into {draft.MergedInto} and can't be changed." });
        var problem = Check(dto);
        if (problem != null) return BadRequest(new { message = problem });
        var sources = await OpenDraftsAsync(dto.SourceDraftIds?.Where(x => x != id).ToList());
        if (sources.Error != null) return BadRequest(new { message = sources.Error });

        Fill(draft, dto);
        foreach (var s in sources.Drafts) MarkMerged(s, draft.Name, null);
        await _db.SaveChangesAsync();
        return Ok(Summary(draft));
    }

    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Delete(int id)
    {
        var draft = await Visible.FirstOrDefaultAsync(x => x.Id == id);
        if (draft == null) return NotFound();
        _db.QuotationDrafts.Remove(draft);   // soft delete (Data/SoftDelete.cs)
        await _db.SaveChangesAsync();
        return NoContent();
    }

    /// <summary>
    /// One final quotation from one or more drafts: created exactly like POST api/quotations (the next number QT-0001,
    /// QT-0002 ... unless a free one was typed), and the drafts are marked Merged into it - all or nothing.
    /// </summary>
    [HttpPost("finalize")]
    public async Task<IActionResult> Finalize([FromBody] FinalizeDto dto, [FromServices] IQuotationService quotations)
    {
        if (dto.Quotation == null) return BadRequest(new { message = "The quotation is missing." });
        if (dto.Quotation.Items.Count == 0) return BadRequest(new { message = "Add at least one product to the quotation." });
        var sources = await OpenDraftsAsync(dto.DraftIds);
        if (sources.Error != null) return BadRequest(new { message = sources.Error });
        if (sources.Drafts.Count == 0) return BadRequest(new { message = "Choose the draft quotations to merge." });

        dto.Quotation.CreatedById = MyId; dto.Quotation.CreatedByName = MyName;
        await using var transaction = await _db.Database.BeginTransactionAsync();
        try
        {
            var result = await quotations.CreateAsync(dto.Quotation);   // { Id } of the new quotation
            var newId = (int)result.GetType().GetProperty("Id")!.GetValue(result)!;
            var created = await _db.Quotations.Where(q => q.Id == newId).Select(q => new { q.Id, q.Reference }).FirstAsync();
            foreach (var d in sources.Drafts) MarkMerged(d, created.Reference, created.Id);
            await _db.SaveChangesAsync();
            await transaction.CommitAsync();
            return Ok(new { created.Id, created.Reference, merged = sources.Drafts.Select(d => d.Name).ToList() });
        }
        catch (InvalidOperationException ex)
        {
            await transaction.RollbackAsync();
            return BadRequest(new { message = ex.Message });
        }
    }

    private static string? Check(SaveDraftDto dto)
    {
        var name = dto.Name?.Trim() ?? "";
        if (name.Length == 0) return "Give the draft a name, e.g. \"Ahmad house ground floor quotation\".";
        if (name.Length > 200) return "The draft name can be at most 200 characters.";
        if (dto.Quotation.ValueKind != JsonValueKind.Object) return "The quotation is missing.";
        return null;
    }

    /// <summary>name, the form as JSON, and what the list shows (customer, total, number of lines) read from it</summary>
    private static void Fill(QuotationDraft d, SaveDraftDto dto)
    {
        var q = dto.Quotation;
        d.Name = dto.Name!.Trim();
        d.Payload = q.GetRawText();
        d.CustomerId = q.TryGetProperty("customerId", out var cid) && cid.ValueKind == JsonValueKind.Number ? cid.GetInt32() : null;
        var cname = q.TryGetProperty("customerName", out var cn) && cn.ValueKind == JsonValueKind.String ? cn.GetString() ?? "" : "";
        d.CustomerName = cname.Length > 100 ? cname[..100] : cname;
        d.GrandTotal = q.TryGetProperty("grandTotal", out var gt) && gt.ValueKind == JsonValueKind.Number ? gt.GetDecimal() : 0;
        d.ItemCount = q.TryGetProperty("items", out var items) && items.ValueKind == JsonValueKind.Array ? items.GetArrayLength() : 0;
        d.UpdatedAt = DateTime.UtcNow;
    }

    private void MarkMerged(QuotationDraft d, string into, int? quotationId)
    {
        d.Status = QuotationDraftStatus.Merged;
        d.MergedInto = into.Length > 200 ? into[..200] : into;
        d.MergedIntoQuotationId = quotationId;
        d.MergedAt = DateTime.UtcNow;
        d.UpdatedAt = DateTime.UtcNow;
    }

    /// <summary>The drafts with these ids, all visible to this user and still open</summary>
    private async Task<(List<QuotationDraft> Drafts, string? Error)> OpenDraftsAsync(List<int>? ids)
    {
        var wanted = (ids ?? new()).Distinct().ToList();
        if (wanted.Count == 0) return (new(), null);
        var drafts = await Visible.Where(d => wanted.Contains(d.Id)).ToListAsync();
        if (drafts.Count != wanted.Count) return (drafts, "One of the chosen drafts was not found - reload the list.");
        var used = drafts.FirstOrDefault(d => d.Status != QuotationDraftStatus.Open);
        if (used != null) return (drafts, $"\"{used.Name}\" was already merged into {used.MergedInto}.");
        return (drafts, null);
    }
}
