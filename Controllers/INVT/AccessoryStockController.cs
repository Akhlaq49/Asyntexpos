using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ReactPosApi.DTOs;
using ReactPosApi.Services;

namespace ReactPosApi.Controllers;

/// <summary>Accessories Stock In: items without an IMEI received from a supplier by quantity (phones: MobileStockController)</summary>
[Authorize]
[ApiController]
[Route("api/accessory-stock")]
public class AccessoryStockController : ControllerBase
{
    private readonly IAccessoryStockService _service;
    public AccessoryStockController(IAccessoryStockService service) => _service = service;

    /// <summary>Receive accessories from a supplier: adds them to stock and records one Received purchase</summary>
    [HttpPost("receive")]
    public async Task<ActionResult<AccessoryStockReceiptDto>> Receive([FromBody] ReceiveAccessoryStockDto dto)
    {
        try
        {
            return Ok(await _service.ReceiveAsync(dto, User.FindFirstValue(ClaimTypes.Name)));
        }
        catch (BusinessRuleException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    /// <summary>Takes items out of stock for good (reason required): their cost is a loss in the ledger</summary>
    [HttpPost("write-off")]
    public async Task<ActionResult<StockWriteOffDto>> WriteOff([FromBody] WriteOffStockDto dto)
    {
        try
        {
            return Ok(await _service.WriteOffAsync(dto, User.FindFirstValue(ClaimTypes.Name)));
        }
        catch (BusinessRuleException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }
}
