namespace ReactPosApi.DTOs;

/// <summary>One supplier's balance: what the bills come to, what is paid, what is still owed and money paid ahead</summary>
public class SupplierBalanceDto
{
    public int? SupplierId { get; set; }
    public string SupplierName { get; set; } = string.Empty;
    public string? Phone { get; set; }
    public decimal Billed { get; set; }
    public decimal Paid { get; set; }
    /// <summary>Still owed on the unpaid bills</summary>
    public decimal Due { get; set; }
    /// <summary>Paid on account and not used on a bill yet, plus what was paid over a bill's total</summary>
    public decimal Advance { get; set; }
    /// <summary>Due - Advance: what the shop owes the supplier (negative = the supplier owes / holds an advance)</summary>
    public decimal Balance { get; set; }
    public int OpenBills { get; set; }
    public DateTime? OldestDue { get; set; }
}

public class SupplierBillDto
{
    public int PurchaseId { get; set; }
    public string Reference { get; set; } = string.Empty;
    public int? PurchaseOrderId { get; set; }
    public DateTime Date { get; set; }
    public decimal Total { get; set; }
    public decimal Paid { get; set; }
    public decimal Due { get; set; }
    public string PaymentStatus { get; set; } = string.Empty;
}

public class SupplierAllocationDto
{
    public int PurchaseId { get; set; }
    public string Reference { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public DateTime Date { get; set; }
}

public class SupplierPaymentDto
{
    public int Id { get; set; }
    public string Reference { get; set; } = string.Empty;
    public int? SupplierId { get; set; }
    public string SupplierName { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public string Method { get; set; } = "Cash";
    public string? PaymentRef { get; set; }
    public DateTime Date { get; set; }
    public string? Notes { get; set; }
    public string? CreatedBy { get; set; }
    public decimal Allocated { get; set; }
    public decimal Unallocated { get; set; }
    public List<SupplierAllocationDto> Allocations { get; set; } = new();
}

public class SupplierAccountDto
{
    public string SupplierName { get; set; } = string.Empty;
    public SupplierBalanceDto Balance { get; set; } = new();
    /// <summary>Unpaid bills, oldest first</summary>
    public List<SupplierBillDto> OpenBills { get; set; } = new();
    /// <summary>Payments on account, newest first</summary>
    public List<SupplierPaymentDto> Payments { get; set; } = new();
}

public class SupplierAllocationInputDto
{
    public int PurchaseId { get; set; }
    public decimal Amount { get; set; }
}

public class SaveSupplierPaymentDto
{
    public int? SupplierId { get; set; }
    public string? SupplierName { get; set; }
    public decimal Amount { get; set; }
    public string? Method { get; set; }
    public string? PaymentRef { get; set; }
    public DateTime? Date { get; set; }
    public string? Notes { get; set; }
    /// <summary>Optional: how much goes on which bill. Left out = oldest unpaid bills first; what is left is an advance.</summary>
    public List<SupplierAllocationInputDto>? Allocations { get; set; }
}
