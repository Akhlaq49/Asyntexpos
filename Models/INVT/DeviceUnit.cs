using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace ReactPosApi.Models;

/// <summary>
/// One physical phone in stock (INVT_DEVC). It is received by Mobile Stock In: the phone is connected over USB, its
/// details are read from it, and the unit is added to its product (Brand + Model + RAM + Storage) with a Received
/// purchase. A sale of the product takes units in the order they arrived (Services/INVT/DeviceUnitService.cs).
/// </summary>
public class DeviceUnit : ITenantEntity
{
    [Key]
    public int Id { get; set; }

    public int TenantId { get; set; }

    public int ProductId { get; set; }

    [MaxLength(100)]
    public string? SerialNumber { get; set; }

    [MaxLength(20)]
    public string? Imei { get; set; }

    [MaxLength(20)]
    public string? Imei2 { get; set; }

    [MaxLength(100)]
    public string? Color { get; set; }

    /// <summary>New, Used, Refurbished</summary>
    [MaxLength(20)]
    public string Condition { get; set; } = DeviceUnitCondition.New;

    /// <summary>InStock, Sold, Returned</summary>
    [MaxLength(20)]
    public string Status { get; set; } = DeviceUnitStatus.InStock;

    [Column(TypeName = "decimal(18,2)")]
    public decimal PurchaseCost { get; set; }

    [MaxLength(150)]
    public string? SupplierName { get; set; }

    /// <summary>The Received purchase this unit arrived with</summary>
    public int? PurchaseId { get; set; }

    /// <summary>Its line on that purchase (one line per phone): a purchase return of the line returns this phone</summary>
    public int? PurchaseItemId { get; set; }

    /// <summary>Set while the unit is sold</summary>
    public int? SaleId { get; set; }

    public DateTime? SoldAt { get; set; }

    /* ---- set when the shop takes the phone out of stock (Status Removed): the ledger books its cost as a loss ---- */
    public DateTime? RemovedAt { get; set; }
    [MaxLength(300)]
    public string? RemovedReason { get; set; }
    [MaxLength(150)]
    public string? RemovedBy { get; set; }

    /* ---- what the phone reported when it was received ---- */

    [Column(TypeName = "decimal(5,1)")]
    public decimal? BatteryHealthPercent { get; set; }

    public int? BatteryCycleCount { get; set; }

    [MaxLength(60)]
    public string? OsVersion { get; set; }

    [MaxLength(150)]
    public string? BuildNumber { get; set; }

    [MaxLength(20)]
    public string? SecurityPatch { get; set; }

    /// <summary>For an iPhone, whether it is registered with the PTA: PTA, Non-PTA or JV (see DeviceUnitPta)</summary>
    [MaxLength(20)]
    public string? PtaStatus { get; set; }

    /* ---- the warranty the shop gives with this phone (chosen at Mobile Stock In from Warranties), kept as it was then:
       it runs from the day the phone is sold (Services/SALE/WarrantedItemsService.cs) ---- */
    [MaxLength(200)]
    public string? WarrantyName { get; set; }
    public int? WarrantyDuration { get; set; }
    /// <summary>Month or Year</summary>
    [MaxLength(20)]
    public string? WarrantyPeriod { get; set; }

    /// <summary>The USB serial of the phone it was read from</summary>
    [MaxLength(128)]
    public string? UsbDeviceId { get; set; }

    /// <summary>Everything read from the phone (JSON), kept as it was on the day it was received</summary>
    public string? SpecsJson { get; set; }

    [MaxLength(500)]
    public string? Notes { get; set; }

    public DateTime ReceivedAt { get; set; } = AppClock.UtcNow;

    [MaxLength(150)]
    public string? CreatedBy { get; set; }

    public DateTime CreatedAt { get; set; } = AppClock.UtcNow;

    public Product? Product { get; set; }
}

public static class DeviceUnitStatus
{
    public const string InStock = "InStock";
    public const string Sold = "Sold";
    public const string Returned = "Returned";
    /// <summary>Taken out of stock by the shop (damaged, lost, a test entry ...): its purchase cost is a loss in the ledger</summary>
    public const string Removed = "Removed";
}

/// <summary>
/// The PTA status of an iPhone: PTA (registered, works with a Pakistani SIM), Non-PTA (not registered) or JV (a phone
/// with a SIM jacket or a locked network, sold as such)
/// </summary>
public static class DeviceUnitPta
{
    public const string Pta = "PTA";
    public const string NonPta = "Non-PTA";
    public const string Jv = "JV";
    public static readonly string[] All = { Pta, NonPta, Jv };
}

public static class DeviceUnitCondition
{
    public const string New = "New";
    public const string Used = "Used";
    public const string Refurbished = "Refurbished";
    public static readonly string[] All = { New, Used, Refurbished };
}
