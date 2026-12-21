using Microsoft.EntityFrameworkCore;
using ReactPosApi.Controllers;
using ReactPosApi.Data;
using ReactPosApi.DTOs;
using ReactPosApi.Models;

namespace ReactPosApi.Services;

/// <summary>
/// A supplier's account: the bills (received purchases, direct or from purchase orders) and what is still owed on them,
/// and payments on account (<see cref="SupplierPayment"/>) that are split over the unpaid bills, oldest first unless
/// the user picks the bills. Money not used on a bill stays as an advance and is applied to later bills.
/// Bills are matched to the supplier by name (that is how purchases and the ledger know the supplier).
/// </summary>
public class SupplierAccountService
{
    private readonly AppDbContext _db;
    public SupplierAccountService(AppDbContext db) => _db = db;

    public static string Key(string? name) => (name ?? "").Trim().ToLowerInvariant();

    // ─────────────── queries ───────────────

    /// <summary>Received purchases from real suppliers (not opening stock / stock entries)</summary>
    private IQueryable<Purchase> Bills() => _db.Purchases
        .Where(p => p.Status == "Received" && !TransactionsController.InternalSuppliers.Contains(p.SupplierName));

    private async Task<List<Purchase>> BillsOfAsync(string supplier)
    {
        var name = supplier.Trim();
        var list = await Bills().Where(p => p.SupplierName == name).ToListAsync();
        return list.Where(p => Key(p.SupplierName) == Key(name)).OrderBy(p => p.Date).ThenBy(p => p.Id).ToList();
    }

    /// <summary>Money paid on account and not used on a bill yet, per payment</summary>
    private async Task<Dictionary<int, decimal>> UnallocatedAsync(IEnumerable<int> paymentIds)
    {
        var ids = paymentIds.ToList();
        var used = (await _db.PurchasePayments.Where(p => p.SupplierPaymentId != null && ids.Contains(p.SupplierPaymentId.Value))
            .Select(p => new { Id = p.SupplierPaymentId!.Value, p.Amount }).ToListAsync())
            .GroupBy(p => p.Id).Select(g => new { Id = g.Key, Amount = g.Sum(p => p.Amount) }).ToList();
        var payments = await _db.SupplierPayments.Where(p => ids.Contains(p.Id)).Select(p => new { p.Id, p.Amount }).ToListAsync();
        return payments.ToDictionary(p => p.Id, p => Math.Round(p.Amount - (used.FirstOrDefault(u => u.Id == p.Id)?.Amount ?? 0), 2));
    }

    public async Task<List<SupplierBalanceDto>> BalancesAsync()
    {
        var bills = await Bills().Select(p => new { p.SupplierName, p.Total, p.Paid, p.Date }).ToListAsync();
        var payments = await _db.SupplierPayments.Select(p => new { p.Id, p.SupplierName }).ToListAsync();
        var unallocated = await UnallocatedAsync(payments.Select(p => p.Id));
        var suppliers = await _db.Parties.Where(p => p.Role == "Supplier").Select(p => new { p.Id, p.FullName, p.Phone }).ToListAsync();

        var keys = bills.Select(b => Key(b.SupplierName)).Concat(payments.Select(p => Key(p.SupplierName))).Concat(suppliers.Select(s => Key(s.FullName)))
            .Where(k => k != "").Distinct();
        return keys.Select(k =>
        {
            var own = bills.Where(b => Key(b.SupplierName) == k).ToList();
            var party = suppliers.FirstOrDefault(s => Key(s.FullName) == k);
            var advance = payments.Where(p => Key(p.SupplierName) == k).Sum(p => Math.Max(0, unallocated.GetValueOrDefault(p.Id)));
            var due = own.Sum(b => Math.Max(0, b.Total - b.Paid));
            var overpaid = own.Sum(b => Math.Max(0, b.Paid - b.Total));
            return new SupplierBalanceDto
            {
                SupplierId = party?.Id,
                SupplierName = party?.FullName ?? own.Select(b => b.SupplierName).FirstOrDefault() ?? payments.First(p => Key(p.SupplierName) == k).SupplierName,
                Phone = party?.Phone,
                Billed = Math.Round(own.Sum(b => b.Total), 2),
                Paid = Math.Round(own.Sum(b => b.Paid), 2),
                Due = Math.Round(due, 2),
                Advance = Math.Round(advance + overpaid, 2),
                Balance = Math.Round(due - advance - overpaid, 2),
                OpenBills = own.Count(b => b.Total - b.Paid > 0.004m),
                OldestDue = own.Where(b => b.Total - b.Paid > 0.004m).Select(b => (DateTime?)b.Date).Min(),
            };
        }).OrderByDescending(b => b.Balance).ThenBy(b => b.SupplierName).ToList();
    }

