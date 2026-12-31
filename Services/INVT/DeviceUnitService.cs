using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using ReactPosApi.Controllers;
using ReactPosApi.Data;
using ReactPosApi.DTOs;
using ReactPosApi.Models;

namespace ReactPosApi.Services;

public interface IDeviceUnitService
{
    Task<MobileStockReceiptDto> ReceiveAsync(ReceiveMobileStockDto dto, string? receivedBy);
    Task<List<DeviceUnitDto>> ListAsync(string? status, string? search, int? productId);
    Task<DeviceUnitDto?> FindAsync(string? serial, string? imei);
    Task<MobileProductMatchDto?> MatchAsync(string? brand, string? model, int? ramGb, int? storageGb);
    Task<DeviceUnitDto> RemoveFromStockAsync(int id, string? reason, string? removedBy);
}

/// <summary>
/// Mobile Stock In (replaces purchase orders): a phone that arrives is connected to the computer over USB, the POS reads
/// its details in the browser over USB (WebUSB), and this adds it to stock as one unit (INVT_DEVC) with its serial /
/// IMEI. All phones received together are one Received purchase from the supplier, so supplier payments, purchase
/// prices and the ledger work as for any purchase. Sales take units in the order they arrived (or the serials chosen).
/// </summary>
public class DeviceUnitService : IDeviceUnitService
{
    /// <summary>A phone gets no category unless one is chosen: the shop has no "Mobile Phones" category</summary>
    public const string? DefaultCategory = null;
    public const string ReferencePrefix = "MSI-";

    private static readonly Regex ImeiPattern = new(@"^\d{14,16}$", RegexOptions.Compiled);

    private readonly AppDbContext _db;
    /// <summary>The POS frontend's address: iPhone pictures are there (ProductCatalog:ImageBaseUrl)</summary>
    private readonly string? _imageBaseUrl;
    public DeviceUnitService(AppDbContext db, IConfiguration? config = null)
    {
        _db = db;
        _imageBaseUrl = config?["ProductCatalog:ImageBaseUrl"];
    }

    // ─────────────── receive ───────────────

