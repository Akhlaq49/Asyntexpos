using Microsoft.EntityFrameworkCore;
using ReactPosApi.Data;
using ReactPosApi.DTOs;
using ReactPosApi.Models;

namespace ReactPosApi.Services;

public interface IWebsiteProductService
{
    Task<List<WebsiteProductDto>> GetAllAsync();
    Task<int> UpdateAsync(UpdateWebsiteProductsDto dto);
}

/// <summary>
/// Inventory > Website Products: the shop picks which of its products the public website lists (Product.ShowOnWebsite)
/// and whether it shows their price (Product.ShowPriceOnWebsite). The website itself reads them through StorefrontService.
/// </summary>
public class WebsiteProductService : IWebsiteProductService
{
    private readonly AppDbContext _db;
    public WebsiteProductService(AppDbContext db) => _db = db;

    public async Task<List<WebsiteProductDto>> GetAllAsync()
    {
        var products = await _db.Products.AsNoTracking()
            .Include(p => p.Images)
            .OrderByDescending(p => p.ShowOnWebsite).ThenByDescending(p => p.CreatedAt)
            .ToListAsync();
        var phoneIds = products.Where(p => p.IsMobileDevice).Select(p => p.Id).ToList();
        var units = phoneIds.Count == 0 ? new Dictionary<int, int>() : await _db.DeviceUnits.AsNoTracking()
            .Where(u => phoneIds.Contains(u.ProductId) && u.Status == DeviceUnitStatus.InStock)
            .GroupBy(u => u.ProductId)
            .Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Count);
        return products.Select(p => new WebsiteProductDto
        {
            Id = p.Id,
            Name = p.ProductName,
            Sku = p.SKU,
            Brand = p.Brand,
            Category = p.Category,
            IsPhone = p.IsMobileDevice,
            Price = p.Price,
            InStock = p.IsMobileDevice ? units.GetValueOrDefault(p.Id) : p.Quantity,
            Image = p.Images.OrderBy(i => i.Id).Select(i => i.ImagePath).FirstOrDefault(),
            ShowOnWebsite = p.ShowOnWebsite,
            ShowPrice = p.ShowPriceOnWebsite,
            Sellable = StorefrontService.Sellable(p),
        }).ToList();
    }

    public async Task<int> UpdateAsync(UpdateWebsiteProductsDto dto)
    {
        var ids = dto.ProductIds.Distinct().ToList();
        if (ids.Count == 0) throw new BusinessRuleException("Choose at least one product.");
        if (dto.ShowOnWebsite == null && dto.ShowPrice == null) throw new BusinessRuleException("Nothing to change.");
        var products = await _db.Products.Where(p => ids.Contains(p.Id)).ToListAsync();
        if (products.Count != ids.Count) throw new BusinessRuleException("A product was not found. Reload the page and try again.");
        foreach (var p in products)
        {
            if (dto.ShowOnWebsite is bool show) p.ShowOnWebsite = show;
            if (dto.ShowPrice is bool price) p.ShowPriceOnWebsite = price;
            p.UpdatedAt = DateTime.UtcNow;
        }
        await _db.SaveChangesAsync();
        return products.Count;
    }
}