    public async Task<SupplierAccountDto> AccountAsync(string supplier)
    {
        var bills = await BillsOfAsync(supplier);
        var payments = (await _db.SupplierPayments.Where(p => p.SupplierName == supplier.Trim()).ToListAsync())
            .Where(p => Key(p.SupplierName) == Key(supplier)).OrderByDescending(p => p.Date).ThenByDescending(p => p.Id).ToList();
        var paymentIds = payments.Select(p => p.Id).ToList();
        var shares = await _db.PurchasePayments.Where(p => p.SupplierPaymentId != null && paymentIds.Contains(p.SupplierPaymentId.Value)).ToListAsync();
        var billRefs = await _db.Purchases.Where(p => shares.Select(s => s.PurchaseId).Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.Reference);

        var open = bills.Where(b => b.Total - b.Paid > 0.004m).Select(b => new SupplierBillDto
        {
            PurchaseId = b.Id, Reference = b.Reference, PurchaseOrderId = b.PurchaseOrderId, Date = b.Date,
            Total = b.Total, Paid = b.Paid, Due = Math.Round(b.Total - b.Paid, 2), PaymentStatus = b.PaymentStatus,
        }).ToList();
        var list = payments.Select(p =>
        {
            var own = shares.Where(s => s.SupplierPaymentId == p.Id).ToList();
            return new SupplierPaymentDto
            {
                Id = p.Id, Reference = p.Reference, SupplierId = p.SupplierId, SupplierName = p.SupplierName, Amount = p.Amount,
                Method = p.Method, PaymentRef = p.PaymentRef, Date = p.Date, Notes = p.Notes, CreatedBy = p.CreatedBy,
                Allocated = Math.Round(own.Sum(s => s.Amount), 2),
                Unallocated = Math.Round(p.Amount - own.Sum(s => s.Amount), 2),
                Allocations = own.OrderBy(s => s.Date).ThenBy(s => s.Id).Select(s => new SupplierAllocationDto
                {
                    PurchaseId = s.PurchaseId, Reference = billRefs.GetValueOrDefault(s.PurchaseId, ""), Amount = s.Amount, Date = s.Date,
                }).ToList(),
            };
        }).ToList();
        var balance = (await BalancesAsync()).FirstOrDefault(b => Key(b.SupplierName) == Key(supplier));
        return new SupplierAccountDto
        {
            SupplierName = balance?.SupplierName ?? supplier.Trim(),
            Balance = balance ?? new SupplierBalanceDto { SupplierName = supplier.Trim() },
            OpenBills = open,
            Payments = list,
        };
    }

    // ─────────────── pay on account ───────────────

