using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.AspNetCore.SignalR;
using CafeManagement.Server.Hubs;
using CafeManagement.Core.Interfaces;
using CafeManagement.Core.Enums;
using CafeManagement.Application.DTOs;
using System.Collections.Concurrent;

using CafeManagement.Server.Controllers;

namespace CafeManagement.Server.Services;

public class SessionTimerService : BackgroundService
{
    private readonly ILogger<SessionTimerService> _logger;
    private readonly IHubContext<CafeManagementHub> _hubContext;
    private readonly IServiceProvider _serviceProvider;

    private static readonly ConcurrentDictionary<int, DateTime> _pausedSessions = new();

    public static void PauseSession(int sessionId, DateTime? pauseTime = null)
    {
        _pausedSessions[sessionId] = pauseTime ?? DateTime.UtcNow;
    }

    public static DateTime? ResumeSession(int sessionId)
    {
        if (_pausedSessions.TryRemove(sessionId, out var startTime))
        {
            return startTime;
        }
        return null;
    }

    public static bool IsSessionPaused(int sessionId)
    {
        return _pausedSessions.ContainsKey(sessionId);
    }

    public static DateTime? GetPauseStartTime(int sessionId)
    {
        return _pausedSessions.TryGetValue(sessionId, out var startTime) ? startTime : null;
    }

    public SessionTimerService(
        ILogger<SessionTimerService> logger,
        IHubContext<CafeManagementHub> hubContext,
        IServiceProvider serviceProvider)
    {
        _logger = logger;
        _hubContext = hubContext;
        _serviceProvider = serviceProvider;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("Session Timer Service started");

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await CheckExpiredSessionsAsync();
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error checking expired sessions");
            }

            try
            {
                await Task.Delay(TimeSpan.FromSeconds(30), stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
        }

        _logger.LogInformation("Session Timer Service stopped");
    }

    private async Task CheckExpiredSessionsAsync()
    {
        using var scope = _serviceProvider.CreateScope();
        var sessionService = scope.ServiceProvider.GetRequiredService<ISessionService>();

        var expiredSessions = await sessionService.GetExpiredSessionsAsync();

        foreach (var session in expiredSessions)
        {
            if (IsSessionPaused(session.Id))
            {
                _logger.LogInformation($"Session {session.Id} for client {session.ClientId} is paused, skipping expiration.");
                continue;
            }

            _logger.LogInformation($"Session {session.Id} for client {session.ClientId} has expired");

            // Ensure polling fallback also gets the lock command and ended session immediately
            AdminController.SetLockCommand(session.ClientId);
            AdminController.SetEndedSessionCommand(session.ClientId, session.Id);

            // End the session in DB
            var endedSession = await sessionService.EndSessionAsync(session.Id);
            var mapper = scope.ServiceProvider.GetRequiredService<AutoMapper.IMapper>();
            var sessionDto = mapper.Map<SessionDto>(endedSession);

            // Send session ended and lock command to client and operator groups
            await _hubContext.Clients.Group($"Client_{session.ClientId}").SendAsync("SessionEnded", sessionDto);
            await _hubContext.Clients.Group("Operators").SendAsync("SessionEnded", sessionDto);
            await _hubContext.Clients.Group("Administrators").SendAsync("SessionEnded", sessionDto);
            await _hubContext.Clients.Group($"Client_{session.ClientId}").SendAsync("LockWorkstation");
        }
    }
}