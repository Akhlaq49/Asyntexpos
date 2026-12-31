using Microsoft.EntityFrameworkCore;
using ReactPosApi.Data;
using ReactPosApi.DTOs;
using ReactPosApi.Models;

namespace ReactPosApi.Services;

/// <summary>The length of a warranty (Warranties page: Duration + Month or Year) and when it ends</summary>
public static class WarrantyTerms
{
    /// <summary>The last day the warranty covers, for one that starts on <paramref name="start"/>; null when it has no length</summary>
    public static DateTime? End(DateTime start, int? duration, string? period)
    {
        if (duration is not > 0) return null;
        var d = duration.Value;
        return (period ?? "").Trim().ToLowerInvariant() switch
        {
            "month" or "months" => start.Date.AddMonths(d),
            "year" or "years" => start.Date.AddYears(d),
            "week" or "weeks" => start.Date.AddDays(7 * d),
            "day" or "days" => start.Date.AddDays(d),
            _ => null,
        };
    }

    /// <summary>"Shop warranty (6 Months)"; null when there is no warranty</summary>
    public static string? Describe(string? name, int? duration, string? period)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        return duration is > 0 ? $"{name} ({duration} {period}{(duration != 1 ? "s" : "")})" : name;
    }
}

public interface IWarrantedItemsService
{
    Task<List<WarrantedItemDto>> ListAsync();
}

/// <summary>
/// Sales > Warranted items: everything sold with a warranty, which starts on the day of the sale.
/// A phone carries the warranty chosen for it at Mobile Stock In (kept on the phone); an accessory the warranty of its
/// product (Products > Warranty, looked up on the Warranties page). A phone that came back (sales return) is left out,
/// and so is the part of an accessory line that was returned.
/// </summary>
public class WarrantedItemsService : IWarrantedItemsService
{
    private readonly AppDbContext _db;
    public WarrantedItemsService(AppDbContext db) => _db = db;

    public async Task<List<WarrantedItemDto>> ListAsync()
    {
        var result = new List<WarrantedItemDto>();

        // phones: sold, with a warranty
        var phones = await (from u in _db.DeviceUnits
                            where u.Status == DeviceUnitStatus.Sold && u.SaleId != null && u.WarrantyName != null && u.WarrantyDuration > 0
                            join s in _db.Sales on u.SaleId equals s.Id
                            join p in _db.Products on u.ProductId equals p.Id into pj
                            from p in pj.DefaultIfEmpty()
                            select new { u, s.Id, s.Reference, s.SaleDate, s.CustomerName, s.Status, Name = p != null ? p.ProductName : "" })
                           .ToListAsync();
        foreach (var x in phones.Where(x => !Cancelled(x.Status)))
        {
            var end = WarrantyTerms.End(x.SaleDate, x.u.WarrantyDuration, x.u.WarrantyPeriod);
            if (end == null) continue;
            result.Add(new WarrantedItemDto
            {
                Kind = "Phone", SaleId = x.Id, SaleReference = x.Reference, SaleDate = x.SaleDate, CustomerName = x.CustomerName,
                ProductId = x.u.ProductId, ProductName = x.Name, Imei = x.u.Imei, SerialNumber = x.u.SerialNumber, Color = x.u.Color, Quantity = 1,
                Warranty = WarrantyTerms.Describe(x.u.WarrantyName, x.u.WarrantyDuration, x.u.WarrantyPeriod)!,
                StartsAt = x.SaleDate.Date, EndsAt = end.Value,
            });
        }

        // accessories: lines of products that have a warranty
        var warranties = await _db.Warranties.ToListAsync();
        if (warranties.Count > 0)
        {
            var lines = await (from i in _db.SaleItems
                               join s in _db.Sales on i.SaleId equals s.Id
                               join p in _db.Products on i.ProductId equals p.Id
                               where !p.IsMobileDevice && p.Warranty != null && p.Warranty != ""
                               select new { i.Id, i.ProductId, i.ProductName, i.Quantity, p.Warranty, SaleId = s.Id, s.Reference, s.SaleDate, s.CustomerName, s.Status })
                              .ToListAsync();
            var ids = lines.Select(l => l.Id).ToList();
            var returned = ids.Count == 0 ? new Dictionary<int, int>() : (await _db.SalesReturnItems
                    .Where(r => r.SaleItemId != null && ids.Contains(r.SaleItemId.Value))
                    .Select(r => new { Id = r.SaleItemId!.Value, r.Quantity }).ToListAsync())
                .GroupBy(r => r.Id).ToDictionary(g => g.Key, g => g.Sum(r => r.Quantity));
            foreach (var l in lines.Where(l => !Cancelled(l.Status)))
            {
                var w = warranties.FirstOrDefault(k => k.Name.Equals(l.Warranty!.Trim(), StringComparison.OrdinalIgnoreCase));
                var end = w == null ? null : WarrantyTerms.End(l.SaleDate, w.Duration, w.Period);
                var qty = l.Quantity - returned.GetValueOrDefault(l.Id);
                if (end == null || qty <= 0) continue;
                result.Add(new WarrantedItemDto
                {
                    Kind = "Accessory", SaleId = l.SaleId, SaleReference = l.Reference, SaleDate = l.SaleDate, CustomerName = l.CustomerName,
                    ProductId = l.ProductId, ProductName = l.ProductName, Quantity = qty,
                    Warranty = WarrantyTerms.Describe(w!.Name, w.Duration, w.Period)!,
                    StartsAt = l.SaleDate.Date, EndsAt = end.Value,
                });
            }
        }

        return result.OrderByDescending(r => r.SaleDate).ThenBy(r => r.ProductName).ToList();
    }

    private static bool Cancelled(string? status) => string.Equals((status ?? "").Trim(), "Cancelled", StringComparison.OrdinalIgnoreCase);
}
