namespace ReactPosApi.DTOs;

/// <summary>
/// One item on the public website (api/storefront): a product that is in stock. Only what a customer may see:
/// no purchase cost, supplier, IMEI or serial number.
/// </summary>
public class StorefrontItemDto
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string? Slug { get; set; }
    public string? Brand { get; set; }
    public string? Model { get; set; }
    public string? Category { get; set; }
    public string? Description { get; set; }
    /// <summary>Null when the shop hides the price on the website (the customer asks on WhatsApp)</summary>
    public decimal? Price { get; set; }
    public int InStock { get; set; }
    public List<string> Images { get; set; } = new();
    public string? Warranty { get; set; }
    public DateTime AddedAt { get; set; }

    /// <summary>A phone: sold by the unit, each with its own condition, color and battery health</summary>
    public bool IsPhone { get; set; }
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

    /// <summary>New / Used / Refurbished of the units in stock (phones), most common first</summary>
    public List<string> Conditions { get; set; } = new();
    public List<string> Colors { get; set; } = new();

    /// <summary>The phones in stock (phones only)</summary>
    public List<StorefrontUnitDto> Units { get; set; } = new();
}

/// <summary>One phone in stock, as a customer may see it</summary>
public class StorefrontUnitDto
{
    public int Id { get; set; }
    public string Condition { get; set; } = "";
    public string? Color { get; set; }
    public decimal? BatteryHealthPercent { get; set; }
    public string? OsVersion { get; set; }
    /// <summary>For an iPhone: PTA, Non-PTA or JV (null when not recorded)</summary>
    public string? PtaStatus { get; set; }
}
