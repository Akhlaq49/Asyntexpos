using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ReactPosApi.DTOs;
using ReactPosApi.Services;

namespace ReactPosApi.Controllers;

[Authorize]
[ApiController]
[Route("api/products")]
public class ProductsController : ControllerBase
{
    private readonly IProductService _service;
    public ProductsController(IProductService service) => _service = service;

    [HttpGet]
    public async Task<IActionResult> GetAll([FromQuery] int? page, [FromQuery] int? pageSize, [FromQuery] string? search)
    {
        if (page.HasValue)
        {
            var query = new PaginationQuery { Page = page.Value, PageSize = pageSize ?? 10, Search = search };
            return Ok(await _service.GetAllPagedAsync(query));
        }
        return Ok(await _service.GetAllAsync());
    }

    [HttpGet("{id}")]
    public async Task<ActionResult<ProductDto>> GetById(int id)
    {
        var dto = await _service.GetByIdAsync(id);
        if (dto == null) return NotFound();
        return Ok(dto);
    }

    [HttpPost]
    public async Task<ActionResult<ProductDto>> Create([FromForm] ProductFormModel form)
    {
        var result = await _service.CreateAsync(form);
        return CreatedAtAction(nameof(GetById), new { id = result.Id }, result);
    }

    [HttpPut("{id}")]
    public async Task<ActionResult<ProductDto>> Update(int id, [FromForm] ProductFormModel form)
    {
        var result = await _service.UpdateAsync(id, form);
        if (result == null) return NotFound();
        return Ok(result);
    }

    [HttpDelete("{id}")]
    public async Task<IActionResult> Delete(int id)
    {
        bool success; string? error;
        try { (success, error) = await _service.DeleteAsync(id); }
        catch (Microsoft.EntityFrameworkCore.DbUpdateException)
        {
            return Conflict(new { message = "This product is still used (phones received into stock, or an old purchase order), so it can't be deleted." });
        }
        if (error != null) return Conflict(new { message = error });
        if (!success) return NotFound();
        return NoContent();
    }
}

// Form model for multipart binding
public class ProductFormModel
{
    public string? ProductName { get; set; }
    public string? Slug { get; set; }
    public string? Sku { get; set; }
    public string? SellingType { get; set; }
    public string? Category { get; set; }
    public string? Brand { get; set; }
    public string? Color { get; set; }
    public string? Model { get; set; }
    public string? Unit { get; set; }
    public string? BarcodeSymbology { get; set; }
    public string? ItemBarcode { get; set; }
    public string? Description { get; set; }
    public string? ProductType { get; set; }
    public int Quantity { get; set; }
    public decimal Price { get; set; }
    public string? TaxType { get; set; }
    public string? Tax { get; set; }
    /// <summary>JSON list of AppliedTaxDto (tax types + percent); amounts are calculated from Price</summary>
    public string? TaxesJson { get; set; }
    public string? DiscountType { get; set; }
    public decimal DiscountValue { get; set; }
    public int QuantityAlert { get; set; }
    public string? Warranty { get; set; }
    public string? Manufacturer { get; set; }
    public string? ManufacturedDate { get; set; }
    public string? ExpiryDate { get; set; }
    public List<IFormFile>? Images { get; set; }
    /* mobile phone specs (blank = not a phone / not known) */
    public bool IsMobileDevice { get; set; }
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
}
