using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ReactPosApi.DTOs;
using ReactPosApi.Services;

namespace ReactPosApi.Controllers;

/// <summary>
/// Mobile Stock In: phones are received one by one, read from the phone over USB by the POS (in the browser, WebUSB),
/// and kept as single units with their serial / IMEI. Replaces purchase orders for buying stock.
/// </summary>
[Authorize]
[ApiController]
[Route("api/mobile-stock")]
public class MobileStockController : ControllerBase
{
    private readonly IDeviceUnitService _service;
    public MobileStockController(IDeviceUnitService service) => _service = service;

    /// <summary>Phones in stock / sold / returned / removed (status: InStock, Sold, Returned, Removed)</summary>
    [HttpGet("units")]
    public async Task<ActionResult<List<DeviceUnitDto>>> Units([FromQuery] string? status, [FromQuery] string? search, [FromQuery] int? productId)
        => Ok(await _service.ListAsync(status, search, productId));

    /// <summary>The unit with this serial or IMEI (the one in stock first), or 204 when the phone is new to the shop</summary>
    [HttpGet("lookup")]
    public async Task<ActionResult<DeviceUnitDto>> Lookup([FromQuery] string? serial, [FromQuery] string? imei)
    {
        var unit = await _service.FindAsync(serial, imei);
        return unit == null ? NoContent() : Ok(unit);
    }

    /// <summary>The product a phone with these specs is added to, or 204 when a new product will be made</summary>
    [HttpGet("match")]
    public async Task<ActionResult<MobileProductMatchDto>> Match([FromQuery] string? brand, [FromQuery] string? model, [FromQuery] int? ramGb, [FromQuery] int? storageGb)
    {
        var match = await _service.MatchAsync(brand, model, ramGb, storageGb);
        return match == null ? NoContent() : Ok(match);
    }

    /// <summary>Takes a phone in stock out of stock for good (reason required): its purchase cost is a loss in the ledger</summary>
    [HttpPost("units/{id:int}/remove")]
    public async Task<ActionResult<DeviceUnitDto>> Remove(int id, [FromBody] RemoveFromStockDto dto)
    {
        try
        {
            return Ok(await _service.RemoveFromStockAsync(id, dto.Reason, User.FindFirstValue(ClaimTypes.Name)));
        }
        catch (BusinessRuleException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    /// <summary>Receive phones from a supplier: adds them to stock and records one Received purchase</summary>
    [HttpPost("receive")]
    public async Task<ActionResult<MobileStockReceiptDto>> Receive([FromBody] ReceiveMobileStockDto dto)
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
}
