using System.Security.Claims;
using CafeManagement.Application.DTOs;
using CafeManagement.Application.Services;
using CafeManagement.Core.Entities;
using CafeManagement.Core.Interfaces;
using CafeManagement.Server.Hubs;
using CafeManagement.Server.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;

namespace CafeManagement.Server.Controllers;

[ApiController]
[Route("api/restrictions")]
[Authorize(Roles = "Admin,Operator")]
public sealed class RestrictionsController : ControllerBase
{
    private readonly IApplicationDbContext _context;
    private readonly IHubContext<CafeManagementHub, ICafeManagementHubClient> _hubContext;
    private readonly ClientRestrictionStatusStore _statusStore;
    private readonly IRestrictionPolicyService _policyService;
    private readonly ILogger<RestrictionsController> _logger;

    public RestrictionsController(
        IApplicationDbContext context,
        IHubContext<CafeManagementHub, ICafeManagementHubClient> hubContext,
        ClientRestrictionStatusStore statusStore,
        IRestrictionPolicyService policyService,
        ILogger<RestrictionsController> logger)
    {
        _context = context;
        _hubContext = hubContext;
        _statusStore = statusStore;
        _policyService = policyService;
        _logger = logger;
    }

    [HttpGet("rules")]
    public async Task<ActionResult<IReadOnlyList<RestrictionRuleDto>>> GetRules(
        CancellationToken cancellationToken)
    {
        var rules = await _context.RestrictionRules.AsNoTracking()
            .OrderBy(rule => rule.Type)
            .ThenBy(rule => rule.Value)
            .Select(rule => new RestrictionRuleDto
            {
                Id = rule.Id,
                Type = rule.Type,
                Value = rule.Value,
                ClientId = rule.ClientId,
                ClientName = rule.ClientId.HasValue
                    ? _context.Clients.Where(client => client.Id == rule.ClientId.Value)
                        .Select(client => client.Name).FirstOrDefault()
                    : null,
                IsEnabled = rule.IsEnabled,
                CreatedAt = rule.CreatedAt,
                UpdatedAt = rule.UpdatedAt
            })
            .ToListAsync(cancellationToken);

        return Ok(rules);
    }

    [HttpGet("clients")]
    public async Task<ActionResult<IReadOnlyList<RestrictionClientDto>>> GetClients(
        CancellationToken cancellationToken)
    {
        var clients = await _context.Clients.AsNoTracking()
            .OrderBy(client => client.Name)
            .Select(client => new RestrictionClientDto
            {
                Id = client.Id,
                Name = client.Name,
                IsOnline = client.Status != Core.Enums.ClientStatus.Offline
            })
            .ToListAsync(cancellationToken);

        return Ok(clients);
    }

    [HttpGet("status")]
    public async Task<ActionResult<IReadOnlyList<ClientRestrictionStatusDto>>> GetEnforcementStatus(
        CancellationToken cancellationToken)
    {
        var clients = await _context.Clients.AsNoTracking()
            .OrderBy(c => c.Name)
            .ToListAsync(cancellationToken);

        var statuses = new List<ClientRestrictionStatusDto>();
        foreach (var client in clients)
        {
            var isOnline = client.Status != Core.Enums.ClientStatus.Offline;
            var report = _statusStore.GetStatus(client.Id);

            var dto = new ClientRestrictionStatusDto
            {
                ClientId = client.Id,
                ClientName = client.Name,
                IsOnline = isOnline,
                PolicyVersion = report?.PolicyVersion ?? 0,
                AppliedWebsitesCount = report?.AppliedWebsitesCount ?? 0,
                AppliedAppsCount = report?.AppliedAppsCount ?? 0,
                WindowsEdition = !string.IsNullOrWhiteSpace(report?.WindowsEdition) ? report.WindowsEdition : "-",
                BrowserEnforcement = !string.IsNullOrWhiteSpace(report?.BrowserEnforcement)
                    ? report.BrowserEnforcement
                    : (isOnline ? "Menunggu sinkronisasi" : "-"),
                AppEnforcement = !string.IsNullOrWhiteSpace(report?.AppEnforcement)
                    ? report.AppEnforcement
                    : (isOnline ? "Menunggu sinkronisasi" : "-"),
                Status = report != null
                    ? (report.IsSuccess ? "Diterapkan" : "Gagal")
                    : (isOnline ? "Tersambung (belum lapor)" : "Offline"),
                Message = report?.Message,
                LastReportedAt = report?.AppliedAt
            };
            statuses.Add(dto);
        }

        return Ok(statuses);
    }

    [HttpPost("sync")]
    public async Task<ActionResult> SyncRestrictions(CancellationToken cancellationToken)
    {
        var clients = await _context.Clients.AsNoTracking().ToListAsync(cancellationToken);
        int count = 0;

        foreach (var client in clients)
        {
            var snapshot = await _policyService.BuildSnapshotForClientAsync(client.Id, cancellationToken);
            await _hubContext.Clients.Group($"Client_{client.Id}").ApplyRestrictions(snapshot);
            count++;
        }

        _logger.LogInformation("Restrictions synced to {Count} client groups by {User}", count, User.Identity?.Name);
        return Ok(new { message = $"Kebijakan pembatasan berhasil dikirim ke {count} komputer.", syncedCount = count });
    }

