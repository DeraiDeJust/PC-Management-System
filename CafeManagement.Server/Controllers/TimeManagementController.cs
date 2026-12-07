using CafeManagement.Application.DTOs;
using CafeManagement.Application.Services;
using CafeManagement.Core.Interfaces;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;

namespace CafeManagement.Server.Controllers;

[ApiController]
[Route("api/time-management")]
[Authorize(Roles = "Admin,Operator")]
public class TimeManagementController : ControllerBase
{
    private readonly IApplicationDbContext _context;
    private readonly ITimeAllowancePolicyService _timePolicy;
    private readonly ILogger<TimeManagementController> _logger;

    public TimeManagementController(
        IApplicationDbContext context,
        ITimeAllowancePolicyService timePolicy,
        ILogger<TimeManagementController> logger)
    {
        _context = context;
        _timePolicy = timePolicy;
        _logger = logger;
    }

    [HttpGet("policy")]
    public async Task<ActionResult> GetPolicy(CancellationToken cancellationToken)
    {
        var policy = await _timePolicy.GetAsync(cancellationToken);
        var nowWib = UserTimeTrackingService.GetWibNow();
        var nextMidnightUtc = UserTimeTrackingService.ConvertWibToUtc(nowWib.Date.AddDays(1));

        return Ok(new
        {
            dailyLimitMinutes = policy.DailyLimitMinutes,
            timeZone = "Asia/Jakarta",
            resetAt = "00:00 WIB",
            nextResetAtUtc = nextMidnightUtc,
            updatedAt = policy.UpdatedAt
        });
    }

    [HttpPut("policy")]
    public async Task<ActionResult> UpdatePolicy(
        [FromBody] UpdateDailyTimePolicyRequest request,
        CancellationToken cancellationToken)
    {
        try
        {
            var policy = await _timePolicy.UpdateDailyLimitAsync(request.DailyLimitMinutes, cancellationToken);
            _logger.LogInformation("Daily time allowance updated to {DailyLimitMinutes} minutes", policy.DailyLimitMinutes);
            return Ok(new { dailyLimitMinutes = policy.DailyLimitMinutes, updatedAt = policy.UpdatedAt });
        }
        catch (ArgumentOutOfRangeException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    [HttpGet("sessions")]
    public async Task<ActionResult<PagedResultDto<TimeSessionDto>>> GetSessions(
        [FromQuery] DateOnly? dateFrom,
        [FromQuery] DateOnly? dateTo,
        [FromQuery] int? userId,
        [FromQuery] int? clientId,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 50,
        CancellationToken cancellationToken = default)
    {
        if (dateFrom.HasValue && dateTo.HasValue && dateFrom > dateTo)
            return BadRequest(new { message = "Tanggal awal harus sama dengan atau sebelum tanggal akhir." });

        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 100);
        var startUtc = dateFrom.HasValue
            ? UserTimeTrackingService.ConvertWibToUtc(dateFrom.Value.ToDateTime(TimeOnly.MinValue))
            : (DateTime?)null;
        var endUtcExclusive = dateTo.HasValue
            ? UserTimeTrackingService.ConvertWibToUtc(dateTo.Value.AddDays(1).ToDateTime(TimeOnly.MinValue))
            : (DateTime?)null;

        var query = _context.Sessions.AsNoTracking()
            .Include(session => session.User)
            .Include(session => session.Client)
            .Where(session =>
                (!startUtc.HasValue || session.StartTime >= startUtc.Value) &&
                (!endUtcExclusive.HasValue || session.StartTime < endUtcExclusive.Value) &&
                (!userId.HasValue || session.UserId == userId.Value) &&
                (!clientId.HasValue || session.ClientId == clientId.Value));

        var totalCount = await query.CountAsync(cancellationToken);
        var items = await query
            .OrderByDescending(session => session.StartTime)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(session => new TimeSessionDto
            {
                SessionId = session.Id,
                UserId = session.UserId,
                Username = session.User == null ? "Tamu" : session.User.Username,
                ClientId = session.ClientId,
                ClientName = session.Client == null ? "Tidak diketahui" : session.Client.Name,
                StartTime = session.StartTime,
                EndTime = session.EndTime,
                DurationMinutes = session.DurationMinutes,
                Status = session.Status.ToString()
            })
            .ToListAsync(cancellationToken);

        return Ok(new PagedResultDto<TimeSessionDto>
        {
            Items = items,
            Page = page,
            PageSize = pageSize,
            TotalCount = totalCount
        });
    }

    [HttpGet("adjustments")]
    public async Task<ActionResult<PagedResultDto<TimeAdjustmentLogDto>>> GetAdjustments(
        [FromQuery] int? userId,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 50,
        CancellationToken cancellationToken = default)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 100);
        var query = _context.TimeAdjustmentLogs.AsNoTracking()
            .Where(log => !userId.HasValue || log.UserId == userId.Value);
        var totalCount = await query.CountAsync(cancellationToken);
        var items = await query
            .OrderByDescending(log => log.Timestamp)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(log => new TimeAdjustmentLogDto
            {
                Id = log.Id,
                UserId = log.UserId,
                Username = log.Username,
                PreviousMinutes = log.PreviousMinutes,
                AdjustmentMinutes = log.AdjustmentMinutes,
                NewMinutes = log.NewMinutes,
                Source = log.Source,
                Timestamp = log.Timestamp
            })
            .ToListAsync(cancellationToken);

        return Ok(new PagedResultDto<TimeAdjustmentLogDto>
        {
            Items = items,
            Page = page,
            PageSize = pageSize,
            TotalCount = totalCount
        });
    }
}