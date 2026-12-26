using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Cors;
using Microsoft.AspNetCore.Mvc;
using ReactPosApi.DTOs;
using ReactPosApi.Services;

namespace ReactPosApi.Controllers;

/// <summary>
/// The public website's inventory: no sign-in, read only. Buying is by WhatsApp from the website, so there is no cart
/// or order here. The shop whose stock is shown is fixed by Storefront:TenantId in appsettings.
/// </summary>
[AllowAnonymous]
[EnableCors("Storefront")]
[ApiController]
[Route("api/storefront")]
public class StorefrontController : ControllerBase
{
    private readonly IStorefrontService _service;
    public StorefrontController(IStorefrontService service) => _service = service;

    /// <summary>Everything in stock, newest first</summary>
    [HttpGet("items")]
    [ResponseCache(Duration = 30, Location = ResponseCacheLocation.Any)]
    public async Task<ActionResult<List<StorefrontItemDto>>> Items() => Ok(await _service.GetItemsAsync());

    /// <summary>One item in stock (404 once it is sold out)</summary>
    [HttpGet("items/{id:int}")]
    public async Task<ActionResult<StorefrontItemDto>> Item(int id)
    {
        var item = await _service.GetItemAsync(id);
        return item == null ? NotFound(new { message = "This item is no longer in stock." }) : Ok(item);
    }
}
