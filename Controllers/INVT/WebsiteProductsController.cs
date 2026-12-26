using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ReactPosApi.DTOs;
using ReactPosApi.Services;

namespace ReactPosApi.Controllers;

/// <summary>Inventory > Website Products: which products the public website lists, and whether it shows their price</summary>
[Authorize]
[ApiController]
[Route("api/website-products")]
public class WebsiteProductsController : ControllerBase
{
    private readonly IWebsiteProductService _service;
    public WebsiteProductsController(IWebsiteProductService service) => _service = service;

    [HttpGet]
    public async Task<ActionResult<List<WebsiteProductDto>>> GetAll() => Ok(await _service.GetAllAsync());

    /// <summary>Show / hide products on the website, or their price</summary>
    [HttpPut]
    public async Task<IActionResult> Update([FromBody] UpdateWebsiteProductsDto dto)
    {
        try
        {
            return Ok(new { updated = await _service.UpdateAsync(dto) });
        }
        catch (BusinessRuleException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }
}
