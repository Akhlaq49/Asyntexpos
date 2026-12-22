using Microsoft.EntityFrameworkCore;
using ReactPosApi.Data;
using ReactPosApi.Controllers;
using ReactPosApi.DTOs;
using ReactPosApi.Models;

namespace ReactPosApi.Services;

public class ProductService : IProductService
{
    private readonly AppDbContext _db;
    private readonly IFileService _fileService;

    public ProductService(AppDbContext db, IFileService fileService)
    {
        _db = db;
        _fileService = fileService;
    }

    public async Task<PagedResult<ProductDto>> GetAllPagedAsync(PaginationQuery query)
    {
        var q = _db.Products.AsQueryable();

        if (!string.IsNullOrEmpty(query.Search))
        {
            var s = query.Search.ToLower();
            q = q.Where(p => p.ProductName.ToLower().Contains(s) ||
                             (p.SKU != null && p.SKU.ToLower().Contains(s)) ||
                             (p.Category != null && p.Category.ToLower().Contains(s)) ||
                             (p.Brand != null && p.Brand.ToLower().Contains(s)));
        }

        q = q.OrderByDescending(p => p.CreatedAt);

        var totalCount = await q.CountAsync();
        var entities = await q
            .Skip((query.Page - 1) * query.PageSize)
            .Take(query.PageSize)
            .Include(p => p.Images).Include(p => p.PurchasePriceInfo)
            .ToListAsync();

        var pagedItems = entities.Select(MapToDto).ToList();
        await AddUnitCountsAsync(pagedItems);
        return new PagedResult<ProductDto>
        {
            Items = pagedItems,
            TotalCount = totalCount,
            Page = query.Page,
            PageSize = query.PageSize
        };
    }

    public async Task<List<ProductDto>> GetAllAsync()
    {
        var products = await _db.Products
            .Include(p => p.Images).Include(p => p.PurchasePriceInfo)
            .OrderByDescending(p => p.CreatedAt)
            .ToListAsync();
        var list = products.Select(MapToDto).ToList();
        await AddUnitCountsAsync(list);
        return list;
    }

    public async Task<ProductDto?> GetByIdAsync(int id)
    {
        var product = await _db.Products
            .Include(p => p.Images).Include(p => p.PurchasePriceInfo)
            .FirstOrDefaultAsync(p => p.Id == id);
        if (product == null) return null;
        var dto = MapToDto(product);
        await AddUnitCountsAsync(new List<ProductDto> { dto });
        return dto;
    }

