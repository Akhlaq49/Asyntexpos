using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ReactPosApi.Data;
using ReactPosApi.DTOs;
using ReactPosApi.Services;

namespace ReactPosApi.Controllers;

/// <summary>
/// Suppliers' accounts and payments on account: pay a supplier a lump sum that is split over the unpaid bills
/// (oldest first, or as chosen); what is left is an advance used on later bills.
/// </summary>
[Authorize]
[ApiController]
[Route("api/supplier-payments")]
public class SupplierPaymentsController : ControllerBase
{
    private readonly SupplierAccountService _service;
    public SupplierPaymentsController(AppDbContext db) => _service = new SupplierAccountService(db);

    /// <summary>Every supplier's balance (most owed first)</summary>
    [HttpGet("balances")]
    public async Task<ActionResult<List<SupplierBalanceDto>>> Balances() => Ok(await _service.BalancesAsync());

    /// <summary>One supplier: balance, unpaid bills and payments on account</summary>
    [HttpGet("account")]
    public async Task<ActionResult<SupplierAccountDto>> Account([FromQuery] string supplier)
    {
        if (string.IsNullOrWhiteSpace(supplier)) return BadRequest(new { message = "Select a supplier." });
        return Ok(await _service.AccountAsync(supplier));
    }

    [HttpPost]
    public Task<ActionResult<SupplierAccountDto>> Pay([FromBody] SaveSupplierPaymentDto dto)
        => Run(async () => await _service.PayAsync(dto, User.FindFirstValue(ClaimTypes.Name)));

    /// <summary>Use the supplier's advance on the unpaid bills, oldest first</summary>
    [HttpPost("apply-advance")]
    public Task<ActionResult<SupplierAccountDto>> ApplyAdvance([FromQuery] string supplier)
        => Run(async () => await _service.ApplyAdvanceAsync(supplier ?? "", User.FindFirstValue(ClaimTypes.Name)));

    /// <summary>Remove a payment made by mistake; the bills it paid are owed again</summary>
    [HttpDelete("{id:int}")]
    public Task<ActionResult<SupplierAccountDto>> Void(int id) => Run(() => _service.VoidAsync(id));

    private async Task<ActionResult<SupplierAccountDto>> Run(Func<Task<SupplierAccountDto?>> action)
    {
        try
        {
            var result = await action();
            return result == null ? NotFound() : Ok(result);
        }
        catch (PurchaseOrderException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }
}
