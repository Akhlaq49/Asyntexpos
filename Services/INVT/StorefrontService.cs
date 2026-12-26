using Microsoft.EntityFrameworkCore;
using ReactPosApi.Data;
using ReactPosApi.DTOs;
using ReactPosApi.Models;

namespace ReactPosApi.Services;

public interface IStorefrontService
{
    Task<List<StorefrontItemDto>> GetItemsAsync();
    Task<StorefrontItemDto?> GetItemAsync(int id);
}

/// <summary>
/// The public website's inventory (api/storefront): the products the shop picked on Inventory > Website Products
/// (ShowOnWebsite) that are in stock, read straight from the POS, so they leave the website when they are sold.
/// The price is left out when ShowPriceOnWebsite is off, or when the product has none.
/// The website sells iPhones and accessories only: other phones are never listed (Sellable). Phones count
/// their units in stock; other items their quantity. The shop is the tenant Storefront:TenantId (set by Program.cs), so
/// the website never chooses whose stock it sees.
/// </summary>
public class StorefrontService : IStorefrontService
{
    private readonly AppDbContext _db;
    public StorefrontService(AppDbContext db) => _db = db;

    public async Task<List<StorefrontItemDto>> GetItemsAsync()
    {
        if (_db.CurrentTenantId <= 0) return new();
        var products = await _db.Products.AsNoTracking()
            .Include(p => p.Images)
            .Where(p => p.ShowOnWebsite && (p.IsMobileDevice || p.Quantity > 0))
            .OrderByDescending(p => p.CreatedAt)
            .ToListAsync();
        var units = await UnitsAsync(products.Where(p => p.IsMobileDevice).Select(p => p.Id).ToList());
        return products.Where(Sellable).Select(p => Map(p, units)).Where(i => i.InStock > 0).ToList();
    }

    public async Task<StorefrontItemDto?> GetItemAsync(int id)
    {
        if (_db.CurrentTenantId <= 0) return null;
        var p = await _db.Products.AsNoTracking().Include(x => x.Images).FirstOrDefaultAsync(x => x.Id == id && x.ShowOnWebsite);
        if (p == null || !Sellable(p)) return null;
        var item = Map(p, p.IsMobileDevice ? await UnitsAsync(new List<int> { p.Id }) : new());
        return item.InStock > 0 ? item : null;
    }

    private async Task<Dictionary<int, List<DeviceUnit>>> UnitsAsync(List<int> productIds)
    {
        if (productIds.Count == 0) return new();
        var units = await _db.DeviceUnits.AsNoTracking()
            .Where(u => productIds.Contains(u.ProductId) && u.Status == DeviceUnitStatus.InStock)
            .OrderBy(u => u.ReceivedAt)
            .ToListAsync();
        return units.GroupBy(u => u.ProductId).ToDictionary(g => g.Key, g => g.ToList());
    }

    private static StorefrontItemDto Map(Product p, Dictionary<int, List<DeviceUnit>> units)
    {
        var mine = p.IsMobileDevice && units.TryGetValue(p.Id, out var u) ? u : new List<DeviceUnit>();
        return new StorefrontItemDto
        {
            Id = p.Id,
            Name = p.ProductName,
            Slug = p.Slug,
            Brand = Blank(p.Brand),
            Model = Blank(p.Model),
            Category = Blank(p.Category),
            Description = Blank(p.Description),
            Price = p.ShowPriceOnWebsite && p.Price > 0 ? p.Price : null,
            InStock = p.IsMobileDevice ? mine.Count : p.Quantity,
            Images = p.Images.OrderBy(i => i.Id).Select(i => i.ImagePath).ToList(),
            Warranty = Blank(p.Warranty),
            AddedAt = p.CreatedAt,
            IsPhone = p.IsMobileDevice,
            RamGb = p.RamGb,
            StorageGb = p.StorageGb,
            Chipset = Blank(p.Chipset),
            CpuCores = p.CpuCores,
            OperatingSystem = Blank(p.OperatingSystem),
            DisplaySize = Blank(p.DisplaySize),
            DisplayResolution = Blank(p.DisplayResolution),
            RefreshRateHz = p.RefreshRateHz,
            RearCamera = Blank(p.RearCamera),
            FrontCamera = Blank(p.FrontCamera),
            BatteryCapacityMah = p.BatteryCapacityMah,
            Network = Blank(p.Network),
            Conditions = mine.GroupBy(x => x.Condition).OrderByDescending(g => g.Count()).Select(g => g.Key).ToList(),
            Colors = (p.IsMobileDevice ? mine.Select(x => Blank(x.Color)) : new[] { Blank(p.Color) })
                .OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
            Units = mine.Select(x => new StorefrontUnitDto
            {
                Id = x.Id,
                Condition = x.Condition,
                Color = Blank(x.Color),
                BatteryHealthPercent = x.BatteryHealthPercent,
                OsVersion = Blank(x.OsVersion),
                PtaStatus = Blank(x.PtaStatus),
            }).ToList(),
        };
    }

    /// <summary>What the website may list: an iPhone, or anything that is not a phone (accessories)</summary>
    public static bool Sellable(Product p) => !p.IsMobileDevice
        || (p.Brand ?? "").Contains("apple", StringComparison.OrdinalIgnoreCase)
        || $"{p.ProductName} {p.Model}".Contains("iphone", StringComparison.OrdinalIgnoreCase);

    private static string? Blank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
