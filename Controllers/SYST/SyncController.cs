using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ReactPosApi.Data;
using ReactPosApi.Services.Sync;

namespace ReactPosApi.Controllers;

/// <summary>
/// The offline desktop app's sync, server side. Changes arrive at POST api/sync/apply (Services/SYST/Sync/SyncApplyMiddleware.cs);
/// after them the app takes the company's whole data from here and replaces its own with it.
/// </summary>
[Authorize]
[ApiController]
[Route("api/sync")]
public class SyncController : ControllerBase
{
    private readonly AppDbContext _db;
    public SyncController(AppDbContext db) => _db = db;

    /// <summary>The company's data, every table (Services/SYST/Sync/SyncSnapshot.cs)</summary>
    [HttpGet("snapshot")]
    public async Task Snapshot(CancellationToken ct)
    {
        var tenantId = int.Parse(User.FindFirstValue("TenantId")!);
        // not in the middle of a change from another desktop app
        var gate = SyncLocks.Of(tenantId);
        await gate.WaitAsync(ct);
        try
        {
            Response.ContentType = "application/json";
            await SyncSnapshot.ExportAsync(_db, tenantId, Response.Body, ct);
        }
        finally
        {
            gate.Release();
        }
    }
}