    public async Task<MobileStockReceiptDto> ReceiveAsync(ReceiveMobileStockDto dto, string? receivedBy)
    {
        var supplier = await SupplierNameAsync(dto);
        if (dto.Units.Count == 0) throw new BusinessRuleException("Connect a phone and add it to the list first.");
        if (dto.Units.Count > 200) throw new BusinessRuleException("Receive at most 200 phones at a time.");
        var paid = Math.Round(dto.Paid, 2);
        if (paid < 0) throw new BusinessRuleException("The amount paid can't be negative.");
        var date = dto.Date ?? DateTime.UtcNow;

        var units = dto.Units.Select((u, i) => Clean(u, i + 1)).ToList();
        await CheckNotInStockAsync(units);
        var warranties = await WarrantiesOfAsync(dto.Units, units);

        using var transaction = _db.Database.CurrentTransaction == null ? await _db.Database.BeginTransactionAsync() : null;

        // the product of each phone: chosen, matched on Brand + Model + RAM + Storage, or new
        var created = new List<string>();
        var products = new List<Product>();
        foreach (var u in units)
        {
            var product = await ProductForAsync(u, products);
            if (product.Id == 0 && !products.Contains(product)) created.Add(product.ProductName);
            if (!products.Contains(product)) products.Add(product);
            if (u.SalePrice is > 0) product.Price = Math.Round(u.SalePrice.Value, 2);
            product.Quantity += 1;
            product.UpdatedAt = DateTime.UtcNow;
            u.Product = product;
        }
        await EnsureLookupsAsync(products);
        await _db.SaveChangesAsync();
        // an iPhone whose product has no picture gets the photo of its model in its colour (Services/INVT/PhoneImageCatalog.cs)
        if (await PhoneImageCatalog.AttachAsync(_db, units.Select(u => (u.Product!, u.Color)), _imageBaseUrl) > 0) await _db.SaveChangesAsync();

        var total = Math.Round(units.Sum(u => u.Cost), 2);
        var purchase = new Purchase
        {
            SupplierName = supplier,
            SupplierRef = Cut(dto.SupplierRef, 50),
            Reference = await NextReferenceAsync(),
            Date = date,
            Status = "Received",
            Total = total,
            Paid = paid,
            PaymentStatus = PurchasePaymentRules.Status(paid, total),
            Notes = Cut(dto.Notes, 500) ?? $"Mobile Stock In: {units.Count} phone(s)",
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow,
            Items = units.Select(u => new PurchaseItem
            {
                ProductId = u.Product!.Id,
                ProductName = Cut(u.Product.ProductName, 100)!,
                Quantity = 1,
                PurchasePrice = u.Cost,
                UnitCost = u.Cost,
                TotalCost = u.Cost,
                CreatedAt = DateTime.UtcNow,
            }).ToList(),
        };
        _db.Purchases.Add(purchase);
        await _db.SaveChangesAsync();

        if (paid > 0)
            _db.PurchasePayments.Add(new PurchasePayment
            {
                PurchaseId = purchase.Id, Type = PurchasePaymentType.Payment, Amount = paid,
                Method = PaymentMethod(dto.PaymentMethod), Reference = $"{purchase.Reference}-P1", Date = date,
                Notes = "Paid when the phones were received", CreatedBy = Cut(receivedBy, 150), CreatedAt = DateTime.UtcNow,
            });

        var lines = purchase.Items!.ToList();   // one line per phone, in the same order
        var entities = units.Select((u, i) => new DeviceUnit
        {
            PurchaseItemId = lines[i].Id,
            ProductId = u.Product!.Id,
            SerialNumber = u.Serial,
            Imei = u.Imei,
            Imei2 = u.Imei2,
            Color = u.Color,
            Condition = u.Condition,
            Status = DeviceUnitStatus.InStock,
            PurchaseCost = u.Cost,
            SupplierName = supplier,
            PurchaseId = purchase.Id,
            BatteryHealthPercent = u.Source.BatteryHealthPercent is >= 0 and <= 200 ? Math.Round(u.Source.BatteryHealthPercent.Value, MidpointRounding.AwayFromZero) : null,
            BatteryCycleCount = u.Source.BatteryCycleCount is >= 0 ? u.Source.BatteryCycleCount : null,
            OsVersion = Cut(u.Source.OsVersion, 60),
            BuildNumber = Cut(u.Source.BuildNumber, 150),
            SecurityPatch = Cut(u.Source.SecurityPatch, 20),
            PtaStatus = u.PtaStatus,
            WarrantyName = warranties[i]?.Name,
            WarrantyDuration = warranties[i]?.Duration,
            WarrantyPeriod = warranties[i]?.Period,
            UsbDeviceId = Cut(u.Source.UsbDeviceId, 128),
            SpecsJson = u.Source.SpecsJson is { Length: > 0 and <= 200_000 } ? u.Source.SpecsJson : null,
            Notes = Cut(u.Source.Notes, 500),
            ReceivedAt = date,
            CreatedBy = Cut(receivedBy, 150),
            CreatedAt = DateTime.UtcNow,
        }).ToList();
        _db.DeviceUnits.AddRange(entities);
        await _db.SaveChangesAsync();

        await PurchasePriceService.EnsureAllAsync(_db);   // the purchase price follows the latest received purchase
        if (transaction != null) await transaction.CommitAsync();

        var saved = await ListQuery().Where(x => x.Unit.PurchaseId == purchase.Id).ToListAsync();
        return new MobileStockReceiptDto
        {
            PurchaseId = purchase.Id,
            Reference = purchase.Reference,
            SupplierName = supplier,
            Total = total,
            Paid = paid,
            PaymentStatus = purchase.PaymentStatus,
            ProductsCreated = created,
            Units = saved.Select(ToDto).ToList(),
        };
    }

    /// <summary>
    /// The warranty chosen for each phone (by name, from the Warranties page), or null for none. An unknown name, or a
    /// warranty without a length, is refused so a phone is never sold with a warranty that can't be worked out.
    /// </summary>
    private async Task<List<Warranty?>> WarrantiesOfAsync(List<ReceiveMobileUnitDto> sent, List<Incoming> units)
    {
        var names = sent.Select(u => Cut(u.Warranty, 200)).ToList();
        var wanted = names.Where(n => n != null).Distinct().ToList();
        var known = wanted.Count == 0 ? new List<Warranty>() : await _db.Warranties.ToListAsync();   // a short list; names match in any case
        return names.Select((n, i) =>
        {
            if (n == null) return null;
            var w = known.FirstOrDefault(k => k.Name.Equals(n, StringComparison.OrdinalIgnoreCase))
                ?? throw new BusinessRuleException($"{units[i].Label}: the warranty \"{n}\" is not on the Warranties page.");
            if (w.Duration <= 0 || WarrantyTerms.End(DateTime.Today, w.Duration, w.Period) == null)
                throw new BusinessRuleException($"{units[i].Label}: the warranty \"{w.Name}\" has no length; set it on the Warranties page.");
            return w;
        }).ToList();
    }

    /// <summary>A unit being received, checked and trimmed</summary>
    private sealed class Incoming
    {
        public required ReceiveMobileUnitDto Source { get; init; }
        public required MobileSpecsDto Specs { get; init; }
        public string? Serial { get; init; }
        public string? Imei { get; init; }
        public string? Imei2 { get; init; }
        public string? Color { get; init; }
        public required string Condition { get; init; }
        public string? PtaStatus { get; init; }
        public decimal Cost { get; init; }
        public decimal? SalePrice { get; init; }
        public required string Label { get; init; }
        public Product? Product { get; set; }
    }

