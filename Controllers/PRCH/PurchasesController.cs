using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ReactPosApi.Data;
using ReactPosApi.DTOs;
using ReactPosApi.Models;
using ReactPosApi.Services;

namespace ReactPosApi.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize]
public class PurchasesController : ControllerBase
{
    private readonly AppDbContext _context;

    public PurchasesController(AppDbContext context)
    {
        _context = context;
    }

    // GET: api/purchases
    [HttpGet]
    public async Task<ActionResult<IEnumerable<PurchaseDto>>> GetAllPurchases()
    {
        try
        {
            var purchases = await _context.Purchases
                .Include(p => p.Items)
                .OrderByDescending(p => p.Date)
                .ToListAsync();

            var purchaseDtos = purchases.Select(p => MapToPurchaseDto(p)).ToList();
            var phones = await _context.DeviceUnits.Where(u => u.PurchaseId != null)
                .GroupBy(u => u.PurchaseId!.Value).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count);
            foreach (var d in purchaseDtos) d.MobileUnits = phones.GetValueOrDefault(d.Id);
            return Ok(purchaseDtos);
        }
        catch (Exception ex)
        {
            return BadRequest(new { error = ex.Message });
        }
    }

    // GET: api/purchases/:id
    [HttpGet("{id}")]
    public async Task<ActionResult<PurchaseDto>> GetPurchaseById(int id)
    {
        try
        {
            var purchase = await _context.Purchases
                .Include(p => p.Items)
                .FirstOrDefaultAsync(p => p.Id == id);

            if (purchase == null)
                return NotFound(new { error = "Purchase not found" });

            return Ok(MapToPurchaseDto(purchase));
        }
        catch (Exception ex)
        {
            return BadRequest(new { error = ex.Message });
        }
    }

    // POST: api/purchases
    [HttpPost]
    public async Task<ActionResult<PurchaseDto>> CreatePurchase([FromBody] CreatePurchaseDto dto)
    {
        using var transaction = await _context.Database.BeginTransactionAsync();
        try
        {
            if (!ModelState.IsValid)
                return BadRequest(ModelState);
            var invalid = Normalize(dto.Items, dto.OrderTax, dto.Shipping, dto.Discount, dto.Paid, out var total);
            if (invalid != null) return BadRequest(new { error = invalid, message = invalid });

            var purchase = new Purchase
            {
                SupplierName = dto.SupplierName,
                SupplierRef = dto.SupplierRef,
                Reference = dto.Reference,
                Date = dto.Date,
                Status = dto.Status,
                OrderTax = dto.OrderTax,
                Discount = dto.Discount,
                Shipping = dto.Shipping,
                Total = total,
                Paid = dto.Paid,
                Notes = dto.Notes,
                PaymentStatus = PurchasePaymentRules.Status(dto.Paid, total),
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow,
            };

            _context.Purchases.Add(purchase);
            await _context.SaveChangesAsync();

            // the amount paid when the purchase is entered is its first payment record (shown under Transactions)
            if (dto.Paid > 0)
                _context.PurchasePayments.Add(new PurchasePayment
                {
                    PurchaseId = purchase.Id, Type = PurchasePaymentType.Payment, Amount = dto.Paid, Method = Method(dto.PaymentMethod),
                    Reference = $"{purchase.Reference}-P1", Date = dto.Date, Notes = "Paid when the purchase was recorded",
                    CreatedBy = User.FindFirstValue(ClaimTypes.Name), CreatedAt = DateTime.UtcNow,
                });
            await _context.SaveChangesAsync();

            // Add line items and sync inventory
            if (dto.Items != null && dto.Items.Count > 0)
            {
                foreach (var itemDto in dto.Items)
                {
                    var item = new PurchaseItem
                    {
                        PurchaseId = purchase.Id,
                        ProductId = itemDto.ProductId,
                        ProductName = itemDto.ProductName,
                        Quantity = itemDto.Quantity,
                        PurchasePrice = itemDto.PurchasePrice,
                        Discount = itemDto.Discount,
                        TaxPercentage = itemDto.TaxPercentage,
                        TaxAmount = itemDto.TaxAmount,
                        UnitCost = itemDto.UnitCost,
                        TotalCost = itemDto.TotalCost,
                        CreatedAt = DateTime.UtcNow
                    };
                    _context.PurchaseItems.Add(item);

                    // Sync inventory: increase product quantity when purchase is Received
                    if (dto.Status == "Received" && itemDto.ProductId.HasValue)
                    {
                        var product = await _context.Products.FindAsync(itemDto.ProductId.Value);
                        if (product != null)
                        {
                            product.Quantity += (int)itemDto.Quantity;
                            product.UpdatedAt = DateTime.UtcNow;
                        }
                    }
                }
                await _context.SaveChangesAsync();
            }

            await PurchasePriceService.EnsureAllAsync(_context);   // purchase prices follow the latest received purchase
            await transaction.CommitAsync();

            // Re-fetch with items included
            var createdPurchase = await _context.Purchases
                .Include(p => p.Items)
                .FirstOrDefaultAsync(p => p.Id == purchase.Id);

            return CreatedAtAction(nameof(GetPurchaseById), new { id = purchase.Id }, 
                MapToPurchaseDto(createdPurchase!));
        }
        catch (Exception ex)
        {
            await transaction.RollbackAsync();
            return BadRequest(new { error = ex.Message });
        }
    }

    // PUT: api/purchases/:id
    [HttpPut("{id}")]
    public async Task<IActionResult> UpdatePurchase(int id, [FromBody] UpdatePurchaseDto dto)
    {
        using var transaction = await _context.Database.BeginTransactionAsync();
        try
        {
            var purchase = await _context.Purchases
                .Include(p => p.Items)
                .FirstOrDefaultAsync(p => p.Id == id);

            if (purchase == null)
                return NotFound(new { error = "Purchase not found" });

            if (purchase.PurchaseOrderId.HasValue)
                return Conflict(new { error = "This purchase was created by receiving a purchase order (no longer used) and can't be edited." });

            // phones received with Mobile Stock In: each line is one phone with its serial / IMEI
            if (await _context.DeviceUnits.AnyAsync(u => u.PurchaseId == purchase.Id))
                return Conflict(new { error = "These phones were received with Mobile Stock In, so the purchase can't be edited. Delete it (while the phones are still in stock) and receive them again." });

            // goods from this purchase have been sent back: changing it would break the returns' quantities and credits
            var returnRefs = await _context.PurchaseReturns.Where(r => r.PurchaseId == purchase.Id).Select(r => r.Reference).ToListAsync();
            if (returnRefs.Count > 0)
                return Conflict(new { error = $"Goods from this purchase have been returned ({string.Join(", ", returnRefs)}). Delete the return(s) first." });

            if (!ModelState.IsValid)
                return BadRequest(ModelState);
            var invalid = Normalize(dto.Items, dto.OrderTax, dto.Shipping, dto.Discount, dto.Paid, out var total);
            if (invalid != null) return BadRequest(new { error = invalid, message = invalid });

            var oldStatus = purchase.Status;
            var oldItems = purchase.Items?.ToList() ?? new List<PurchaseItem>();

            // Revert inventory for old "Received" items
            if (oldStatus == "Received")
            {
                foreach (var oldItem in oldItems)
                {
                    if (oldItem.ProductId.HasValue)
                    {
                        var product = await _context.Products.FindAsync(oldItem.ProductId.Value);
                        if (product != null)
                        {
                            product.Quantity -= (int)oldItem.Quantity;
                            product.UpdatedAt = DateTime.UtcNow;
                        }
                    }
                }
            }

            purchase.SupplierName = dto.SupplierName;
            purchase.SupplierRef = dto.SupplierRef;
            purchase.Reference = dto.Reference;
            purchase.Date = dto.Date;
            purchase.Status = dto.Status;
            purchase.OrderTax = dto.OrderTax;
            purchase.Discount = dto.Discount;
            purchase.Shipping = dto.Shipping;
            purchase.Total = total;
            // a changed Paid amount is recorded as an extra payment or a refund, so the history stays complete
            var paidRecords = await _context.PurchasePayments.Where(p => p.PurchaseId == purchase.Id).ToListAsync();
            var paidDiff = dto.Paid - PurchasePaymentRules.NetPaid(paidRecords);
            if (paidDiff != 0)
                _context.PurchasePayments.Add(new PurchasePayment
                {
                    PurchaseId = purchase.Id, PurchaseOrderId = purchase.PurchaseOrderId,
                    Type = paidDiff > 0 ? PurchasePaymentType.Payment : PurchasePaymentType.Refund, Amount = Math.Abs(paidDiff),
                    Method = Method(dto.PaymentMethod), Reference = $"{dto.Reference}-{(paidDiff > 0 ? "P" : "RF")}{paidRecords.Count + 1}",
                    Date = DateTime.UtcNow, Notes = "Paid amount changed when the purchase was edited",
                    CreatedBy = User.FindFirstValue(ClaimTypes.Name), CreatedAt = DateTime.UtcNow,
                });
            purchase.Paid = dto.Paid;
            purchase.Notes = dto.Notes;
            purchase.PaymentStatus = PurchasePaymentRules.Status(dto.Paid, total);
            purchase.UpdatedAt = DateTime.UtcNow;

            // Remove old line items
            _context.PurchaseItems.RemoveRange(oldItems);

            // Add new line items and sync inventory
            if (dto.Items != null && dto.Items.Count > 0)
            {
                foreach (var itemDto in dto.Items)
                {
                    var item = new PurchaseItem
                    {
                        PurchaseId = id,
                        ProductId = itemDto.ProductId,
                        ProductName = itemDto.ProductName,
                        Quantity = itemDto.Quantity,
                        PurchasePrice = itemDto.PurchasePrice,
                        Discount = itemDto.Discount,
                        TaxPercentage = itemDto.TaxPercentage,
                        TaxAmount = itemDto.TaxAmount,
                        UnitCost = itemDto.UnitCost,
                        TotalCost = itemDto.TotalCost,
                        CreatedAt = DateTime.UtcNow
                    };
                    _context.PurchaseItems.Add(item);

                    // Sync inventory: increase product quantity if new status is Received
                    if (dto.Status == "Received" && itemDto.ProductId.HasValue)
                    {
                        var product = await _context.Products.FindAsync(itemDto.ProductId.Value);
                        if (product != null)
                        {
                            product.Quantity += (int)itemDto.Quantity;
                            product.UpdatedAt = DateTime.UtcNow;
                        }
                    }
                }
            }

            _context.Purchases.Update(purchase);
            await _context.SaveChangesAsync();
            await PurchasePriceService.EnsureAllAsync(_context);   // purchase prices follow the latest received purchase
            await transaction.CommitAsync();

            // Re-fetch with items
            var updatedPurchase = await _context.Purchases
                .Include(p => p.Items)
                .FirstOrDefaultAsync(p => p.Id == id);

            return Ok(new 
            { 
                message = "Purchase updated successfully", 
                purchase = MapToPurchaseDto(updatedPurchase!) 
            });
        }
        catch (Exception ex)
        {
            await transaction.RollbackAsync();
            return BadRequest(new { error = ex.Message });
        }
    }

    // DELETE: api/purchases/:id
    [HttpDelete("{id}")]
    public async Task<IActionResult> DeletePurchase(int id)
    {
        using var transaction = await _context.Database.BeginTransactionAsync();
        try
        {
            var purchase = await _context.Purchases
                .Include(p => p.Items)
                .FirstOrDefaultAsync(p => p.Id == id);

            if (purchase == null)
                return NotFound(new { error = "Purchase not found" });

            if (purchase.PurchaseOrderId.HasValue)
                return Conflict(new { error = "This purchase was created by receiving a purchase order (no longer used) and can't be deleted." });

            // goods from this purchase have been sent back: changing it would break the returns' quantities and credits
            var returnRefs = await _context.PurchaseReturns.Where(r => r.PurchaseId == purchase.Id).Select(r => r.Reference).ToListAsync();
            if (returnRefs.Count > 0)
                return Conflict(new { error = $"Goods from this purchase have been returned ({string.Join(", ", returnRefs)}). Delete the return(s) first." });

            // phones received with Mobile Stock In leave with it - only while none of them is sold
            var phones = await DeviceUnitService.UnitsOfPurchaseAsync(_context, purchase.Id);
            if (phones.Any(u => u.Status != DeviceUnitStatus.InStock))
                return Conflict(new { error = "Some phones from this purchase are already sold or returned, so it can't be deleted." });
            _context.DeviceUnits.RemoveRange(phones);

            // Revert inventory if purchase was Received
            if (purchase.Status == "Received" && purchase.Items != null)
            {
                foreach (var item in purchase.Items)
                {
                    if (item.ProductId.HasValue)
                    {
                        var product = await _context.Products.FindAsync(item.ProductId.Value);
                        if (product != null)
                        {
                            product.Quantity -= (int)item.Quantity;
                            if (product.Quantity < 0) product.Quantity = 0;
                            product.UpdatedAt = DateTime.UtcNow;
                        }
                    }
                }
            }

            // Delete related items
            if (purchase.Items != null)
                _context.PurchaseItems.RemoveRange(purchase.Items);

            // its payment records go with it (their ledger entries too): money paid directly on it is no longer
            // counted as paid out; a share of a payment on account goes back to that payment's advance
            var payments = await _context.PurchasePayments.Where(p => p.PurchaseId == purchase.Id).ToListAsync();
            _context.PurchasePayments.RemoveRange(payments);

            _context.Purchases.Remove(purchase);
            await _context.SaveChangesAsync();
            await PurchasePriceService.EnsureAllAsync(_context);   // purchase prices follow the latest received purchase
            await transaction.CommitAsync();

            return Ok(new { message = "Purchase deleted successfully" });
        }
        catch (Exception ex)
        {
            await transaction.RollbackAsync();
            return BadRequest(new { error = ex.Message });
        }
    }

    private static string Method(string? method) =>
        string.IsNullOrWhiteSpace(method) || method.Trim() == PurchasePaymentRules.ReturnCredit ? "Cash" : method.Trim()[..Math.Min(30, method.Trim().Length)];

    /// <summary>
    /// The line costs and the total are worked out here, not taken from the browser (same formula as the purchase
    /// screens): tax per unit = price x tax%, unit cost = price + tax - discount per unit, line = unit cost x quantity,
    /// total = lines + order tax + shipping - discount. Returns the problem, or null when the purchase is fine.
    /// </summary>
    private static string? Normalize(List<CreatePurchaseItemDto>? items, decimal orderTax, decimal shipping, decimal discount, decimal paid, out decimal total)
    {
        total = 0;
        if (orderTax < 0 || shipping < 0 || discount < 0) return "Order tax, shipping and discount can't be negative.";
        if (paid < 0) return "The amount paid can't be negative.";
        decimal lines = 0;
        foreach (var i in items ?? new List<CreatePurchaseItemDto>())
        {
            var name = string.IsNullOrWhiteSpace(i.ProductName) ? "A line" : i.ProductName;
            if (i.Quantity <= 0) return $"{name}: quantity must be more than 0.";
            if (i.ProductId.HasValue && i.Quantity != Math.Floor(i.Quantity)) return $"{name}: enter a whole quantity.";
            if (i.PurchasePrice < 0 || i.Discount < 0 || i.TaxPercentage < 0) return $"{name}: price, discount and tax can't be negative.";
            i.TaxAmount = Math.Round(i.PurchasePrice * i.TaxPercentage / 100, 2);
            i.UnitCost = Math.Max(0, Math.Round(i.PurchasePrice + i.TaxAmount - i.Discount, 2));
            i.TotalCost = Math.Round(i.UnitCost * i.Quantity, 2);
            lines += i.TotalCost;
        }
        total = Math.Max(0, Math.Round(lines + orderTax + shipping - discount, 2));
        return null;
    }

    private PurchaseDto MapToPurchaseDto(Purchase purchase)
    {
        var items = purchase.Items?.Select(i => new PurchaseItemDto
        {
            Id = i.Id,
            ProductId = i.ProductId,
            ProductName = i.ProductName,
            Quantity = i.Quantity,
            PurchasePrice = i.PurchasePrice,
            Discount = i.Discount,
            TaxPercentage = i.TaxPercentage,
            TaxAmount = i.TaxAmount,
            UnitCost = i.UnitCost,
            TotalCost = i.TotalCost
        }).ToList() ?? new List<PurchaseItemDto>();

        return new PurchaseDto
        {
            Id = purchase.Id,
            SupplierName = purchase.SupplierName,
            SupplierRef = purchase.SupplierRef,
            Reference = purchase.Reference,
            Date = purchase.Date,
            Status = purchase.Status,
            PaymentStatus = purchase.PaymentStatus,
            OrderTax = purchase.OrderTax,
            Discount = purchase.Discount,
            Shipping = purchase.Shipping,
            Total = purchase.Total,
            Paid = purchase.Paid,
            Notes = purchase.Notes,
            PurchaseOrderId = purchase.PurchaseOrderId,
            Items = items,
            CreatedAt = purchase.CreatedAt,
            UpdatedAt = purchase.UpdatedAt
        };
    }
}

