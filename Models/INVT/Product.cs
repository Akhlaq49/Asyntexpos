using System.ComponentModel.DataAnnotations;

namespace ReactPosApi.Models;

public class Product : ITenantEntity
{
    [Key]
    public int Id { get; set; }

    public int TenantId { get; set; }

    [Required, MaxLength(300)]
    public string ProductName { get; set; } = string.Empty;

    [MaxLength(300)]
    public string? Slug { get; set; }

    [MaxLength(100)]
    public string? SKU { get; set; }

    [MaxLength(50)]
    public string? SellingType { get; set; }

    [MaxLength(200)]
    public string? Category { get; set; }


    [MaxLength(200)]
    public string? Brand { get; set; }

    [MaxLength(100)]
    public string? Color { get; set; }

    [MaxLength(150)]
    public string? Model { get; set; }

    [MaxLength(50)]
    public string? Unit { get; set; }

    [MaxLength(50)]
    public string? BarcodeSymbology { get; set; }

    [MaxLength(200)]
    public string? ItemBarcode { get; set; }

    public string? Description { get; set; }

    [Required, MaxLength(20)]
    public string ProductType { get; set; } = "single";

    public int Quantity { get; set; }

    public decimal Price { get; set; }

    [MaxLength(50)]
    public string? TaxType { get; set; }

    [MaxLength(50)]
    public string? Tax { get; set; }

    /// <summary>Taxes applied to the price (JSON list of AppliedTaxDto)</summary>
    public string? TaxesJson { get; set; }

    [MaxLength(50)]
    public string? DiscountType { get; set; }

    public decimal DiscountValue { get; set; }

    public int QuantityAlert { get; set; }

    [MaxLength(200)]
    public string? Warranty { get; set; }

    [MaxLength(200)]
    public string? Manufacturer { get; set; }

    [MaxLength(50)]
    public string? ManufacturedDate { get; set; }

    [MaxLength(50)]
    public string? ExpiryDate { get; set; }

    /* ---- mobile phone specs (read from the phone over USB by Mobile Stock In, or typed in) ---- */

    /// <summary>A phone: its stock is made of single units, each with its own serial / IMEI (INVT_DEVC)</summary>
    public bool IsMobileDevice { get; set; }

    public int? RamGb { get; set; }

    public int? StorageGb { get; set; }

    [MaxLength(150)]
    public string? Chipset { get; set; }

    public int? CpuCores { get; set; }

    /// <summary>"Android 15", "iOS 18.1"</summary>
    [MaxLength(60)]
    public string? OperatingSystem { get; set; }

    [MaxLength(60)]
    public string? DisplaySize { get; set; }

    [MaxLength(40)]
    public string? DisplayResolution { get; set; }

    public int? RefreshRateHz { get; set; }

    [MaxLength(100)]
    public string? RearCamera { get; set; }

    [MaxLength(100)]
    public string? FrontCamera { get; set; }

    public int? BatteryCapacityMah { get; set; }

    [MaxLength(100)]
    public string? Network { get; set; }

    /* ---- public website (api/storefront): chosen on Inventory > Website Products ---- */

    /// <summary>Listed on the shop's website while it is in stock. Off until someone picks it.</summary>
    public bool ShowOnWebsite { get; set; }

    /// <summary>The website shows its price; off: "Ask for price" on WhatsApp</summary>
    public bool ShowPriceOnWebsite { get; set; } = true;

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    // Navigation
    public ICollection<ProductImage> Images { get; set; } = new List<ProductImage>();

    /// <summary>What the company pays for it (INVT_PPRC)</summary>
    public ProductPurchasePrice? PurchasePriceInfo { get; set; }
}