    private static Incoming Clean(ReceiveMobileUnitDto u, int index)
    {
        var serial = Cut(u.SerialNumber, 100);
        var imei = Digits(u.Imei);
        var imei2 = Digits(u.Imei2);
        var label = $"Phone {index}" + (serial ?? imei) switch { null => "", var id => $" ({id})" };
        if (serial == null && imei == null) throw new BusinessRuleException($"{label}: the serial number or IMEI is needed (read it from the phone, or type it from the box).");
        if (imei != null && !ImeiPattern.IsMatch(imei)) throw new BusinessRuleException($"{label}: an IMEI is 15 digits.");
        if (imei2 != null && !ImeiPattern.IsMatch(imei2)) throw new BusinessRuleException($"{label}: the second IMEI is 15 digits.");
        if (u.PurchasePrice < 0) throw new BusinessRuleException($"{label}: the purchase price can't be negative.");
        if (u.SalePrice < 0) throw new BusinessRuleException($"{label}: the sale price can't be negative.");
        var condition = DeviceUnitCondition.All.FirstOrDefault(c => c.Equals((u.Condition ?? "").Trim(), StringComparison.OrdinalIgnoreCase))
            ?? (string.IsNullOrWhiteSpace(u.Condition) ? DeviceUnitCondition.New : throw new BusinessRuleException($"{label}: condition must be New, Used or Refurbished."));
        var specs = u.Specs ?? new MobileSpecsDto();
        if (u.ProductId == null && Cut(specs.Model, 150) == null && Cut(specs.ProductName, 300) == null)
            throw new BusinessRuleException($"{label}: choose the product, or give its model.");
        var pta = PtaStatus(u.PtaStatus)
            ?? (string.IsNullOrWhiteSpace(u.PtaStatus) ? null : throw new BusinessRuleException($"{label}: the PTA status must be PTA, Non-PTA or JV."));
        if (pta == null && IsIphone(specs)) throw new BusinessRuleException($"{label}: choose whether this iPhone is PTA, Non-PTA or JV.");
        // the colour picks the iPhone's photo (POS and website): without it the phone has no picture
        if (Cut(u.Color, 100) == null && IsIphone(specs)) throw new BusinessRuleException($"{label}: choose the colour of this iPhone (its photo is picked by colour).");
        return new Incoming
        {
            Source = u, Specs = specs, Serial = serial, Imei = imei, Imei2 = imei2, Color = Cut(u.Color, 100),
            Condition = condition, PtaStatus = pta, Cost = Math.Round(u.PurchasePrice, 2), SalePrice = u.SalePrice, Label = label,
        };
    }

    /// <summary>"PTA", "Non-PTA" or "JV" as written ("non pta", "NonPTA", "jv" ...), or null</summary>
    public static string? PtaStatus(string? value)
    {
        var v = new string((value ?? "").Where(char.IsLetter).ToArray()).ToUpperInvariant();
        return v switch { "PTA" or "PTAAPPROVED" => DeviceUnitPta.Pta, "NONPTA" => DeviceUnitPta.NonPta, "JV" => DeviceUnitPta.Jv, _ => null };
    }

    /// <summary>The phone being received is an iPhone (Apple brand, or an iPhone model or name)</summary>
    public static bool IsIphone(MobileSpecsDto s) =>
        $"{s.Brand} {s.Manufacturer}".Contains("apple", StringComparison.OrdinalIgnoreCase)
        || $"{s.Model} {s.ProductName}".Contains("iphone", StringComparison.OrdinalIgnoreCase);

    /// <summary>The same phone can't be in the list twice, nor be received while it is still in stock</summary>
    private async Task CheckNotInStockAsync(List<Incoming> units)
    {
        var ids = units.SelectMany(u => new[] { u.Serial, u.Imei, u.Imei2 }).Where(x => x != null).Select(x => x!.ToUpperInvariant()).ToList();
        var twice = ids.GroupBy(x => x).FirstOrDefault(g => g.Count() > 1)?.Key;
        if (twice != null) throw new BusinessRuleException($"{twice} is in the list more than once.");

        var serials = units.Where(u => u.Serial != null).Select(u => u.Serial!).ToList();
        var imeis = units.SelectMany(u => new[] { u.Imei, u.Imei2 }).Where(x => x != null).Select(x => x!).ToList();
        var inStock = await _db.DeviceUnits.Include(d => d.Product)
            .Where(d => d.Status == DeviceUnitStatus.InStock
                        && ((d.SerialNumber != null && serials.Contains(d.SerialNumber))
                            || (d.Imei != null && imeis.Contains(d.Imei))
                            || (d.Imei2 != null && imeis.Contains(d.Imei2))))
            .FirstOrDefaultAsync();
        if (inStock != null)
            throw new BusinessRuleException($"{inStock.Imei ?? inStock.SerialNumber} is already in stock ({inStock.Product?.ProductName}). A phone can only be received again after it is sold or returned.");
    }

