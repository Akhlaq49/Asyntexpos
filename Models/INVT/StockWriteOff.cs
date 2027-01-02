using System.ComponentModel.DataAnnotations;

namespace ReactPosApi.Models;

/// <summary>
/// Items without an IMEI (accessories) the shop took out of stock for good: damaged, lost, a wrong entry. Their cost
/// (the average purchase cost at that moment) is a loss in the ledger ("Stock written off"). Phones are taken out one
/// by one instead (DeviceUnit, Status Removed).
/// </summary>
public class StockWriteOff : ITenantEntity
{
    [Key]
    public int Id { get; set; }
    public int TenantId { get; set; }
    public int ProductId { get; set; }
    public Product? Product { get; set; }
    public int Quantity { get; set; }
    [Required, MaxLength(300)]
    public string Reason { get; set; } = string.Empty;
    [MaxLength(150)]
    public string? RemovedBy { get; set; }
    public DateTime RemovedAt { get; set; } = AppClock.UtcNow;
    public DateTime CreatedAt { get; set; } = AppClock.UtcNow;
}
