using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using ReactPosApi.Data;
using ReactPosApi.DTOs;
using ReactPosApi.Models;
using ReactPosApi.Services;
using ReactPosApi.Services.Sync.Desktop;

namespace ReactPosApi.Controllers;

/// <summary>
/// The offline desktop app (Services/SYST/Sync/Desktop): its state, the first start, and the Sync button.
/// Not found on the server.
/// </summary>
[ApiController]
[Route("api/desktop")]
public class DesktopController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly DesktopOptions _options;
    private readonly IServiceProvider _services;

    public DesktopController(AppDbContext db, IOptions<DesktopOptions> options, IServiceProvider services)
    {
        _db = db;
        _options = options.Value;
        _services = services;
    }

    private DesktopSyncService Sync => _services.GetRequiredService<DesktopSyncService>();

    public sealed record SetupDto(string Email, string Password);
    public sealed record SyncDto(string? Password);

    /// <summary>Set up yet? Changes waiting, the one the server refused, the last sync</summary>
    [HttpGet("status")]
    [AllowAnonymous]
    public async Task<IActionResult> Status()
    {
        if (!_options.Enabled) return NotFound();
        var initialized = await DesktopSyncService.GetAsync(_db, DesktopSyncService.KeyInitialized) == "true";
        var waiting = await _db.SyncOutbox.AsNoTracking()
            .Where(o => o.Status == SyncStatus.Pending || o.Status == SyncStatus.Failed).OrderBy(o => o.Id).ToListAsync();
        var last = await DesktopSyncService.GetAsync(_db, DesktopSyncService.KeyLastSync);
        var failed = waiting.FirstOrDefault(o => o.Status == SyncStatus.Failed);
        return Ok(new
        {
            desktop = true,
            initialized,
            waiting = waiting.Count,
            failed = failed == null ? null : DesktopSyncService.FailedOf(failed),
            lastSyncUtc = DateTime.TryParse(last, null, System.Globalization.DateTimeStyles.RoundtripKind, out var t) ? t : (DateTime?)null,
            syncing = Sync.Running,
            serverSignedIn = await Sync.LiveTokenAsync() != null,
            server = _options.LiveApiUrl,
        });
    }

    /// <summary>First start: the shop's data from the server (its email and password), then signed in here</summary>
    [HttpPost("setup")]
    [AllowAnonymous]
    public async Task<IActionResult> Setup(SetupDto dto, CancellationToken ct)
    {
        if (!_options.Enabled) return NotFound();
        if (await Sync.InitializedAsync()) return Conflict(new { message = "This computer is set up already: sign in." });
        if (string.IsNullOrWhiteSpace(dto.Email) || string.IsNullOrEmpty(dto.Password)) return BadRequest(new { message = "Enter the email and password of the web POS." });
        try
        {
            await Sync.SetupAsync(dto.Email.Trim(), dto.Password, ct);
        }
        catch (LiveRefusedException e) { return StatusCode(e.Status is 401 or 403 ? e.Status : StatusCodes.Status502BadGateway, new { message = e.Message }); }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new { message = "The server can't be reached. The first start needs the internet." });
        }

        // signed in here with the same email and password (the users came from the server)
        using var scope = _services.CreateScope();
        var auth = scope.ServiceProvider.GetRequiredService<IAuthService>();
        try { return Ok(await auth.LoginAsync(new LoginDto { Email = dto.Email.Trim(), Password = dto.Password })); }
        catch (Exception e) { return Unauthorized(new { message = e.Message }); }
    }

    /// <summary>
    /// The Sync button: the changes made here to the server, then the server's data here. Uses the server sign-in
    /// kept from the last sign-in; without one (or expired), the user's password signs in again.
    /// </summary>
    [HttpPost("sync")]
    [Authorize]
    public async Task<IActionResult> RunSync(SyncDto dto, CancellationToken ct)
    {
        if (!_options.Enabled) return NotFound();
        var token = await Sync.LiveTokenAsync();
        if (!string.IsNullOrEmpty(dto.Password))
        {
            var email = User.FindFirstValue(ClaimTypes.Email);
            if (string.IsNullOrEmpty(email)) return BadRequest(new { message = "This account has no email." });
            try
            {
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                cts.CancelAfter(TimeSpan.FromSeconds(60));
                token = (await Sync.SignInLiveAsync(email, dto.Password, cts.Token)).Token;
            }
            catch (LiveRefusedException e) { return Ok(new SyncRunResult(SyncOutcome.SignIn, e.Message, 0, 0, null, null)); }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
            {
                return Ok(new SyncRunResult(SyncOutcome.Offline, "The server can't be reached. The changes are kept here and go at the next sync.", 0, 0, null, null));
            }
        }
        if (token == null) return Ok(new SyncRunResult(SyncOutcome.SignIn, "Enter your password to sign in to the server.", 0, 0, null, null));
        return Ok(await Sync.SyncAsync(token, ct));
    }

    /// <summary>A change the server refused is left out: it won't be sent, and the server's data replaces it at the next sync</summary>
    [HttpPost("changes/{id:int}/skip")]
    [Authorize]
    public async Task<IActionResult> Skip(int id)
    {
        if (!_options.Enabled) return NotFound();
        if (Sync.Running) return StatusCode(StatusCodes.Status423Locked, new { message = "A sync is running. Try again in a moment." });
        var op = await _db.SyncOutbox.FirstOrDefaultAsync(o => o.Id == id);
        if (op == null) return NotFound();
        if (op.Status != SyncStatus.Failed) return BadRequest(new { message = "Only a change the server refused can be left out." });
        op.Status = SyncStatus.Skipped;
        await _db.SaveChangesAsync();
        return NoContent();
    }
}
