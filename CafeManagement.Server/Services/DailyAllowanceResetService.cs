using CafeManagement.Application.DTOs;
using CafeManagement.Application.Services;
using CafeManagement.Core.Enums;
using CafeManagement.Core.Interfaces;
using CafeManagement.Server.Hubs;
using Microsoft.AspNetCore.SignalR;

namespace CafeManagement.Server.Services;

public class DailyAllowanceResetService : BackgroundService
{
    private readonly ILogger<DailyAllowanceResetService> _logger;
    private readonly IServiceProvider _serviceProvider;
    private readonly IHubContext<CafeManagementHub> _hubContext;

    public DailyAllowanceResetService(
        ILogger<DailyAllowanceResetService> logger,
        IServiceProvider serviceProvider,
        IHubContext<CafeManagementHub> hubContext)
    {
        _logger = logger;
        _serviceProvider = serviceProvider;
        _hubContext = hubContext;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("Daily user allowance reset service started");

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await ResetAllowancesAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to reset daily user allowances");
                await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken);
                continue;
            }

            var nowWib = UserTimeTrackingService.GetWibNow();
            var nextMidnightUtc = UserTimeTrackingService.ConvertWibToUtc(nowWib.Date.AddDays(1));
            var delay = nextMidnightUtc - DateTime.UtcNow;
            if (delay <= TimeSpan.Zero || delay > TimeSpan.FromMinutes(1))
                delay = TimeSpan.FromMinutes(1);
            await Task.Delay(delay, stoppingToken);
        }

        _logger.LogInformation("Daily user allowance reset service stopped");
    }

    private async Task ResetAllowancesAsync(CancellationToken cancellationToken)
    {
        var nowUtc = DateTime.UtcNow;
        var todayWib = UserTimeTrackingService.ConvertUtcToWib(nowUtc).Date;
        var currentDayStartUtc = UserTimeTrackingService.ConvertWibToUtc(todayWib);
        using var scope = _serviceProvider.CreateScope();
        var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
        var timePolicy = scope.ServiceProvider.GetRequiredService<ITimeAllowancePolicyService>();
        var dailyLimitMinutes = (await timePolicy.GetAsync(cancellationToken)).DailyLimitMinutes;

        var usersToReset = (await unitOfWork.Users.GetAllAsync())
            .Where(user => user.Role == UserRole.Customer &&
                (user.LastDailyResetDate == null || user.LastDailyResetDate.Value.Date != todayWib))
            .ToList();
        if (usersToReset.Count == 0)
            return;

        var userIds = usersToReset.Select(user => user.Id).ToHashSet();
        var allActiveSessions = (await unitOfWork.Sessions.FindAsync(session =>
                session.Status == SessionStatus.Active && session.UserId.HasValue))
            .Where(session => userIds.Contains(session.UserId!.Value))
            .ToList();

        var sessionsToExtend = new List<CafeManagement.Core.Entities.Session>();

        foreach (var user in usersToReset)
        {
            var missedResetDays = user.LastDailyResetDate == null
                ? 1
                : UserTimeTrackingService.CountMissedResetDays(user.LastDailyResetDate, todayWib);

            user.AvailableMinutes = dailyLimitMinutes;
            user.LastDailyResetDate = todayWib;
            user.UpdatedAt = nowUtc;
            await unitOfWork.Users.UpdateAsync(user);

            var userSessions = allActiveSessions.Where(s => s.UserId == user.Id).ToList();
            foreach (var session in userSessions)
            {
                var scheduledEndUtc = session.StartTime.AddMinutes(session.DurationMinutes);
                if (scheduledEndUtc <= currentDayStartUtc)
                {
                    // Stale leftover session from a previous day. Complete it without consuming today's quota.
                    session.Status = SessionStatus.Completed;
                    session.EndTime = scheduledEndUtc;
                    session.UpdatedAt = nowUtc;
                    await unitOfWork.Sessions.UpdateAsync(session);

                    var client = await unitOfWork.Clients.GetByIdAsync(session.ClientId);
                    if (client != null && client.CurrentSessionId == session.Id)
                    {
                        client.Status = ClientStatus.Online;
                        client.CurrentSessionId = null;
                        client.UpdatedAt = nowUtc;
                        await unitOfWork.Clients.UpdateAsync(client);
                    }
                }
                else
                {
                    // Active session crossing midnight into today. Extend it by missed reset days.
                    if (missedResetDays > 0)
                    {
                        var missedSessionExtensions = missedResetDays * dailyLimitMinutes;
                        session.DurationMinutes += missedSessionExtensions;
                        session.UpdatedAt = nowUtc;
                        await unitOfWork.Sessions.UpdateAsync(session);
                    }
                    sessionsToExtend.Add(session);
                }
            }
        }

        await unitOfWork.SaveChangesAsync();

        foreach (var session in sessionsToExtend)
        {
            try
            {
                var sessionDto = new SessionDto
                {
                    Id = session.Id,
                    ClientId = session.ClientId,
                    UserId = session.UserId ?? 0,
                    StartTime = session.StartTime,
                    EndTime = session.EndTime,
                    Status = (int)session.Status,
                    DurationMinutes = session.DurationMinutes
                };

                await _hubContext.Clients.Group($"Client_{session.ClientId}").SendAsync(
                    "SessionExtended",
                    sessionDto,
                    cancellationToken);
                await _hubContext.Clients.Group("Operators").SendAsync(
                    "SessionExtended",
                    sessionDto,
                    cancellationToken);
                await _hubContext.Clients.Group("Administrators").SendAsync(
                    "SessionExtended",
                    sessionDto,
                    cancellationToken);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Could not notify client {ClientId} that session {SessionId} received its daily allowance", session.ClientId, session.Id);
            }
        }

        _logger.LogInformation("Reset daily allowance for {UserCount} users on WIB date {WibDate}; extended {ExtendedCount} active sessions", usersToReset.Count, todayWib, sessionsToExtend.Count);
    }
}