    private async Task<Product> ProductForAsync(Incoming u, List<Product> pending)
    {
        var s = u.Specs;
        if (u.Source.ProductId is int id)
        {
            var chosen = pending.FirstOrDefault(p => p.Id == id) ?? await _db.Products.FirstOrDefaultAsync(p => p.Id == id)
                ?? throw new BusinessRuleException($"{u.Label}: the chosen product no longer exists.");
            if (!chosen.IsMobileDevice)
            {
                // a product becomes a phone product when its first phone arrives: its old count has no serials
                chosen.IsMobileDevice = true;
            }
            FillMissingSpecs(chosen, s);
            return chosen;
        }

        var brand = Cut(s.Brand ?? s.Manufacturer, 200);
        var model = Cut(s.Model, 150);
        // an iPhone does not share its RAM and it is not asked: the same model and storage is the same product
        var iphone = IsIphone(s);
        var ram = iphone ? null : Positive(s.RamGb);
        var storage = Positive(s.StorageGb);
        bool Same(Product p) => p.IsMobileDevice
            && string.Equals(p.Brand ?? "", BrandValue(brand), StringComparison.OrdinalIgnoreCase)
            && string.Equals(p.Model ?? "", model ?? "", StringComparison.OrdinalIgnoreCase)
            && (iphone || p.RamGb == ram) && p.StorageGb == storage;

        var match = pending.FirstOrDefault(Same);
        if (match == null && model != null)
        {
            var candidates = await _db.Products.Where(p => p.IsMobileDevice && p.Model == model && (iphone || p.RamGb == ram) && p.StorageGb == storage).ToListAsync();
            match = candidates.OrderBy(p => p.Id).FirstOrDefault(Same);
        }
        if (match != null)
        {
            FillMissingSpecs(match, s);
            return match;
        }

        var name = Cut(s.ProductName, 300) ?? DefaultName(brand, model, ram, storage);
        var product = new Product
        {
            ProductName = name,
            Slug = Regex.Replace(name.ToLowerInvariant(), "[^a-z0-9]+", "-").Trim('-'),
            SKU = "PT" + Guid.NewGuid().ToString("N")[..6].ToUpperInvariant(),
            SellingType = "pos",
            Category = Cut(s.Category, 200) ?? DefaultCategory,
            Brand = BrandValue(brand),
            Model = model,
            Description = s.Description,
            ProductType = "single",
            Manufacturer = Cut(s.Manufacturer, 200),
            IsMobileDevice = true,
            Quantity = 0,
            Price = 0,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow,
        };
        FillMissingSpecs(product, s);
        _db.Products.Add(product);
        return product;
    }

    /// <summary>"vivo V2310 8GB/256GB"</summary>
    public static string DefaultName(string? brand, string? model, int? ramGb, int? storageGb)
    {
        var name = string.Join(" ", new[] { brand, model }.Where(x => !string.IsNullOrWhiteSpace(x)));
        if (ramGb != null && storageGb != null) name += $" {ramGb}GB/{storageGb}GB";
        else if (storageGb != null) name += $" {storageGb}GB";
        return string.IsNullOrWhiteSpace(name) ? $"Phone-{DateTime.UtcNow:yyyyMMddHHmmss}" : name.Trim();
    }

    /// <summary>Specs the product doesn't have yet are taken from the phone (what people typed is kept)</summary>
    private static void FillMissingSpecs(Product p, MobileSpecsDto s)
    {
        if (!IsIphone(s)) p.RamGb ??= Positive(s.RamGb);   // an iPhone's RAM is not asked
        p.StorageGb ??= Positive(s.StorageGb);
        p.Chipset ??= Cut(s.Chipset, 150);
        p.CpuCores ??= Positive(s.CpuCores);
        p.OperatingSystem ??= Cut(s.OperatingSystem, 60);
        p.DisplaySize ??= Cut(s.DisplaySize, 60);
        p.DisplayResolution ??= Cut(s.DisplayResolution, 40);
        p.RefreshRateHz ??= Positive(s.RefreshRateHz);
        p.RearCamera ??= Cut(s.RearCamera, 100);
        p.FrontCamera ??= Cut(s.FrontCamera, 100);
        p.BatteryCapacityMah ??= Positive(s.BatteryCapacityMah);
        p.Network ??= Cut(s.Network, 100);
        if (string.IsNullOrWhiteSpace(p.Brand)) p.Brand = BrandValue(Cut(s.Brand ?? s.Manufacturer, 200));
        if (string.IsNullOrWhiteSpace(p.Model)) p.Model = Cut(s.Model, 150);
        if (string.IsNullOrWhiteSpace(p.Manufacturer)) p.Manufacturer = Cut(s.Manufacturer, 200);
    }