    [HttpPost("rollback")]
    public async Task<ActionResult> RollbackRestrictions(CancellationToken cancellationToken)
    {
        var activeRules = await _context.RestrictionRules
            .Where(r => r.IsEnabled)
            .ToListAsync(cancellationToken);

        var now = DateTime.UtcNow;
        foreach (var rule in activeRules)
        {
            rule.IsEnabled = false;
            rule.UpdatedAt = now;
        }
        await _context.SaveChangesAsync(cancellationToken);

        var emptySnapshot = await _policyService.BuildEmptySnapshotAsync();
        await _hubContext.Clients.All.ApplyRestrictions(emptySnapshot);

        _logger.LogWarning("Restrictions rollback executed by {User}. {Count} rules disabled.", User.Identity?.Name, activeRules.Count);
        return Ok(new { message = $"Rollback berhasil. {activeRules.Count} aturan dinonaktifkan dan pembatasan pada seluruh komputer telah dibersihkan." });
    }

    [HttpPost("rules")]
    public async Task<ActionResult<RestrictionRuleDto>> CreateRule(
        [FromBody] SaveRestrictionRuleRequest request,
        CancellationToken cancellationToken)
    {
        if (!RestrictionRuleValidator.TryNormalize(request.Type, request.Value, out var value, out var error))
            return BadRequest(new { message = error });

        if (!await IsValidClientAsync(request.ClientId, cancellationToken))
            return BadRequest(new { message = "The selected computer does not exist." });

        if (await RuleExistsAsync(request.Type, value, request.ClientId, null, cancellationToken))
            return Conflict(new { message = "This rule already exists for the selected target." });

        var now = DateTime.UtcNow;
        var rule = new RestrictionRule
        {
            Type = request.Type,
            Value = value,
            ClientId = request.ClientId,
            IsEnabled = request.IsEnabled,
            CreatedByUserId = GetCurrentUserId(),
            CreatedAt = now,
            UpdatedAt = now
        };

        _context.RestrictionRules.Add(rule);
        await _context.SaveChangesAsync(cancellationToken);
        _logger.LogInformation("Restriction rule {RuleId} created by {Username}", rule.Id, User.Identity?.Name);

        // Auto-push updated policy
        await PushPolicyToClientsAsync(rule.ClientId, cancellationToken);

        return CreatedAtAction(nameof(GetRules), new { id = rule.Id }, ToDto(rule));
    }

    [HttpPut("rules/{id:int}")]
    public async Task<ActionResult<RestrictionRuleDto>> UpdateRule(
        int id,
        [FromBody] SaveRestrictionRuleRequest request,
        CancellationToken cancellationToken)
    {
        var rule = await _context.RestrictionRules.FirstOrDefaultAsync(item => item.Id == id, cancellationToken);
        if (rule == null)
            return NotFound();

        if (!RestrictionRuleValidator.TryNormalize(request.Type, request.Value, out var value, out var error))
            return BadRequest(new { message = error });

        if (!await IsValidClientAsync(request.ClientId, cancellationToken))
            return BadRequest(new { message = "The selected computer does not exist." });

        if (await RuleExistsAsync(request.Type, value, request.ClientId, id, cancellationToken))
            return Conflict(new { message = "This rule already exists for the selected target." });

        var previousClientId = rule.ClientId;
        rule.Type = request.Type;
        rule.Value = value;
        rule.ClientId = request.ClientId;
        rule.IsEnabled = request.IsEnabled;
        rule.UpdatedAt = DateTime.UtcNow;
        await _context.SaveChangesAsync(cancellationToken);
        _logger.LogInformation("Restriction rule {RuleId} updated by {Username}", rule.Id, User.Identity?.Name);

        // Auto-push updated policy to current and previous client if changed
        await PushPolicyToClientsAsync(rule.ClientId, cancellationToken);
        if (previousClientId.HasValue && previousClientId != rule.ClientId)
        {
            await PushPolicyToClientsAsync(previousClientId, cancellationToken);
        }

        return Ok(ToDto(rule));
    }

    [HttpDelete("rules/{id:int}")]
    public async Task<IActionResult> DeleteRule(
        int id,
        [FromQuery] bool permanent = false,
        CancellationToken cancellationToken = default)
    {
        var rule = await _context.RestrictionRules.FirstOrDefaultAsync(item => item.Id == id, cancellationToken);
        if (rule == null)
            return NotFound();

        var clientId = rule.ClientId;
        if (permanent)
        {
            _context.RestrictionRules.Remove(rule);
            await _context.SaveChangesAsync(cancellationToken);
            _logger.LogInformation("Restriction rule {RuleId} permanently deleted by {Username}", id, User.Identity?.Name);
        }
        else
        {
            rule.IsEnabled = false;
            rule.UpdatedAt = DateTime.UtcNow;
            await _context.SaveChangesAsync(cancellationToken);
            _logger.LogInformation("Restriction rule {RuleId} disabled by {Username}", rule.Id, User.Identity?.Name);
        }

        // Auto-push updated policy
        await PushPolicyToClientsAsync(clientId, cancellationToken);

        return NoContent();
    }

