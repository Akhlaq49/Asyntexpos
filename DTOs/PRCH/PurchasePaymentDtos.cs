namespace ReactPosApi.DTOs;

/// <summary>One payment to the supplier (money out) or refund from the supplier (money in)</summary>
public class PurchasePaymentDto
{
    public int Id { get; set; }
    public int PurchaseId { get; set; }
    public int? PurchaseOrderId { get; set; }
    public string Type { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public string Method { get; set; } = string.Empty;
    public string? Reference { get; set; }
    public DateTime Date { get; set; }
    public string? Notes { get; set; }
    public string? CreatedBy { get; set; }
    public DateTime CreatedAt { get; set; }
}

public class SavePurchasePaymentDto
{
    /// <summary>"Payment" (pay the supplier) or "Refund" (money back from the supplier)</summary>
    public string Type { get; set; } = "Payment";
    public decimal Amount { get; set; }
    public string Method { get; set; } = "Cash";
    public DateTime? Date { get; set; }
    public string? Reference { get; set; }
    public string? Notes { get; set; }
}