    /// <summary>New products' brand and category appear in the Brands / Category lists too</summary>
    private async Task EnsureLookupsAsync(List<Product> products)
    {
        foreach (var brand in products.Select(p => p.Brand).Where(b => !string.IsNullOrWhiteSpace(b)).Distinct(StringComparer.OrdinalIgnoreCase))
            if (!await _db.Brands.AnyAsync(b => b.Value == brand))
                _db.Brands.Add(new Brand { Value = brand!, Label = BrandLabel(brand!, products), Status = "active", CreatedAt = DateTime.UtcNow });
        foreach (var category in products.Select(p => p.Category).Where(c => !string.IsNullOrWhiteSpace(c)).Distinct(StringComparer.OrdinalIgnoreCase))
            if (!await _db.Categories.AnyAsync(c => c.Name == category))
                _db.Categories.Add(new Category { Name = category!, Slug = category!.ToLowerInvariant().Replace(" ", "-"), Status = "active", CreatedOn = DateTime.UtcNow });
    }

    private static string BrandLabel(string value, List<Product> products) =>
        value.Length == 0 ? value : char.ToUpperInvariant(value[0]) + value[1..].Replace('-', ' ');

    /// <summary>Brands are stored as their value (Inventory > Brands: lower case, "-" for spaces)</summary>
    private static string? BrandValue(string? brand) => string.IsNullOrWhiteSpace(brand) ? null : brand.Trim().ToLowerInvariant().Replace(" ", "-");

    private Task<string> SupplierNameAsync(ReceiveMobileStockDto dto) =>
        SupplierNameAsync(_db, dto.SupplierId, dto.SupplierName, "Select the supplier the phones came from.");

    /// <summary>The supplier of a stock-in: the chosen supplier (Peoples > Suppliers) or the name typed. Also used by AccessoryStockService.</summary>
    internal static async Task<string> SupplierNameAsync(AppDbContext db, int? supplierId, string? supplierName, string missing)
    {
        var name = (supplierName ?? "").Trim();
        if (supplierId.HasValue)
        {
            var party = await db.Parties.FirstOrDefaultAsync(p => p.Id == supplierId.Value && p.Role == "Supplier")
                ?? throw new BusinessRuleException("The selected supplier no longer exists.");
            name = party.FullName.Trim();
        }
        if (name == "") throw new BusinessRuleException(missing);
        if (TransactionsController.InternalSuppliers.Contains(name)) throw new BusinessRuleException($"\"{name}\" can't be used as a supplier.");
        return Cut(name, 100)!;
    }

    private Task<string> NextReferenceAsync() => NextReferenceAsync(_db, ReferencePrefix);

    /// <summary>The next purchase reference with this prefix: MSI-0001, MSI-0002 ... (ASI- for accessories)</summary>
    internal static async Task<string> NextReferenceAsync(AppDbContext db, string prefix)
    {
        var refs = await db.Purchases.IgnoreQueryFilters().Where(p => p.Reference.StartsWith(prefix)).Select(p => p.Reference).ToListAsync();
        var max = refs.Select(r => int.TryParse(r[prefix.Length..], out var n) ? n : 0).DefaultIfEmpty(0).Max();
        return $"{prefix}{max + 1:D4}";
    }

    // ─────────────── list / lookup ───────────────

    private sealed class Row
    {
        public DeviceUnit Unit { get; init; } = null!;
        public Product? Product { get; init; }
        public string? PurchaseRef { get; init; }
        public string? SaleRef { get; init; }
    }

    private IQueryable<Row> ListQuery() =>
        from u in _db.DeviceUnits
        join p in _db.Products on u.ProductId equals p.Id into pj
        from p in pj.DefaultIfEmpty()
        join pu in _db.Purchases on u.PurchaseId equals pu.Id into puj
        from pu in puj.DefaultIfEmpty()
        join s in _db.Sales on u.SaleId equals s.Id into sj
        from s in sj.DefaultIfEmpty()
        select new Row { Unit = u, Product = p, PurchaseRef = pu != null ? pu.Reference : null, SaleRef = s != null ? s.Reference : null };

