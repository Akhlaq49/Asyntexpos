using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace ReactPosApi.Models;

/// <summary>
/// Money paid to a supplier on account (SP-0001): not against one receipt, but against the supplier's balance.
/// It is split over the supplier's unpaid bills (oldest first, or as the user chooses); each share is a
/// <see cref="PurchasePayment"/> with SupplierPaymentId set, which raises that bill's Paid. What isn't used
/// yet is an advance, applied to later bills. The money moves once: this record posts the whole amount to the
/// ledger (Payable / Cash), its shares post nothing.
/// </summary>
public class SupplierPayment : ITenantEntity
{
    [Key]
    public int Id { get; set; }

    public int TenantId { get; set; }

    [Required, MaxLength(30)]
    public string Reference { get; set; } = string.Empty;

    /// <summary>Supplier party, when the payment was made to one; bills are matched by the supplier's name</summary>
    public int? SupplierId { get; set; }

    [Required, MaxLength(150)]
    public string SupplierName { get; set; } = string.Empty;

    /// <summary>Money paid (always positive)</summary>
    [Column(TypeName = "decimal(18,2)")]
    public decimal Amount { get; set; }

    [MaxLength(30)]
    public string Method { get; set; } = "Cash";

    /// <summary>Cheque / transaction number typed in by the user</summary>
    [MaxLength(60)]
    public string? PaymentRef { get; set; }

    public DateTime Date { get; set; } = DateTime.UtcNow;

    [MaxLength(500)]
    public string? Notes { get; set; }

    [MaxLength(150)]
    public string? CreatedBy { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
