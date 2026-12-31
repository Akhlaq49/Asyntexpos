using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ReactPosApi.Services;

namespace ReactPosApi.Controllers;

/// <summary>Sales > Warranted items: everything sold with a warranty, from the day of the sale</summary>
[Authorize]
[ApiController]
[Route("api/warranted-items")]
public class WarrantedItemsController : ControllerBase
{
    private readonly IWarrantedItemsService _service;
    public WarrantedItemsController(IWarrantedItemsService service) => _service = service;

    [HttpGet]
    public async Task<IActionResult> List() => Ok(await _service.ListAsync());
}