    public async Task<SupplierAccountDto> PayAsync(SaveSupplierPaymentDto dto, string? createdBy)
    {
        var name = (dto.SupplierName ?? "").Trim();
        if (dto.SupplierId.HasValue)
        {
            var party = await _db.Parties.FirstOrDefaultAsync(p => p.Id == dto.SupplierId.Value && p.Role == "Supplier")
                ?? throw new PurchaseOrderException("The selected supplier no longer exists.");
            name = party.FullName.Trim();
        }
        if (name == "") throw new PurchaseOrderException("Select a supplier.");
        if (TransactionsController.InternalSuppliers.Contains(name)) throw new PurchaseOrderException($"\"{name}\" is not a supplier that can be paid.");
        var amount = Math.Round(dto.Amount, 2);
        if (amount <= 0) throw new PurchaseOrderException("Enter an amount greater than 0.");
        var method = string.IsNullOrWhiteSpace(dto.Method) ? "Cash" : Cut(dto.Method.Trim(), 30);
        if (method == PurchasePaymentRules.ReturnCredit) throw new PurchaseOrderException("Choose how the money was paid.");
        var date = dto.Date ?? DateTime.UtcNow;

        var bills = await BillsOfAsync(name);
        var plan = Plan(bills, amount, dto.Allocations);

        using var transaction = _db.Database.CurrentTransaction == null ? await _db.Database.BeginTransactionAsync() : null;
        var payment = new SupplierPayment
        {
            Reference = await NextReferenceAsync(), SupplierId = dto.SupplierId, SupplierName = Cut(name, 150), Amount = amount, Method = method,
            PaymentRef = string.IsNullOrWhiteSpace(dto.PaymentRef) ? null : Cut(dto.PaymentRef.Trim(), 60),
            Date = date, Notes = string.IsNullOrWhiteSpace(dto.Notes) ? null : Cut(dto.Notes.Trim(), 500),
            CreatedBy = createdBy, CreatedAt = DateTime.UtcNow,
        };
        _db.SupplierPayments.Add(payment);
        await _db.SaveChangesAsync();
        await AllocateAsync(payment, plan, date, createdBy);
        await _db.SaveChangesAsync();
        if (transaction != null) await transaction.CommitAsync();
        return await AccountAsync(name);
    }

    /// <summary>Uses the supplier's advances (oldest first) on the unpaid bills (oldest first)</summary>
    public async Task<SupplierAccountDto> ApplyAdvanceAsync(string supplier, string? by)
    {
        var name = supplier.Trim();
        var payments = (await _db.SupplierPayments.Where(p => p.SupplierName == name).ToListAsync())
            .Where(p => Key(p.SupplierName) == Key(name)).OrderBy(p => p.Date).ThenBy(p => p.Id).ToList();
        var unallocated = await UnallocatedAsync(payments.Select(p => p.Id));
        var bills = await BillsOfAsync(name);
        if (payments.All(p => unallocated.GetValueOrDefault(p.Id) <= 0)) throw new PurchaseOrderException($"{name} has no advance left to use.");
        if (bills.All(b => b.Total - b.Paid <= 0.004m)) throw new PurchaseOrderException($"{name} has no unpaid bills.");

        using var transaction = _db.Database.CurrentTransaction == null ? await _db.Database.BeginTransactionAsync() : null;
        foreach (var payment in payments)
        {
            var left = unallocated.GetValueOrDefault(payment.Id);
            if (left <= 0) continue;
            await AllocateAsync(payment, Plan(bills, left, null), DateTime.UtcNow, by);
        }
        await _db.SaveChangesAsync();
        if (transaction != null) await transaction.CommitAsync();
        return await AccountAsync(name);
    }

    /// <summary>A payment made by mistake: it and its shares are removed, the bills it paid are owed again</summary>
    public async Task<SupplierAccountDto?> VoidAsync(int id)
    {
        var payment = await _db.SupplierPayments.FirstOrDefaultAsync(p => p.Id == id);
        if (payment == null) return null;
        using var transaction = _db.Database.CurrentTransaction == null ? await _db.Database.BeginTransactionAsync() : null;
        var shares = await _db.PurchasePayments.Where(p => p.SupplierPaymentId == id).ToListAsync();
        _db.PurchasePayments.RemoveRange(shares);
        _db.SupplierPayments.Remove(payment);
        await _db.SaveChangesAsync();
        foreach (var billId in shares.Select(s => s.PurchaseId).Distinct()) await RefreshAsync(billId);
        await _db.SaveChangesAsync();
        if (transaction != null) await transaction.CommitAsync();
        return await AccountAsync(payment.SupplierName);
    }

