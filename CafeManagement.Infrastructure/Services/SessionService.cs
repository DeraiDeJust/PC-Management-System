using CafeManagement.Application.Services;
using CafeManagement.Core.Entities;
using CafeManagement.Core.Enums;
using CafeManagement.Core.Interfaces;

namespace CafeManagement.Infrastructure.Services;

public class SessionService : ISessionService
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly ITimeAllowancePolicyService _timePolicy;

    public SessionService(IUnitOfWork unitOfWork, ITimeAllowancePolicyService timePolicy)
    {
        _unitOfWork = unitOfWork;
        _timePolicy = timePolicy;
    }

    public async Task<Session> StartSessionAsync(int clientId, int? userId, int durationMinutes)
    {
        var client = await _unitOfWork.Clients.GetByIdAsync(clientId);
        if (client == null)
            throw new KeyNotFoundException("Client not found");

        if (client.Status == ClientStatus.InSession)
            throw new InvalidOperationException("Client already has an active session");

        var user = userId.HasValue ? await _unitOfWork.Users.GetByIdAsync(userId.Value) : null;
        if (user != null)
        {
            var dailyLimitMinutes = (await _timePolicy.GetAsync()).DailyLimitMinutes;
            UserTimeTrackingService.EnsureDailyAllowance(user, UserTimeTrackingService.GetWibNow(), dailyLimitMinutes);
            durationMinutes = Math.Min(durationMinutes, Math.Max(0, user.AvailableMinutes));
        }

        var session = new Session
        {
            ClientId = clientId,
            UserId = userId,
            StartTime = DateTime.UtcNow,
            DurationMinutes = durationMinutes,
            Status = SessionStatus.Active,
        };

        await _unitOfWork.Sessions.AddAsync(session);

        client.Status = ClientStatus.InSession;
        client.CurrentSessionId = session.Id;
        client.LastSeen = DateTime.UtcNow;

        await _unitOfWork.Clients.UpdateAsync(client);

        var logEntry = new UsageLog
        {
            ClientId = clientId,
            UserId = userId,
            Action = "Session Started",
            Details = $"Session started for {durationMinutes} minutes"
        };
        await _unitOfWork.UsageLogs.AddAsync(logEntry);

        await _unitOfWork.SaveChangesAsync();

        return session;
    }

    public async Task<Session> EndSessionAsync(int sessionId)
    {
        var session = await _unitOfWork.Sessions.GetByIdAsync(sessionId);
        if (session == null)
            throw new KeyNotFoundException("Session not found");

        if (session.Status != SessionStatus.Active)
            throw new InvalidOperationException("Session is not active");

        var endTime = DateTime.UtcNow;
        var scheduledEnd = session.StartTime.AddMinutes(session.DurationMinutes);
        var effectiveEnd = scheduledEnd < endTime ? scheduledEnd : endTime;
        var consumedMinutes = UserTimeTrackingService.CalculateElapsedMinutes(session.StartTime, effectiveEnd);

        if (session.UserId.HasValue)
        {
            var user = await _unitOfWork.Users.GetByIdAsync(session.UserId.Value);
            if (user != null)
            {
                var dailyLimitMinutes = (await _timePolicy.GetAsync()).DailyLimitMinutes;
                UserTimeTrackingService.ApplySessionUsage(user, session.StartTime, effectiveEnd, dailyLimitMinutes, session.DurationMinutes);
                await _unitOfWork.Users.UpdateAsync(user);
            }
        }

        session.EndTime = effectiveEnd;
        session.Status = SessionStatus.Completed;
        session.DurationMinutes = consumedMinutes;

        var client = await _unitOfWork.Clients.GetByIdAsync(session.ClientId);
        if (client != null)
        {
            client.Status = ClientStatus.Online;
            client.CurrentSessionId = null;
            client.LastSeen = DateTime.UtcNow;
            await _unitOfWork.Clients.UpdateAsync(client);
        }

        var logEntry = new UsageLog
        {
            ClientId = session.ClientId,
            UserId = session.UserId,
            Action = "Session Ended",
            Details = $"Session ended. Duration: {session.DurationMinutes} minutes"
        };
        await _unitOfWork.UsageLogs.AddAsync(logEntry);

        await _unitOfWork.SaveChangesAsync();

        return session;
    }

    public async Task<Session> ExtendSessionAsync(int sessionId, int additionalMinutes)
    {
        if (additionalMinutes == 0)
            throw new ArgumentOutOfRangeException(nameof(additionalMinutes), "Additional minutes cannot be zero");

        var session = await _unitOfWork.Sessions.GetByIdAsync(sessionId);
        if (session == null)
            throw new KeyNotFoundException("Session not found");

        if (session.Status != SessionStatus.Active)
            throw new InvalidOperationException("Cannot adjust non-active session");

        var newDuration = session.DurationMinutes + additionalMinutes;
        var elapsedMinutes = (int)Math.Ceiling((DateTime.UtcNow - session.StartTime).TotalMinutes);
        if (newDuration < 1)
        {
            newDuration = Math.Max(1, elapsedMinutes);
        }

        session.DurationMinutes = newDuration;
        session.UpdatedAt = DateTime.UtcNow;

        await _unitOfWork.Sessions.UpdateAsync(session);

        var actionText = additionalMinutes > 0 ? "Session Extended" : "Session Reduced";
        var logEntry = new UsageLog
        {
            ClientId = session.ClientId,
            UserId = session.UserId,
            Action = actionText,
            Details = $"Session duration adjusted by {additionalMinutes} minutes. New duration: {newDuration} minutes"
        };
        await _unitOfWork.UsageLogs.AddAsync(logEntry);

        await _unitOfWork.SaveChangesAsync();

        return session;
    }

    public async Task<Session?> GetActiveSessionAsync(int clientId)
    {
        var sessions = await _unitOfWork.Sessions.FindAsync(s =>
            s.ClientId == clientId &&
            s.Status == SessionStatus.Active);

        return sessions.FirstOrDefault();
    }

    public async Task<List<Session>> GetExpiredSessionsAsync()
    {
        var currentTime = DateTime.UtcNow;
        // Find all active sessions, then evaluate expiration in memory if AddMinutes cannot be translated
        var activeSessions = await _unitOfWork.Sessions.FindAsync(s => s.Status == SessionStatus.Active);
        
        var expiredSessions = activeSessions.Where(s => 
            s.StartTime.AddMinutes(s.DurationMinutes) <= currentTime).ToList();

        return expiredSessions;
    }

    public async Task<Session> UpdateSessionAsync(Session session)
    {
        await _unitOfWork.Sessions.UpdateAsync(session);
        await _unitOfWork.SaveChangesAsync();
        return session;
    }

    public async Task<List<Session>> GetAllSessionsAsync()
    {
        return (await _unitOfWork.Sessions.GetAllAsync()).ToList();
    }

    public async Task<List<Session>> GetActiveSessionsAsync()
    {
        return (await _unitOfWork.Sessions.FindAsync(s => s.Status == SessionStatus.Active)).ToList();
    }
}