    /// <summary>Phones in stock per product (INVT_DEVC)</summary>
    private async Task AddUnitCountsAsync(List<ProductDto> products)
    {
        var ids = products.Where(p => p.IsMobileDevice).Select(p => int.Parse(p.Id)).ToList();
        if (ids.Count == 0) return;
        var counts = await _db.DeviceUnits
            .Where(u => ids.Contains(u.ProductId) && u.Status == DeviceUnitStatus.InStock)
            .GroupBy(u => u.ProductId).Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Count);
        foreach (var p in products) p.UnitsInStock = counts.GetValueOrDefault(int.Parse(p.Id));
    }

    /// <summary>The phone specs on the product form (a product that is not a phone keeps none)</summary>
    internal static void ApplySpecs(Product p, ProductFormModel f)
    {
        p.IsMobileDevice = f.IsMobileDevice;
        p.RamGb = Positive(f.RamGb);
        p.StorageGb = Positive(f.StorageGb);
        p.Chipset = Opt(f.Chipset, 150);
        p.CpuCores = Positive(f.CpuCores);
        p.OperatingSystem = Opt(f.OperatingSystem, 60);
        p.DisplaySize = Opt(f.DisplaySize, 60);
        p.DisplayResolution = Opt(f.DisplayResolution, 40);
        p.RefreshRateHz = Positive(f.RefreshRateHz);
        p.RearCamera = Opt(f.RearCamera, 100);
        p.FrontCamera = Opt(f.FrontCamera, 100);
        p.BatteryCapacityMah = Positive(f.BatteryCapacityMah);
        p.Network = Opt(f.Network, 100);
    }

    private static int? Positive(int? v) => v is > 0 ? v : null;

    /// <summary>Optional text field: blank -> NULL, trimmed and cut to the column length</summary>
    internal static string? Opt(string? v, int max) =>
        string.IsNullOrWhiteSpace(v) ? null : (v.Trim().Length > max ? v.Trim()[..max] : v.Trim());

    /// <summary>Taxes sent with the product form, amounts calculated on the price</summary>
    private static List<AppliedTaxDto> ProductTaxes(ProductFormModel form)
    {
        var sent = string.IsNullOrWhiteSpace(form.TaxesJson) ? new List<AppliedTaxDto>() : AppliedTaxes.Parse(form.TaxesJson);
        return AppliedTaxes.Calculate(sent, form.Price);
    }

    public async Task<ProductDto> CreateAsync(ProductFormModel form)
    {
        // Auto-generate defaults for fields that may be hidden via field visibility config
        var productName = string.IsNullOrWhiteSpace(form.ProductName) ? $"Product-{DateTime.UtcNow:yyyyMMddHHmmss}" : form.ProductName;
        var slug = string.IsNullOrWhiteSpace(form.Slug)
            ? productName.ToLower().Replace(" ", "-").Replace("--", "-")
            : form.Slug;
        var sku = string.IsNullOrWhiteSpace(form.Sku)
            ? "PT" + Guid.NewGuid().ToString("N")[..6].ToUpper()
            : form.Sku;

        var entity = new Product
        {
            ProductName = productName,
            Slug = slug,
            SKU = sku,
            SellingType = form.SellingType,
            Category = form.Category,
            Brand = form.Brand,
            Color = Opt(form.Color, 100),
            Model = Opt(form.Model, 150),
            Unit = form.Unit,
            BarcodeSymbology = form.BarcodeSymbology,
            ItemBarcode = form.ItemBarcode,
            Description = form.Description,
            ProductType = string.IsNullOrWhiteSpace(form.ProductType) ? "single" : form.ProductType,
            // a phone's stock is its units: they are added by Mobile Stock In, one serial / IMEI each
            Quantity = form.IsMobileDevice ? 0 : form.Quantity,
            Price = form.Price,
            TaxType = form.TaxType,
            Tax = form.TaxesJson != null ? AppliedTaxes.Summary(ProductTaxes(form)) : form.Tax,
            TaxesJson = form.TaxesJson != null ? AppliedTaxes.Serialize(ProductTaxes(form)) : null,
            DiscountType = form.DiscountType,
            DiscountValue = form.DiscountValue,
            QuantityAlert = Math.Max(0, form.QuantityAlert),   // never negative
            Warranty = form.Warranty,
            Manufacturer = form.Manufacturer,
            ManufacturedDate = form.ManufacturedDate,
            ExpiryDate = form.ExpiryDate
        };
        ApplySpecs(entity, form);

        using var transaction = await _db.Database.BeginTransactionAsync();
        try
        {
            _db.Products.Add(entity);
            await _db.SaveChangesAsync();

            // Opening stock entered with the product counts as a purchase (dashboard "Total Purchase"),
            // not an expense. The product already holds this quantity, so stock is NOT added again here.
            if (entity.Quantity > 0 && entity.Price > 0)
            {
                var openingTotal = entity.Quantity * entity.Price;
                _db.Purchases.Add(new Purchase
                {
                    SupplierName = "Opening Stock",
                    Reference = entity.SKU ?? $"OPEN-{entity.Id}",
                    Date = DateTime.UtcNow,
                    Status = "Received",
                    PaymentStatus = "Paid",
                    Total = openingTotal,
                    Paid = openingTotal,
                    Notes = $"Opening stock for {entity.ProductName}",
                    Items = new List<PurchaseItem>
                    {
                        new()
                        {
                            ProductId = entity.Id,
                            ProductName = entity.ProductName,
                            Quantity = entity.Quantity,
                            PurchasePrice = entity.Price,
                            UnitCost = entity.Price,
                            TotalCost = openingTotal
                        }
                    }
                });
                await _db.SaveChangesAsync();
            }

            if (form.Images != null && form.Images.Count > 0)
            {
                foreach (var file in form.Images)
                {
                    var path = await _fileService.SaveFileAsync(file, "products");
                    _db.ProductImages.Add(new ProductImage
                    {
                        ProductId = entity.Id,
                        ImagePath = path
                    });
                }
                await _db.SaveChangesAsync();
            }

            await PurchasePriceService.EnsureAllAsync(_db);     // its starting purchase price
            await _db.Entry(entity).Collection(e => e.Images).LoadAsync();
            await transaction.CommitAsync();
            await _db.Entry(entity).ReloadAsync();
            await _db.Entry(entity).Reference(e => e.PurchasePriceInfo).LoadAsync();
            return MapToDto(entity);
        }
        catch
        {
            await transaction.RollbackAsync();
            throw;
        }
    }

    public async Task<ProductDto?> UpdateAsync(int id, ProductFormModel form)
    {
        var entity = await _db.Products.Include(p => p.Images).Include(p => p.PurchasePriceInfo).FirstOrDefaultAsync(p => p.Id == id);
        if (entity == null) return null;

        using var transaction = await _db.Database.BeginTransactionAsync();
        try
        {
            entity.ProductName = form.ProductName ?? entity.ProductName;
            entity.Slug = form.Slug;
            entity.SKU = form.Sku;
            entity.SellingType = form.SellingType;
            entity.Category = form.Category;
            entity.Brand = form.Brand;
            entity.Color = Opt(form.Color, 100);
            entity.Model = Opt(form.Model, 150);
            entity.Unit = form.Unit;
            entity.BarcodeSymbology = form.BarcodeSymbology ?? entity.BarcodeSymbology; // no longer on the product form; keep existing value
            entity.ItemBarcode = form.ItemBarcode ?? entity.ItemBarcode;
            entity.Description = form.Description;
            entity.ProductType = form.ProductType ?? entity.ProductType;
            // a phone's stock is its units (Mobile Stock In / sales), not typed in
            if (!entity.IsMobileDevice && !form.IsMobileDevice) entity.Quantity = form.Quantity;
            entity.Price = form.Price;
            entity.TaxType = form.TaxType;
            if (form.TaxesJson != null)
            {
                var taxes = ProductTaxes(form);
                entity.TaxesJson = AppliedTaxes.Serialize(taxes);
                entity.Tax = AppliedTaxes.Summary(taxes);
            }
            else entity.Tax = form.Tax;
            entity.DiscountType = form.DiscountType;
            entity.DiscountValue = form.DiscountValue;
            entity.QuantityAlert = Math.Max(0, form.QuantityAlert);   // never negative
            entity.Warranty = form.Warranty;
            entity.Manufacturer = form.Manufacturer ?? entity.Manufacturer;
            entity.ManufacturedDate = form.ManufacturedDate ?? entity.ManufacturedDate;
            entity.ExpiryDate = form.ExpiryDate ?? entity.ExpiryDate;
            ApplySpecs(entity, form);
            entity.UpdatedAt = DateTime.UtcNow;

            if (form.Images != null && form.Images.Count > 0)
            {
                _db.ProductImages.RemoveRange(entity.Images);
                foreach (var file in form.Images)
                {
                    var path = await _fileService.SaveFileAsync(file, "products");
                    _db.ProductImages.Add(new ProductImage
                    {
                        ProductId = entity.Id,
                        ImagePath = path
                    });
                }
            }

            await _db.SaveChangesAsync();
            await PurchasePriceService.EnsureAllAsync(_db);     // a purchase price nobody entered follows the new sale price
            await _db.Entry(entity).Collection(e => e.Images).LoadAsync();
            await transaction.CommitAsync();
            await _db.Entry(entity).ReloadAsync();
            await _db.Entry(entity).Reference(e => e.PurchasePriceInfo).LoadAsync();
            return MapToDto(entity);
        }
        catch
        {
            await transaction.RollbackAsync();
            throw;
        }
    }

    public async Task<(bool success, string? error)> DeleteAsync(int id)
    {
        var entity = await _db.Products.FindAsync(id);
        if (entity == null) return (false, null);

        _db.Products.Remove(entity);
        await _db.SaveChangesAsync();
        return (true, null);
    }

    private static ProductDto MapToDto(Product p) => new()
    {
        Id = p.Id.ToString(),
        ProductName = p.ProductName,
        Slug = p.Slug ?? "",
        Sku = p.SKU ?? "",
        SellingType = p.SellingType ?? "",
        Category = p.Category ?? "",
        Brand = p.Brand ?? "",
        Color = p.Color ?? "",
        Model = p.Model ?? "",
        Unit = p.Unit ?? "",
        BarcodeSymbology = p.BarcodeSymbology ?? "",
        ItemBarcode = p.ItemBarcode ?? "",
        Description = p.Description ?? "",
        ProductType = p.ProductType,
        Quantity = p.Quantity,
        Price = p.Price,
        PurchasePrice = p.PurchasePriceInfo?.PurchasePrice ?? PurchasePriceService.StartingPrice(p.Price),
        TaxType = p.TaxType ?? "",
        Tax = p.Tax ?? "",
        Taxes = AppliedTaxes.Parse(p.TaxesJson),
        DiscountType = p.DiscountType ?? "",
        DiscountValue = p.DiscountValue,
        QuantityAlert = p.QuantityAlert,
        Warranty = p.Warranty ?? "",
        Manufacturer = p.Manufacturer ?? "",
        ManufacturedDate = p.ManufacturedDate ?? "",
        ExpiryDate = p.ExpiryDate ?? "",
        Images = p.Images.Select(i => i.ImagePath).ToArray(),
        IsMobileDevice = p.IsMobileDevice,
        RamGb = p.RamGb,
        StorageGb = p.StorageGb,
        Chipset = p.Chipset ?? "",
        CpuCores = p.CpuCores,
        OperatingSystem = p.OperatingSystem ?? "",
        DisplaySize = p.DisplaySize ?? "",
        DisplayResolution = p.DisplayResolution ?? "",
        RefreshRateHz = p.RefreshRateHz,
        RearCamera = p.RearCamera ?? "",
        FrontCamera = p.FrontCamera ?? "",
        BatteryCapacityMah = p.BatteryCapacityMah,
        Network = p.Network ?? "",
        CreatedAt = p.CreatedAt.ToString("yyyy-MM-ddTHH:mm:ss"),
        UpdatedAt = p.UpdatedAt.ToString("yyyy-MM-ddTHH:mm:ss")
    };
}
