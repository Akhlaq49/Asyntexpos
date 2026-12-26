using Microsoft.EntityFrameworkCore;
using ReactPosApi.Data;
using ReactPosApi.DTOs;
using ReactPosApi.Models;

namespace ReactPosApi.Services;

public interface IAccessoryStockService
{
    Task<AccessoryStockReceiptDto> ReceiveAsync(ReceiveAccessoryStockDto dto, string? receivedBy);
}

/// <summary>
/// Accessories Stock In: products without a serial / IMEI (chargers, covers, handsfree ...) received from a supplier by
/// quantity. Like Mobile Stock In it records one Received purchase (ASI-0001 ...) with its first payment, so supplier
/// dues, purchase prices and the ledger work as for any purchase. Phones are refused: they come in through Mobile Stock
/// In, one unit per serial / IMEI.
/// </summary>
public class AccessoryStockService : IAccessoryStockService
{
    public const string ReferencePrefix = "ASI-";
    public const int MaxLines = 200;
    public const int MaxQuantity = 100_000;

    private readonly AppDbContext _db;
    public AccessoryStockService(AppDbContext db) => _db = db;

    public async Task<AccessoryStockReceiptDto> ReceiveAsync(ReceiveAccessoryStockDto dto, string? receivedBy)
    {
        var supplier = await DeviceUnitService.SupplierNameAsync(_db, dto.SupplierId, dto.SupplierName, "Select the supplier the items came from.");
        var lines = dto.Lines ?? new();
        if (lines.Count == 0) throw new BusinessRuleException("Add at least one product.");
        if (lines.Count > MaxLines) throw new BusinessRuleException($"Receive at most {MaxLines} lines at a time.");

        var ids = lines.Select(l => l.ProductId).Distinct().ToList();
        var products = await _db.Products.Where(p => ids.Contains(p.Id)).ToDictionaryAsync(p => p.Id);

        var priced = new List<(Product Product, int Quantity, decimal Cost, decimal Total)>();
        foreach (var (line, i) in lines.Select((l, i) => (l, i + 1)))
        {
            if (!products.TryGetValue(line.ProductId, out var product))
                throw new BusinessRuleException($"Line {i}: the product no longer exists.");
            var label = $"Line {i} ({product.ProductName})";
            if (product.IsMobileDevice)
                throw new BusinessRuleException($"{label}: is a phone. Phones are received in Mobile Stock In, one by one with their IMEI.");
            if (line.Quantity < 1 || line.Quantity > MaxQuantity)
                throw new BusinessRuleException($"{label}: the quantity must be between 1 and {MaxQuantity}.");
            // both prices are needed on every line: the cost for the purchase and the profit, the sale price for the till
            if (line.UnitCost <= 0) throw new BusinessRuleException($"{label}: enter the purchase price (cost per piece).");
            if (line.SalePrice is not > 0) throw new BusinessRuleException($"{label}: enter the sale price.");
            var cost = Math.Round(line.UnitCost, 2);
            priced.Add((product, line.Quantity, cost, Math.Round(cost * line.Quantity, 2)));
        }

        var total = priced.Sum(p => p.Total);
        var paid = Math.Round(dto.Paid, 2);
        if (paid < 0) throw new BusinessRuleException("The amount paid can't be negative.");
        if (paid > total) throw new BusinessRuleException($"The amount paid ({paid:N2}) is more than the total ({total:N2}).");
        var date = dto.Date ?? DateTime.UtcNow;

        using var transaction = _db.Database.CurrentTransaction == null ? await _db.Database.BeginTransactionAsync() : null;

        foreach (var line in lines)
            products[line.ProductId].Price = Math.Round(line.SalePrice!.Value, 2);
        foreach (var p in priced)
        {
            p.Product.Quantity += p.Quantity;
            p.Product.UpdatedAt = DateTime.UtcNow;
        }

        var purchase = new Purchase
        {
            SupplierName = supplier,
            SupplierRef = DeviceUnitService.Cut(dto.SupplierRef, 50),
            Reference = await DeviceUnitService.NextReferenceAsync(_db, ReferencePrefix),
            Date = date,
            Status = "Received",
            Total = total,
            Paid = paid,
            PaymentStatus = PurchasePaymentRules.Status(paid, total),
            Notes = DeviceUnitService.Cut(dto.Notes, 500) ?? $"Accessories Stock In: {priced.Sum(p => p.Quantity)} item(s)",
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow,
            Items = priced.Select(p => new PurchaseItem
            {
                ProductId = p.Product.Id,
                ProductName = DeviceUnitService.Cut(p.Product.ProductName, 100)!,
                Quantity = p.Quantity,
                PurchasePrice = p.Cost,
                UnitCost = p.Cost,
                TotalCost = p.Total,
                CreatedAt = DateTime.UtcNow,
            }).ToList(),
        };
        _db.Purchases.Add(purchase);
        await _db.SaveChangesAsync();

        if (paid > 0)
            _db.PurchasePayments.Add(new PurchasePayment
            {
                PurchaseId = purchase.Id, Type = PurchasePaymentType.Payment, Amount = paid,
                Method = DeviceUnitService.PaymentMethod(dto.PaymentMethod), Reference = $"{purchase.Reference}-P1", Date = date,
                Notes = "Paid when the items were received", CreatedBy = DeviceUnitService.Cut(receivedBy, 150), CreatedAt = DateTime.UtcNow,
            });
        await _db.SaveChangesAsync();

        await PurchasePriceService.EnsureAllAsync(_db);   // the purchase price follows the latest received purchase
        if (transaction != null) await transaction.CommitAsync();

        return new AccessoryStockReceiptDto
        {
            PurchaseId = purchase.Id,
            Reference = purchase.Reference,
            SupplierName = supplier,
            Total = total,
            Paid = paid,
            PaymentStatus = purchase.PaymentStatus,
            Lines = priced.Select(p => new AccessoryStockLineDto
            {
                ProductId = p.Product.Id, ProductName = p.Product.ProductName, Quantity = p.Quantity,
                UnitCost = p.Cost, LineTotal = p.Total, InStock = p.Product.Quantity,
            }).ToList(),
        };
    }
}
