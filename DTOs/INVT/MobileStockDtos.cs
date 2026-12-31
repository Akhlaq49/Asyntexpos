namespace ReactPosApi.DTOs;

/// <summary>
/// The specs of a phone model, as the browser read them from a USB-connected phone (or as typed in).
/// Brand + Model + RAM + Storage pick the product the phone is added to.
/// </summary>
public class MobileSpecsDto
{
    /// <summary>Name for a new product; blank = "Brand Model RAM/Storage"</summary>
    public string? ProductName { get; set; }
    public string? Brand { get; set; }
    public string? Manufacturer { get; set; }
    /// <summary>Model number the phone reports (e.g. "V2310", "SM-S918B", "iPhone15,2")</summary>
    public string? Model { get; set; }
    /// <summary>Category for a new product; blank = "Mobile Phones"</summary>
    public string? Category { get; set; }
    public int? RamGb { get; set; }
    public int? StorageGb { get; set; }
    public string? Chipset { get; set; }
    public int? CpuCores { get; set; }
    public string? OperatingSystem { get; set; }
    public string? DisplaySize { get; set; }
    public string? DisplayResolution { get; set; }
    public int? RefreshRateHz { get; set; }
    public string? RearCamera { get; set; }
    public string? FrontCamera { get; set; }
    public int? BatteryCapacityMah { get; set; }
    public string? Network { get; set; }
    public string? Description { get; set; }
}

/// <summary>One phone being received</summary>
public class ReceiveMobileUnitDto
{
    /// <summary>Add it to this product; null = the product with the same Brand + Model + RAM + Storage, or a new one</summary>
    public int? ProductId { get; set; }
    public MobileSpecsDto Specs { get; set; } = new();
    public string? SerialNumber { get; set; }
    public string? Imei { get; set; }
    public string? Imei2 { get; set; }
    public string? Color { get; set; }
    /// <summary>New, Used, Refurbished</summary>
    public string? Condition { get; set; }
    /// <summary>What was paid for this phone</summary>
    public decimal PurchasePrice { get; set; }
    /// <summary>When set (> 0), the product's sale price becomes this</summary>
    public decimal? SalePrice { get; set; }
    public decimal? BatteryHealthPercent { get; set; }
    public int? BatteryCycleCount { get; set; }
    public string? OsVersion { get; set; }
    public string? BuildNumber { get; set; }
    public string? SecurityPatch { get; set; }
    /// <summary>For an iPhone (needed): PTA, Non-PTA or JV</summary>
    public string? PtaStatus { get; set; }
    /// <summary>The name of one of the shop's warranties (Warranties page) given with this phone; empty = no warranty</summary>
    public string? Warranty { get; set; }
    public string? UsbDeviceId { get; set; }
    /// <summary>Everything read from the phone (JSON), kept with the unit</summary>
    public string? SpecsJson { get; set; }
    public string? Notes { get; set; }
}

/// <summary>POST api/mobile-stock/receive: phones that arrived from a supplier (one Received purchase)</summary>
public class ReceiveMobileStockDto
{
    public int? SupplierId { get; set; }
    public string? SupplierName { get; set; }
    /// <summary>The supplier's invoice / bill number</summary>
    public string? SupplierRef { get; set; }
    public DateTime? Date { get; set; }
    /// <summary>Paid to the supplier now</summary>
    public decimal Paid { get; set; }
    public string? PaymentMethod { get; set; }
    public string? Notes { get; set; }
    public List<ReceiveMobileUnitDto> Units { get; set; } = new();
}

/// <summary>Taking a phone out of stock: why (required)</summary>
public class RemoveFromStockDto
{
    public string? Reason { get; set; }
}

public class DeviceUnitDto
{
    public int Id { get; set; }
    public int ProductId { get; set; }
    public string ProductName { get; set; } = string.Empty;
    public string? Brand { get; set; }
    public string? Model { get; set; }
    public int? RamGb { get; set; }
    public int? StorageGb { get; set; }
    public string? SerialNumber { get; set; }
    public string? Imei { get; set; }
    public string? Imei2 { get; set; }
    public string? Color { get; set; }
    public string Condition { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public decimal PurchaseCost { get; set; }
    public decimal SalePrice { get; set; }
    public string? SupplierName { get; set; }
    public int? PurchaseId { get; set; }
    public string? PurchaseReference { get; set; }
    public int? SaleId { get; set; }
    public string? SaleReference { get; set; }
    public DateTime? SoldAt { get; set; }
    /// <summary>Taken out of stock by the shop (Status Removed): when, why, by whom</summary>
    public DateTime? RemovedAt { get; set; }
    public string? RemovedReason { get; set; }
    public string? RemovedBy { get; set; }
    public decimal? BatteryHealthPercent { get; set; }
    public int? BatteryCycleCount { get; set; }
    public string? OsVersion { get; set; }
    public string? BuildNumber { get; set; }
    public string? SecurityPatch { get; set; }
    /// <summary>For an iPhone: PTA, Non-PTA or JV</summary>
    public string? PtaStatus { get; set; }
    /// <summary>The warranty given with the phone, e.g. "Shop warranty (6 Months)"; null = none</summary>
    public string? Warranty { get; set; }
    public string? Notes { get; set; }
    public DateTime ReceivedAt { get; set; }
    public string? CreatedBy { get; set; }
}

/// <summary>Result of receiving phones</summary>
public class MobileStockReceiptDto
{
    public int PurchaseId { get; set; }
    public string Reference { get; set; } = string.Empty;
    public string SupplierName { get; set; } = string.Empty;
    public decimal Total { get; set; }
    public decimal Paid { get; set; }
    public string PaymentStatus { get; set; } = string.Empty;
    /// <summary>Products made for phone models not in the inventory yet</summary>
    public List<string> ProductsCreated { get; set; } = new();
    public List<DeviceUnitDto> Units { get; set; } = new();
}

/// <summary>The product a phone would be added to (GET api/mobile-stock/match)</summary>
public class MobileProductMatchDto
{
    public int ProductId { get; set; }
    public string ProductName { get; set; } = string.Empty;
    public string? Sku { get; set; }
    public decimal Price { get; set; }
    public decimal PurchasePrice { get; set; }
    public int Quantity { get; set; }
    public int UnitsInStock { get; set; }
}

/// <summary>GET api/warranted-items: one thing sold with a warranty; the warranty covers StartsAt (the sale day) to EndsAt</summary>
public class WarrantedItemDto
{
    /// <summary>Phone or Accessory</summary>
    public string Kind { get; set; } = "Phone";
    public int SaleId { get; set; }
    public string SaleReference { get; set; } = string.Empty;
    public DateTime SaleDate { get; set; }
    public string CustomerName { get; set; } = string.Empty;
    public int ProductId { get; set; }
    public string ProductName { get; set; } = string.Empty;
    public string? Imei { get; set; }
    public string? SerialNumber { get; set; }
    public string? Color { get; set; }
    public int Quantity { get; set; }
    public string Warranty { get; set; } = string.Empty;
    public DateTime StartsAt { get; set; }
    public DateTime EndsAt { get; set; }
}
