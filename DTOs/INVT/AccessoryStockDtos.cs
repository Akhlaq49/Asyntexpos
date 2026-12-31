namespace ReactPosApi.DTOs;

/// <summary>Accessories (chargers, covers, ...) received from a supplier: POST api/accessory-stock/receive</summary>
public class ReceiveAccessoryStockDto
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
    public List<ReceiveAccessoryLineDto> Lines { get; set; } = new();
}

public class ReceiveAccessoryLineDto
{
    public int ProductId { get; set; }
    public int Quantity { get; set; }
    /// <summary>Cost of one piece</summary>
    public decimal UnitCost { get; set; }
    /// <summary>Sale price of one piece (required): becomes the product's sale price</summary>
    public decimal? SalePrice { get; set; }
}

public class AccessoryStockReceiptDto
{
    public int PurchaseId { get; set; }
    public string Reference { get; set; } = string.Empty;
    public string SupplierName { get; set; } = string.Empty;
    public decimal Total { get; set; }
    public decimal Paid { get; set; }
    public string PaymentStatus { get; set; } = string.Empty;
    public List<AccessoryStockLineDto> Lines { get; set; } = new();
}

public class AccessoryStockLineDto
{
    public int ProductId { get; set; }
    public string ProductName { get; set; } = string.Empty;
    public int Quantity { get; set; }
    public decimal UnitCost { get; set; }
    public decimal LineTotal { get; set; }
    /// <summary>Stock of the product after this receipt</summary>
    public int InStock { get; set; }
}

/// <summary>Taking accessories out of stock: which product, how many, and why (required)</summary>
public class WriteOffStockDto
{
    public int ProductId { get; set; }
    public int Quantity { get; set; }
    public string? Reason { get; set; }
}

public class StockWriteOffDto
{
    public int Id { get; set; }
    public int ProductId { get; set; }
    public string ProductName { get; set; } = string.Empty;
    public int Quantity { get; set; }
    /// <summary>The loss: the average purchase cost of the items taken out</summary>
    public decimal Cost { get; set; }
    public int InStock { get; set; }
    public string Reason { get; set; } = string.Empty;
    public DateTime RemovedAt { get; set; }
}