    // ─────────────── helpers ───────────────

    /// <summary>How much goes on which bill: the user's choice (checked) or the oldest unpaid bills first</summary>
    private static List<(Purchase Bill, decimal Amount)> Plan(List<Purchase> bills, decimal amount, List<SupplierAllocationInputDto>? chosen)
    {
        var plan = new List<(Purchase, decimal)>();
        if (chosen != null && chosen.Count > 0)
        {
            foreach (var c in chosen.Where(c => c.Amount != 0))
            {
                var bill = bills.FirstOrDefault(b => b.Id == c.PurchaseId)
                    ?? throw new PurchaseOrderException("One of the chosen bills is not an unpaid bill of this supplier.");
                var share = Math.Round(c.Amount, 2);
                var due = Math.Round(bill.Total - bill.Paid, 2);
                if (share < 0) throw new PurchaseOrderException($"{bill.Reference}: the amount can't be negative.");
                if (share > due) throw new PurchaseOrderException($"{bill.Reference}: only Rs {due:N2} is due, but Rs {share:N2} was put on it.");
                plan.Add((bill, share));
            }
            if (plan.GroupBy(p => p.Item1.Id).Any(g => g.Count() > 1)) throw new PurchaseOrderException("Each bill can only be chosen once.");
            if (plan.Sum(p => p.Item2) > amount) throw new PurchaseOrderException($"The amounts put on bills (Rs {plan.Sum(p => p.Item2):N2}) are more than the payment (Rs {amount:N2}).");
            return plan;
        }
        var left = amount;
        foreach (var bill in bills)
        {
            if (left <= 0) break;
            var due = Math.Round(bill.Total - bill.Paid, 2);
            if (due <= 0) continue;
            var share = Math.Min(due, left);
            plan.Add((bill, share));
            left -= share;
        }
        return plan;
    }

    private async Task AllocateAsync(SupplierPayment payment, List<(Purchase Bill, decimal Amount)> plan, DateTime date, string? by)
    {
        foreach (var (bill, amount) in plan.Where(p => p.Amount > 0))
        {
            var count = await _db.PurchasePayments.CountAsync(p => p.PurchaseId == bill.Id);
            _db.PurchasePayments.Add(new PurchasePayment
            {
                PurchaseId = bill.Id, PurchaseOrderId = bill.PurchaseOrderId, SupplierPaymentId = payment.Id,
                Type = PurchasePaymentType.Payment, Amount = amount, Method = payment.Method,
                Reference = Cut($"{bill.Reference}-P{count + 1}", 60), Date = date < payment.Date ? payment.Date : date,
                Notes = $"From {payment.Reference} (payment on account)", CreatedBy = by, CreatedAt = DateTime.UtcNow,
            });
            await _db.SaveChangesAsync();
            await RefreshAsync(bill.Id);
        }
    }

    /// <summary>A bill's Paid and payment status from its payment records</summary>
    private async Task RefreshAsync(int purchaseId)
    {
        var bill = await _db.Purchases.FirstOrDefaultAsync(p => p.Id == purchaseId);
        if (bill == null) return;
        var records = await _db.PurchasePayments.Where(p => p.PurchaseId == purchaseId).ToListAsync();
        bill.Paid = PurchasePaymentRules.NetPaid(records);
        bill.PaymentStatus = PurchasePaymentRules.Status(bill.Paid, bill.Total);
        bill.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();
    }

    private async Task<string> NextReferenceAsync()
    {
        var refs = await _db.SupplierPayments.IgnoreQueryFilters().Where(p => p.TenantId == _db.CurrentTenantId).Select(p => p.Reference).ToListAsync();
        var max = refs.Select(r => int.TryParse(r.Replace("SP-", ""), out var v) ? v : 0).DefaultIfEmpty(0).Max();
        return $"SP-{max + 1:D4}";
    }

    private static string Cut(string s, int max) => s.Length > max ? s[..max] : s;
}