    [HttpDelete("rules/{id:int}/permanent")]
    public async Task<IActionResult> DeleteRulePermanent(int id, CancellationToken cancellationToken)
    {
        return await DeleteRule(id, permanent: true, cancellationToken);
    }

    [HttpPost("rules/{id:int}/enable")]
    public async Task<IActionResult> EnableRule(int id, CancellationToken cancellationToken)
    {
        var rule = await _context.RestrictionRules.FirstOrDefaultAsync(item => item.Id == id, cancellationToken);
        if (rule == null)
            return NotFound();

        rule.IsEnabled = true;
        rule.UpdatedAt = DateTime.UtcNow;
        await _context.SaveChangesAsync(cancellationToken);
        _logger.LogInformation("Restriction rule {RuleId} re-enabled by {Username}", rule.Id, User.Identity?.Name);

        await PushPolicyToClientsAsync(rule.ClientId, cancellationToken);

        return Ok(ToDto(rule));
    }

    [HttpDelete("rules")]
    public async Task<IActionResult> DeleteRules(
        [FromQuery] bool onlyDisabled = false,
        CancellationToken cancellationToken = default)
    {
        var query = _context.RestrictionRules.AsQueryable();
        if (onlyDisabled)
        {
            query = query.Where(r => !r.IsEnabled);
        }

        var rulesToDelete = await query.ToListAsync(cancellationToken);
        if (rulesToDelete.Count == 0)
        {
            return Ok(new { message = "Tidak ada aturan yang dihapus.", deletedCount = 0 });
        }

        var affectedClientIds = rulesToDelete.Select(r => r.ClientId).Distinct().ToList();

        _context.RestrictionRules.RemoveRange(rulesToDelete);
        await _context.SaveChangesAsync(cancellationToken);

        _logger.LogInformation("Deleted {Count} restriction rules (onlyDisabled={OnlyDisabled}) by {Username}",
            rulesToDelete.Count, onlyDisabled, User.Identity?.Name);

        if (affectedClientIds.Contains(null) || !onlyDisabled)
        {
            await PushPolicyToClientsAsync(null, cancellationToken);
        }
        else
        {
            foreach (var cId in affectedClientIds.Where(c => c.HasValue))
            {
                await PushPolicyToClientsAsync(cId, cancellationToken);
            }
        }

        return Ok(new { message = $"Berhasil menghapus {rulesToDelete.Count} aturan.", deletedCount = rulesToDelete.Count });
    }

    private async Task PushPolicyToClientsAsync(int? targetClientId, CancellationToken cancellationToken)
    {
        try
        {
            if (targetClientId.HasValue)
            {
                var snapshot = await _policyService.BuildSnapshotForClientAsync(targetClientId.Value, cancellationToken);
                await _hubContext.Clients.Group($"Client_{targetClientId.Value}").ApplyRestrictions(snapshot);
            }
            else
            {
                var clients = await _context.Clients.AsNoTracking().ToListAsync(cancellationToken);
                foreach (var client in clients)
                {
                    var snapshot = await _policyService.BuildSnapshotForClientAsync(client.Id, cancellationToken);
                    await _hubContext.Clients.Group($"Client_{client.Id}").ApplyRestrictions(snapshot);
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to push updated restriction policy via SignalR");
        }
    }

    private async Task<bool> IsValidClientAsync(int? clientId, CancellationToken cancellationToken)
    {
        return !clientId.HasValue || await _context.Clients.AnyAsync(
            client => client.Id == clientId.Value,
            cancellationToken);
    }

    private async Task<bool> RuleExistsAsync(
        Core.Enums.RestrictionRuleType type,
        string value,
        int? clientId,
        int? excludedId,
        CancellationToken cancellationToken)
    {
        return await _context.RestrictionRules.AnyAsync(rule =>
            rule.Type == type &&
            rule.ClientId == clientId &&
            rule.Value == value &&
            (!excludedId.HasValue || rule.Id != excludedId.Value),
            cancellationToken);
    }

    private int? GetCurrentUserId()
    {
        var value = User.FindFirstValue(ClaimTypes.NameIdentifier);
        return int.TryParse(value, out var userId) ? userId : null;
    }

    private static RestrictionRuleDto ToDto(RestrictionRule rule)
    {
        return new RestrictionRuleDto
        {
            Id = rule.Id,
            Type = rule.Type,
            Value = rule.Value,
            ClientId = rule.ClientId,
            IsEnabled = rule.IsEnabled,
            CreatedAt = rule.CreatedAt,
            UpdatedAt = rule.UpdatedAt
        };
    }
}