    public async Task<List<DeviceUnitDto>> ListAsync(string? status, string? search, int? productId)
    {
        var q = ListQuery();
        if (!string.IsNullOrWhiteSpace(status)) q = q.Where(r => r.Unit.Status == status.Trim());
        if (productId.HasValue) q = q.Where(r => r.Unit.ProductId == productId.Value);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var s = search.Trim().ToLower();
            q = q.Where(r => (r.Unit.SerialNumber != null && r.Unit.SerialNumber.ToLower().Contains(s))
                             || (r.Unit.Imei != null && r.Unit.Imei.Contains(s))
                             || (r.Unit.Imei2 != null && r.Unit.Imei2.Contains(s))
                             || (r.Product != null && r.Product.ProductName.ToLower().Contains(s))
                             || (r.Unit.SupplierName != null && r.Unit.SupplierName.ToLower().Contains(s)));
        }
        var rows = await q.OrderByDescending(r => r.Unit.ReceivedAt).ThenByDescending(r => r.Unit.Id).Take(2000).ToListAsync();
        return rows.Select(ToDto).ToList();
    }

    public async Task<DeviceUnitDto?> FindAsync(string? serial, string? imei)
    {
        var sn = Cut(serial, 100);
        var im = Digits(imei);
        if (sn == null && im == null) return null;
        var row = await ListQuery()
            .Where(r => (sn != null && r.Unit.SerialNumber == sn) || (im != null && (r.Unit.Imei == im || r.Unit.Imei2 == im)))
            .OrderByDescending(r => r.Unit.Status == DeviceUnitStatus.InStock).ThenByDescending(r => r.Unit.Id)
            .FirstOrDefaultAsync();
        return row == null ? null : ToDto(row);
    }

    public async Task<MobileProductMatchDto?> MatchAsync(string? brand, string? model, int? ramGb, int? storageGb)
    {
        var m = Cut(model, 150);
        if (m == null) return null;
        var b = BrandValue(brand) ?? "";
        // an iPhone: its RAM is not asked, so the same model and storage is the same product
        var iphone = IsIphone(new MobileSpecsDto { Brand = brand, Model = m });
        var ram = iphone ? null : Positive(ramGb);
        var storage = Positive(storageGb);
        var candidates = await _db.Products.Include(p => p.PurchasePriceInfo)
            .Where(p => p.IsMobileDevice && p.Model == m && (iphone || p.RamGb == ram) && p.StorageGb == storage).ToListAsync();
        var product = candidates.OrderBy(p => p.Id).FirstOrDefault(p => string.Equals(p.Brand ?? "", b, StringComparison.OrdinalIgnoreCase));
        if (product == null) return null;
        return new MobileProductMatchDto
        {
            ProductId = product.Id,
            ProductName = product.ProductName,
            Sku = product.SKU,
            Price = product.Price,
            PurchasePrice = product.PurchasePriceInfo?.PurchasePrice ?? PurchasePriceService.StartingPrice(product.Price),
            Quantity = product.Quantity,
            UnitsInStock = await _db.DeviceUnits.CountAsync(u => u.ProductId == product.Id && u.Status == DeviceUnitStatus.InStock),
        };
    }

    private static DeviceUnitDto ToDto(Row r) => new()
    {
        Id = r.Unit.Id,
        ProductId = r.Unit.ProductId,
        ProductName = r.Product?.ProductName ?? "",
        Brand = r.Product?.Brand,
        Model = r.Product?.Model,
        RamGb = r.Product?.RamGb,
        StorageGb = r.Product?.StorageGb,
        SerialNumber = r.Unit.SerialNumber,
        Imei = r.Unit.Imei,
        Imei2 = r.Unit.Imei2,
        Color = r.Unit.Color,
        Condition = r.Unit.Condition,
        Status = r.Unit.Status,
        PurchaseCost = r.Unit.PurchaseCost,
        SalePrice = r.Product?.Price ?? 0,
        SupplierName = r.Unit.SupplierName,
        PurchaseId = r.Unit.PurchaseId,
        PurchaseReference = r.PurchaseRef,
        SaleId = r.Unit.SaleId,
        SaleReference = r.SaleRef,
        SoldAt = r.Unit.SoldAt,
        RemovedAt = r.Unit.RemovedAt,
        RemovedReason = r.Unit.RemovedReason,
        RemovedBy = r.Unit.RemovedBy,
        BatteryHealthPercent = r.Unit.BatteryHealthPercent,
        BatteryCycleCount = r.Unit.BatteryCycleCount,
        OsVersion = r.Unit.OsVersion,
        BuildNumber = r.Unit.BuildNumber,
        SecurityPatch = r.Unit.SecurityPatch,
        PtaStatus = r.Unit.PtaStatus,
        Warranty = WarrantyTerms.Describe(r.Unit.WarrantyName, r.Unit.WarrantyDuration, r.Unit.WarrantyPeriod),
        Notes = r.Unit.Notes,
        ReceivedAt = r.Unit.ReceivedAt,
        CreatedBy = r.Unit.CreatedBy,
    };

    // ─────────────── taken out of stock ───────────────

    /// <summary>
    /// Takes a phone in stock out of stock for good (damaged, lost or stolen, a test entry ...): it can no longer be sold
    /// or returned, its product counts one less, and the ledger books its purchase cost as a loss (Stock written off).
    /// The reason is required. The phone stays on record (Phones (IMEI), status Removed).
    /// </summary>
    public async Task<DeviceUnitDto> RemoveFromStockAsync(int id, string? reason, string? removedBy)
    {
        var why = Cut(reason?.Trim(), 300);
        if (string.IsNullOrWhiteSpace(why) || why.Length < 3) throw new BusinessRuleException("Write why the phone is taken out of stock (damaged, lost, test entry ...).");
        var unit = await _db.DeviceUnits.FirstOrDefaultAsync(u => u.Id == id) ?? throw new BusinessRuleException("This phone was not found.");
        if (unit.Status != DeviceUnitStatus.InStock)
            throw new BusinessRuleException(unit.Status switch
            {
                DeviceUnitStatus.Sold => "This phone is sold: it is not in stock.",
                DeviceUnitStatus.Returned => "This phone was returned to the supplier: it is not in stock.",
                DeviceUnitStatus.Removed => "This phone was already taken out of stock.",
                _ => "This phone is not in stock.",
            });

        unit.Status = DeviceUnitStatus.Removed;
        unit.RemovedAt = DateTime.UtcNow;
        unit.RemovedReason = why;
        unit.RemovedBy = Cut(removedBy, 150);
        var product = await _db.Products.IgnoreQueryFilters().FirstOrDefaultAsync(p => p.Id == unit.ProductId);
        if (product != null)
        {
            product.Quantity = Math.Max(0, product.Quantity - 1);
            product.UpdatedAt = DateTime.UtcNow;
        }
        await _db.SaveChangesAsync();   // the ledger posts the loss (Services/ACCT/LedgerPoster.cs StockRemoval)
        return (await ListAsync(null, null, unit.ProductId)).First(u => u.Id == unit.Id);
    }

    // ─────────────── sales and purchases that move units ───────────────

    /// <summary>
    /// Marks the units a sale takes: for every phone product on it, as many units as its quantity - the serials / IMEIs
    /// chosen first, then the ones it already had, then the oldest in stock. Units it no longer needs go back to stock.
    /// Call after the sale and its items are saved (the sale has its Id).
    /// </summary>
    public static async Task SyncSaleAsync(AppDbContext db, int saleId, IEnumerable<(int ProductId, int Quantity, IEnumerable<string>? Serials)> lines, DateTime soldAt)
    {
        var wanted = lines.GroupBy(l => l.ProductId).ToDictionary(g => g.Key,
            g => (Quantity: g.Sum(x => Math.Max(0, x.Quantity)), Serials: g.SelectMany(x => x.Serials ?? Array.Empty<string>())
                .Select(x => x?.Trim()).Where(x => !string.IsNullOrEmpty(x)).Select(x => x!).ToList()));
        var current = await db.DeviceUnits.Where(u => u.SaleId == saleId && u.Status == DeviceUnitStatus.Sold).ToListAsync();
        var phoneProducts = await db.Products.Where(p => wanted.Keys.Contains(p.Id) && p.IsMobileDevice).Select(p => p.Id).ToListAsync();

        foreach (var productId in phoneProducts)
        {
            var (quantity, serials) = wanted[productId];
            var taken = new List<DeviceUnit>();
            if (serials.Count > 0)
            {
                var chosen = await db.DeviceUnits.Where(u => u.ProductId == productId
                        && (u.Status == DeviceUnitStatus.InStock || u.SaleId == saleId)
                        && ((u.SerialNumber != null && serials.Contains(u.SerialNumber)) || (u.Imei != null && serials.Contains(u.Imei)) || (u.Imei2 != null && serials.Contains(u.Imei2))))
                    .ToListAsync();
                var missing = serials.Where(s => !chosen.Any(u => u.SerialNumber == s || u.Imei == s || u.Imei2 == s)).ToList();
                if (missing.Count > 0) throw new BusinessRuleException($"{string.Join(", ", missing)} is not in stock for this product.");
                taken.AddRange(chosen.Take(quantity));
            }
            taken.AddRange(current.Where(u => u.ProductId == productId && !taken.Contains(u)).OrderBy(u => u.ReceivedAt).ThenBy(u => u.Id).Take(quantity - taken.Count));
            if (taken.Count < quantity)
            {
                var ids = taken.Select(t => t.Id).ToList();
                taken.AddRange(await db.DeviceUnits
                    .Where(u => u.ProductId == productId && u.Status == DeviceUnitStatus.InStock && !ids.Contains(u.Id))
                    .OrderBy(u => u.ReceivedAt).ThenBy(u => u.Id).Take(quantity - taken.Count).ToListAsync());
            }
            foreach (var u in taken)
            {
                if (u.SaleId != saleId) u.SoldAt = soldAt;
                u.Status = DeviceUnitStatus.Sold;
                u.SaleId = saleId;
            }
            foreach (var u in current.Where(u => u.ProductId == productId && !taken.Contains(u))) BackToStock(u);
        }
        foreach (var u in current.Where(u => !phoneProducts.Contains(u.ProductId))) BackToStock(u);
        await db.SaveChangesAsync();
    }

    /// <summary>A deleted sale gives its phones back to stock</summary>
    public static async Task ReleaseSaleAsync(AppDbContext db, int saleId)
    {
        foreach (var u in await db.DeviceUnits.Where(u => u.SaleId == saleId).ToListAsync()) BackToStock(u);
        await db.SaveChangesAsync();
    }

    private static void BackToStock(DeviceUnit u)
    {
        u.Status = DeviceUnitStatus.InStock;
        u.SaleId = null;
        u.SoldAt = null;
    }

    /// <summary>Phones received with this purchase (it can't be edited; it can be deleted only while all are in stock)</summary>
    public static Task<List<DeviceUnit>> UnitsOfPurchaseAsync(AppDbContext db, int purchaseId) =>
        db.DeviceUnits.Where(u => u.PurchaseId == purchaseId).ToListAsync();

    /// <summary>
    /// Phones sent back to the supplier with a purchase return: each returned purchase line of a phone is that phone,
    /// which must still be in stock. Lines of purchases made before units were linked to lines fall back to the
    /// purchase's in-stock units of the product. Undone by <see cref="UndoReturnAsync"/>.
    /// </summary>
    public static async Task MarkReturnedAsync(AppDbContext db, int purchaseId, IEnumerable<(int PurchaseItemId, int? ProductId, int Quantity)> lines, string note)
    {
        foreach (var line in lines.Where(l => l.Quantity > 0))
        {
            var linked = await db.DeviceUnits.Where(u => u.PurchaseItemId == line.PurchaseItemId).ToListAsync();
            List<DeviceUnit> units;
            if (linked.Count > 0)
            {
                units = linked.Where(u => u.Status == DeviceUnitStatus.InStock).Take(line.Quantity).ToList();
                var gone = linked.FirstOrDefault(u => u.Status != DeviceUnitStatus.InStock);
                if (units.Count < line.Quantity)
                    throw new BusinessRuleException($"{gone?.Imei ?? gone?.SerialNumber ?? "This phone"} is {(gone?.Status == DeviceUnitStatus.Sold ? "sold" : "already returned")}, so it can't be returned to the supplier.");
            }
            else
            {
                if (line.ProductId == null) continue;
                units = await db.DeviceUnits.Where(u => u.PurchaseId == purchaseId && u.ProductId == line.ProductId && u.Status == DeviceUnitStatus.InStock)
                    .OrderByDescending(u => u.Id).Take(line.Quantity).ToListAsync();
                if (units.Count < line.Quantity && await db.DeviceUnits.AnyAsync(u => u.PurchaseId == purchaseId && u.ProductId == line.ProductId))
                    throw new BusinessRuleException($"Only {units.Count} phone(s) of this product from this purchase are still in stock (the others are sold or already returned).");
            }
            foreach (var u in units)
            {
                u.Status = DeviceUnitStatus.Returned;
                u.Notes = Cut(string.IsNullOrWhiteSpace(u.Notes) ? note : $"{u.Notes}; {note}", 500);
            }
        }
        await db.SaveChangesAsync();
    }

    public static async Task UndoReturnAsync(AppDbContext db, int purchaseId, IEnumerable<(int PurchaseItemId, int? ProductId, int Quantity)> lines)
    {
        foreach (var line in lines.Where(l => l.Quantity > 0))
        {
            var units = await db.DeviceUnits.Where(u => u.PurchaseItemId == line.PurchaseItemId && u.Status == DeviceUnitStatus.Returned).Take(line.Quantity).ToListAsync();
            if (units.Count == 0 && line.ProductId != null)
                units = await db.DeviceUnits.Where(u => u.PurchaseId == purchaseId && u.PurchaseItemId == null && u.ProductId == line.ProductId && u.Status == DeviceUnitStatus.Returned)
                    .OrderBy(u => u.Id).Take(line.Quantity).ToListAsync();
            foreach (var u in units) u.Status = DeviceUnitStatus.InStock;
        }
        await db.SaveChangesAsync();
    }

    // ─────────────── helpers ───────────────

    internal static string PaymentMethod(string? method) =>
        string.IsNullOrWhiteSpace(method) || method.Trim() == PurchasePaymentRules.ReturnCredit ? "Cash" : Cut(method.Trim(), 30)!;

    private static int? Positive(int? v) => v is > 0 ? v : null;

    private static string? Digits(string? v)
    {
        if (string.IsNullOrWhiteSpace(v)) return null;
        var d = new string(v.Where(c => !char.IsWhiteSpace(c) && c != '-').ToArray());
        return d.Length == 0 ? null : d;
    }

    internal static string? Cut(string? v, int max)
    {
        if (string.IsNullOrWhiteSpace(v)) return null;
        var t = v.Trim();
        return t.Length > max ? t[..max] : t;
    }
}
