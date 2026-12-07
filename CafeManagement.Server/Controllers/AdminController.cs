using System.Collections.Concurrent;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using CafeManagement.Server.Hubs;
using CafeManagement.Server.Services;
using CafeManagement.Core.Interfaces;
using CafeManagement.Core.Entities;
using CafeManagement.Core.Enums;
using CafeManagement.Application.DTOs;

namespace CafeManagement.Server.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize(Roles = "Admin,Operator")]
public class AdminController : ControllerBase
{
    private readonly IHubContext<CafeManagementHub> _hubContext;
    private readonly ILogger<AdminController> _logger;
    private readonly IServiceProvider _serviceProvider;
    private readonly ClientSystemInfoRequestStore _clientSystemInfoRequests;

    public AdminController(
        IHubContext<CafeManagementHub> hubContext,
        ILogger<AdminController> logger,
        IServiceProvider serviceProvider,
        ClientSystemInfoRequestStore clientSystemInfoRequests)
    {
        _hubContext = hubContext;
        _logger = logger;
        _serviceProvider = serviceProvider;
        _clientSystemInfoRequests = clientSystemInfoRequests;
    }

    [HttpGet("clients")]
    public async Task<ActionResult<List<ClientDto>>> GetClients()
    {
        try
        {
            using var scope = _serviceProvider.CreateScope();
            var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();

            // Get all clients from database
            var allClients = await unitOfWork.Clients.GetAllAsync();
            _logger.LogInformation($"Found {allClients.Count()} total clients in database");

            // Get real-time connection data from SignalR hub
            var hubContext = _serviceProvider.GetRequiredService<IHubContext<CafeManagementHub>>();
            var realTimeConnections = new Dictionary<int, List<ClientConnectionInfo>>();

            // Use reflection to access the private static field
            var hubType = typeof(CafeManagementHub);
            var clientConnectionsField = hubType.GetField("_clientConnections",
                System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);

            if (clientConnectionsField?.GetValue(null) is Dictionary<int, List<ClientConnectionInfo>> hubConnections)
            {
                realTimeConnections = hubConnections;
                _logger.LogInformation($"Found {realTimeConnections.Count} clients with real-time connections");
            }

            // Merge database clients with real-time connection data
            var clientDtos = allClients.Select(c =>
            {
                var dto = new ClientDto
                {
                    Id = c.Id,
                    Name = c.Name,
                    IPAddress = c.IPAddress,
                    MACAddress = c.MACAddress,
                    Status = c.Status,
                    LastSeen = c.LastSeen,
                    CurrentSessionId = c.CurrentSessionId,
                    CreatedAt = c.CreatedAt,
                    UpdatedAt = c.UpdatedAt
                };

                // Check if client has real-time connections
                if (realTimeConnections.TryGetValue(c.Id, out var connections) && connections.Any())
                {
                    var activeConnection = connections[0];
                    dto.IsOnline = true;
                    dto.ConnectionDetails = new ConnectionDetailsDto
                    {
                        ConnectionId = activeConnection.ConnectionId,
                        ConnectedAt = activeConnection.ConnectedAt,
                        LastSeen = activeConnection.LastSeen,
                        IsActive = true,
                        IPAddress = activeConnection.IPAddress
                    };

                    // Update client status to Online if they have active connections
                    if (dto.Status < ClientStatus.Idle || dto.Status > ClientStatus.InSession)
                    {
                        dto.Status = ClientStatus.Online;
                    }

                    _logger.LogInformation($"Client {c.Id} ({c.Name}) is online with registered SignalR connection from {activeConnection.IPAddress}");
                }
                else
                {
                    dto.IsOnline = false;
                    dto.Status = ClientStatus.Offline;
                    _logger.LogInformation($"Client {c.Id} ({c.Name}) status corrected to Offline - no active real-time connection");
                }

                return dto;
            })
            .OrderByDescending(c => c.IsOnline)
            .ThenBy(c => c.Name)
            .ToList();

            _logger.LogInformation($"Returning {clientDtos.Count} client DTOs with enhanced visibility");
            return Ok(clientDtos);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error getting clients with enhanced visibility");
            return StatusCode(500, "Internal server error");
        }
    }

    [HttpGet("clients/{clientId}")]
    public async Task<ActionResult<ClientDto>> GetClient(int clientId)
    {
        try
        {
            using var scope = _serviceProvider.CreateScope();
            var clientService = scope.ServiceProvider.GetRequiredService<IClientService>();

            var client = await clientService.GetClientByIdAsync(clientId);
            if (client == null)
            {
                return NotFound($"Client with ID {clientId} not found");
            }

            var clientDto = new ClientDto
            {
                Id = client.Id,
                Name = client.Name,
                IPAddress = client.IPAddress,
                MACAddress = client.MACAddress,
                Status = client.Status,
                LastSeen = client.LastSeen,
                CurrentSessionId = client.CurrentSessionId
            };

            var hubType = typeof(CafeManagementHub);
            var clientConnectionsField = hubType.GetField("_clientConnections",
                System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);

            var hasActiveConnection = false;
            if (clientConnectionsField?.GetValue(null) is Dictionary<int, List<ClientConnectionInfo>> hubConnections)
            {
                if (hubConnections.TryGetValue(client.Id, out var connections) && connections.Count > 0)
                {
                    hasActiveConnection = true;
                }
            }

            // Use the same live-connection check as the client list; database status can be stale.
            clientDto.IsOnline = hasActiveConnection;
            if (!hasActiveConnection)
            {
                clientDto.Status = ClientStatus.Offline;
            }
            else if (clientDto.Status == ClientStatus.Offline)
            {
                clientDto.Status = ClientStatus.Online;
            }

            return Ok(clientDto);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error getting client {ClientId}", clientId);
            return StatusCode(500, "Internal server error");
        }
    }

    [HttpPost("sessions/start")]
    public async Task<ActionResult> StartSession([FromBody] StartSessionRequest request)
    {
        try
        {
            using var scope = _serviceProvider.CreateScope();
            var sessionService = scope.ServiceProvider.GetRequiredService<ISessionService>();

            var session = await sessionService.StartSessionAsync(request.ClientId, request.UserId, request.DurationMinutes);
            var mapper = scope.ServiceProvider.GetRequiredService<AutoMapper.IMapper>();
            var sessionDto = mapper.Map<SessionDto>(session);

            _endedSessionCommands.TryRemove(request.ClientId, out _);
            _lockCommands.TryRemove(request.ClientId, out _);
            _unlockCommands[request.ClientId] = true;

            // Update client status to Online when session starts (from Idle)
            var clientService = scope.ServiceProvider.GetRequiredService<IClientService>();
            await clientService.UpdateClientStatusAsync(request.ClientId, ClientStatus.Online);
            _logger.LogInformation($"Client {request.ClientId} status updated to Online (session started)");

            // Notify the specific client to unlock since the session started
            await _hubContext.Clients.Group($"Client_{request.ClientId}").SendAsync("UnlockWorkstation");
            await _hubContext.Clients.Group($"Client_{request.ClientId}").SendAsync("SessionStarted", sessionDto);
            await _hubContext.Clients.Group("Operators").SendAsync("SessionStarted", sessionDto);
            await _hubContext.Clients.Group("Administrators").SendAsync("SessionStarted", sessionDto);

            _logger.LogInformation($"Session started for client {request.ClientId}");

            return Ok(new { message = $"Session started for client {request.ClientId}", sessionId = session.Id });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error starting session");
            return StatusCode(500, "Internal server error");
        }
    }

    [HttpPost("sessions/{sessionId}/end")]
    public async Task<ActionResult> EndSession(int sessionId)
    {
        try
        {
            using var scope = _serviceProvider.CreateScope();
            var sessionService = scope.ServiceProvider.GetRequiredService<ISessionService>();
            var mapper = scope.ServiceProvider.GetRequiredService<AutoMapper.IMapper>();

            var session = await sessionService.EndSessionAsync(sessionId);
            var sessionDto = mapper.Map<SessionDto>(session);

            _endedSessionCommands[session.ClientId] = session.Id;
            _unlockCommands.TryRemove(session.ClientId, out _);
            _lockCommands[session.ClientId] = true;

            await _hubContext.Clients.Group($"Client_{session.ClientId}").SendAsync("SessionEnded", sessionDto);
            await _hubContext.Clients.Group("Operators").SendAsync("SessionEnded", sessionDto);
            await _hubContext.Clients.Group("Administrators").SendAsync("SessionEnded", sessionDto);
            // Notify immediately and keep a polling fallback in case the client misses the SignalR message.
            await _hubContext.Clients.Group($"Client_{session.ClientId}").SendAsync("LockWorkstation");

            _logger.LogInformation($"Session {sessionId} ended");

            return Ok(new { message = $"Session {sessionId} ended" });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error ending session");
            return StatusCode(500, "Internal server error");
        }
    }

    [HttpPost("sessions/{sessionId}/extend")]
    public async Task<ActionResult> ExtendSession(int sessionId, [FromBody] ExtendSessionRequest request)
    {
        try
        {
            if (request.AdditionalMinutes == 0)
                return BadRequest(new { message = "Additional minutes cannot be zero" });

            using var scope = _serviceProvider.CreateScope();
            var sessionService = scope.ServiceProvider.GetRequiredService<ISessionService>();

            var session = await sessionService.ExtendSessionAsync(sessionId, request.AdditionalMinutes);

            var notificationService = scope.ServiceProvider.GetRequiredService<INotificationService>();
            await notificationService.NotifySessionExtended(new SessionDto
            {
                Id = session.Id,
                ClientId = session.ClientId,
                UserId = session.UserId ?? 0,
                StartTime = session.StartTime,
                EndTime = session.EndTime,
                Status = (int)session.Status,
                DurationMinutes = session.DurationMinutes,
                ServerTimeUtc = DateTime.UtcNow
            });

            _logger.LogInformation($"Session {sessionId} adjusted by {request.AdditionalMinutes} minutes. New duration: {session.DurationMinutes}");

            return Ok(new { message = $"Session {sessionId} updated", newDuration = session.DurationMinutes });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error adjusting session duration");
            return StatusCode(500, "Internal server error");
        }
    }

    [HttpPost("clients/{clientId}/lock")]
    public async Task<ActionResult> LockClient(int clientId)
    {
        try
        {
            _logger.LogInformation($"Locking client {clientId}");

            using var scope = _serviceProvider.CreateScope();
            var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var sessionService = scope.ServiceProvider.GetRequiredService<ISessionService>();

            var mapper = scope.ServiceProvider.GetRequiredService<AutoMapper.IMapper>();

            // End any active sessions for this client so quota is refunded/recorded and screen resets to login
            var activeSessions = await unitOfWork.Sessions.FindAsync(s => s.ClientId == clientId && s.Status == SessionStatus.Active);
            foreach (var activeSession in activeSessions)
            {
                var session = await sessionService.EndSessionAsync(activeSession.Id);
                var sessionDto = mapper.Map<SessionDto>(session);
                _endedSessionCommands[clientId] = session.Id;
                await _hubContext.Clients.Group($"Client_{clientId}").SendAsync("SessionEnded", sessionDto);
                await _hubContext.Clients.Group("Operators").SendAsync("SessionEnded", sessionDto);
                await _hubContext.Clients.Group("Administrators").SendAsync("SessionEnded", sessionDto);
                _logger.LogInformation($"Ended active session {session.Id} for locked client {clientId}");
            }

            var client = await unitOfWork.Clients.GetByIdAsync(clientId);
            if (client != null)
            {
                if (client.CurrentSessionId.HasValue && !activeSessions.Any(s => s.Id == client.CurrentSessionId.Value))
                {
                    var currSession = await unitOfWork.Sessions.GetByIdAsync(client.CurrentSessionId.Value);
                    if (currSession != null && currSession.Status == SessionStatus.Active)
                    {
                        var session = await sessionService.EndSessionAsync(currSession.Id);
                        var sessionDto = mapper.Map<SessionDto>(session);
                        _endedSessionCommands[clientId] = session.Id;
                        await _hubContext.Clients.Group($"Client_{clientId}").SendAsync("SessionEnded", sessionDto);
                        await _hubContext.Clients.Group("Operators").SendAsync("SessionEnded", sessionDto);
                        await _hubContext.Clients.Group("Administrators").SendAsync("SessionEnded", sessionDto);
                        _logger.LogInformation($"Ended current session {session.Id} for locked client {clientId}");
                    }
                }

                client.Status = ClientStatus.Locked;
                client.CurrentSessionId = null;
                client.LastSeen = DateTime.UtcNow;
                await unitOfWork.Clients.UpdateAsync(client);
                await unitOfWork.SaveChangesAsync();
            }

            _unlockCommands.TryRemove(clientId, out _);
            _lockCommands[clientId] = true;
            await _hubContext.Clients.Group($"Client_{clientId}").SendAsync("LockWorkstation");

            return Ok(new { message = $"Client {clientId} locked successfully" });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, $"Error locking client {clientId}");
            return StatusCode(500, "Internal server error");
        }
    }

    [HttpPost("clients/{clientId}/unlock")]
    public async Task<ActionResult> UnlockClient(int clientId)
    {
        try
        {
            _logger.LogInformation($"Unlocking client {clientId}");

            using var scope = _serviceProvider.CreateScope();
            var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var client = await unitOfWork.Clients.GetByIdAsync(clientId);
            if (client != null && client.Status == ClientStatus.Locked)
            {
                client.Status = ClientStatus.Online;
                await unitOfWork.Clients.UpdateAsync(client);
                await unitOfWork.SaveChangesAsync();
            }

            _lockCommands.TryRemove(clientId, out _);
            _endedSessionCommands.TryRemove(clientId, out _);
            _unlockCommands[clientId] = true;

            // Send unlock command to all clients via SignalR
            await _hubContext.Clients.Group($"Client_{clientId}").SendAsync("UnlockWorkstation");

            return Ok(new { message = $"Client {clientId} unlocked successfully" });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, $"Error unlocking client {clientId}");
            return StatusCode(500, "Internal server error");
        }
    }

    [HttpPost("clients/{clientId}/restart")]
    public async Task<ActionResult> RestartClient(int clientId)
    {
        try
        {
            await _hubContext.Clients.Group($"Client_{clientId}").SendAsync("RestartComputer");
            await _hubContext.Clients.Group($"Client_{clientId}").SendAsync("RestartApplication");
            _logger.LogInformation("Restart command sent to client {ClientId}", clientId);
            return Ok(new { message = $"Perintah restart berhasil dikirim ke komputer #{clientId}" });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error restarting client {ClientId}", clientId);
            return StatusCode(500, new { message = "Gagal memproses perintah restart pada server" });
        }
    }

    [HttpPost("clients/{clientId}/shutdown")]
    public async Task<ActionResult> ShutdownClient(int clientId)
    {
        try
        {
            await _hubContext.Clients.Group($"Client_{clientId}").SendAsync("ShutdownComputer");
            _logger.LogInformation("Shutdown command sent to client {ClientId}", clientId);
            return Ok(new { message = $"Perintah shutdown berhasil dikirim ke komputer #{clientId}" });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error shutting down client {ClientId}", clientId);
            return StatusCode(500, new { message = "Gagal memproses perintah shutdown pada server" });
        }
    }

    [HttpPost("clients/restart-all")]
    public async Task<ActionResult> RestartAllClients()
    {
        try
        {
            await _hubContext.Clients.All.SendAsync("RestartComputer");
            await _hubContext.Clients.All.SendAsync("RestartApplication");
            _logger.LogInformation("Restart command sent to all active clients");
            return Ok(new { message = "Perintah restart berhasil dikirim ke semua komputer aktif" });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error restarting all clients");
            return StatusCode(500, new { message = "Gagal memproses perintah restart semua komputer pada server" });
        }
    }

    [HttpPost("clients/shutdown-all")]
    public async Task<ActionResult> ShutdownAllClients()
    {
        try
        {
            await _hubContext.Clients.All.SendAsync("ShutdownComputer");
            _logger.LogInformation("Shutdown command sent to all active clients");
            return Ok(new { message = "Perintah shutdown berhasil dikirim ke semua komputer aktif" });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error shutting down all clients");
            return StatusCode(500, new { message = "Gagal memproses perintah shutdown semua komputer pada server" });
        }
    }

    [HttpPost("test-lock")]
    public async Task<ActionResult> TestLockScreen()
    {
        try
        {
            _logger.LogInformation("Testing lock screen functionality");
            await _hubContext.Clients.All.SendAsync("LockWorkstation");
            return Ok(new { message = "Lock screen test command sent to all clients" });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error testing lock screen");
            return StatusCode(500, "Internal server error");
        }
    }

    [HttpGet("sessions")]
    public async Task<ActionResult<List<object>>> GetSessions(
        [FromQuery] DateOnly? dateFrom,
        [FromQuery] DateOnly? dateTo,
        [FromQuery] int? userId,
        [FromQuery] int? clientId)
    {
        try
        {
            using var scope = _serviceProvider.CreateScope();
            var sessionService = scope.ServiceProvider.GetRequiredService<ISessionService>();
            var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();

            var startUtc = dateFrom.HasValue
                ? DateTime.SpecifyKind(dateFrom.Value.ToDateTime(TimeOnly.MinValue).AddHours(-7), DateTimeKind.Utc)
                : (DateTime?)null;
            var endUtcExclusive = dateTo.HasValue
                ? DateTime.SpecifyKind(dateTo.Value.AddDays(1).ToDateTime(TimeOnly.MinValue).AddHours(-7), DateTimeKind.Utc)
                : (DateTime?)null;

            var sessions = (await unitOfWork.Sessions.FindAsync(session =>
                    (!startUtc.HasValue || session.StartTime >= startUtc.Value) &&
                    (!endUtcExclusive.HasValue || session.StartTime < endUtcExclusive.Value) &&
                    (!userId.HasValue || session.UserId == userId.Value) &&
                    (!clientId.HasValue || session.ClientId == clientId.Value)))
                .OrderByDescending(session => session.StartTime)
                .ToList();
            var clientsById = (await unitOfWork.Clients.GetAllAsync()).ToDictionary(client => client.Id);
            var usersById = (await unitOfWork.Users.GetAllAsync()).ToDictionary(user => user.Id);
            var result = new List<object>();

            foreach (var session in sessions)
            {
                clientsById.TryGetValue(session.ClientId, out var client);
                var user = session.UserId.HasValue && usersById.TryGetValue(session.UserId.Value, out var matchedUser)
                    ? matchedUser
                    : null;
                var isPaused = session.Status == Core.Enums.SessionStatus.Active && Services.SessionTimerService.IsSessionPaused(session.Id);
                var pauseStartTime = isPaused ? Services.SessionTimerService.GetPauseStartTime(session.Id) : null;
                var effectiveNow = isPaused && pauseStartTime.HasValue ? pauseStartTime.Value : (session.EndTime ?? DateTime.UtcNow);
                var elapsedMinutes = (effectiveNow - session.StartTime).TotalMinutes;
                var remainingMinutes = session.EndTime.HasValue ? 0 : Math.Max(0, session.DurationMinutes - (int)elapsedMinutes);
                var status = session.EndTime.HasValue || session.Status == Core.Enums.SessionStatus.Completed
                    ? "Completed"
                    : (isPaused ? "Paused" : (remainingMinutes > 0 ? "Active" : "Completed"));

                result.Add(new
                {
                    id = session.Id,
                    clientId = session.ClientId,
                    userId = session.UserId,
                    clientName = client?.Name ?? "Unknown",
                    userName = user?.Username ?? "Guest",
                    startTime = session.StartTime,
                    endTime = session.EndTime,
                    durationMinutes = session.DurationMinutes,
                    remainingMinutes = remainingMinutes,
                    isPaused = isPaused,
                    pauseStartTime = pauseStartTime,
                    status = status
                });
            }

            return Ok(result);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error getting sessions");
            return StatusCode(500, "Internal server error");
        }
    }

    [HttpGet("sessions/active")]
    public async Task<ActionResult<List<object>>> GetActiveSessions()
    {
        try
        {
            using var scope = _serviceProvider.CreateScope();
            var sessionService = scope.ServiceProvider.GetRequiredService<ISessionService>();
            var clientService = scope.ServiceProvider.GetRequiredService<IClientService>();
            var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();

            var activeSessions = await sessionService.GetActiveSessionsAsync();
            var usersById = (await unitOfWork.Users.GetAllAsync()).ToDictionary(user => user.Id);
            var result = new List<object>();

            foreach (var session in activeSessions)
            {
                var client = await clientService.GetClientByIdAsync(session.ClientId);
                var user = session.UserId.HasValue && usersById.TryGetValue(session.UserId.Value, out var matchedUser)
                    ? matchedUser
                    : null;
                var isPaused = Services.SessionTimerService.IsSessionPaused(session.Id);
                var pauseStartTime = Services.SessionTimerService.GetPauseStartTime(session.Id);
                var effectiveNow = isPaused && pauseStartTime.HasValue ? pauseStartTime.Value : DateTime.UtcNow;
                var elapsedMinutes = (effectiveNow - session.StartTime).TotalMinutes;
                var remainingMinutes = Math.Max(0, session.DurationMinutes - (int)elapsedMinutes);
                var remainingSeconds = Math.Max(0, (int)((session.StartTime.AddMinutes(session.DurationMinutes) - effectiveNow).TotalSeconds));

                result.Add(new
                {
                    id = session.Id,
                    clientId = session.ClientId,
                    clientName = client?.Name ?? "Unknown",
                    userId = session.UserId,
                    userName = user?.Username ?? "Guest",
                    startTime = session.StartTime,
                    durationMinutes = session.DurationMinutes,
                    remainingMinutes = remainingMinutes,
                    remainingSeconds = remainingSeconds,
                    isPaused = isPaused,
                    pauseStartTime = pauseStartTime,
                    serverTimeUtc = DateTime.UtcNow
                });
            }

            return Ok(result);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error getting active sessions");
            return StatusCode(500, "Internal server error");
        }
    }

    private static readonly ConcurrentDictionary<int, bool> _unlockCommands = new();
    private static readonly ConcurrentDictionary<int, bool> _lockCommands = new();
    private static readonly ConcurrentDictionary<int, int> _endedSessionCommands = new();

    public static void SetLockCommand(int clientId)
    {
        _unlockCommands.TryRemove(clientId, out _);
        _lockCommands[clientId] = true;
    }

    public static void SetEndedSessionCommand(int clientId, int sessionId)
    {
        _endedSessionCommands[clientId] = sessionId;
    }

    public static void SetUnlockCommand(int clientId)
    {
        _lockCommands.TryRemove(clientId, out _);
        _endedSessionCommands.TryRemove(clientId, out _);
        _unlockCommands[clientId] = true;
    }

    [HttpGet("clients/{clientId}/should-unlock")]
    [AllowAnonymous]
    public ActionResult<bool> ShouldUnlock(int clientId)
    {
        try
        {
            var shouldUnlock = _unlockCommands.GetValueOrDefault(clientId, false);
            if (shouldUnlock)
            {
                _unlockCommands[clientId] = false; // Clear the command after reading
                _logger.LogInformation($"Client {clientId} unlock command retrieved");
            }
            return Ok(shouldUnlock);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, $"Error checking unlock status for client {clientId}");
            return StatusCode(500, false);
        }
    }

    [HttpGet("clients/{clientId}/should-lock")]
    [AllowAnonymous]
    public ActionResult<bool> ShouldLock(int clientId)
    {
        var shouldLock = _lockCommands.TryGetValue(clientId, out var requested) && requested;
        if (shouldLock)
        {
            _logger.LogInformation($"Client {clientId} lock command retrieved");
        }

        return Ok(shouldLock);
    }

    [HttpPost("clients/{clientId}/lock-acknowledged")]
    [AllowAnonymous]
    public ActionResult AcknowledgeLock(int clientId)
    {
        var acknowledged = _lockCommands.TryRemove(clientId, out _);
        if (acknowledged)
        {
            _logger.LogInformation($"Client {clientId} lockscreen display acknowledged");
        }

        return Ok();
    }

    [HttpGet("clients/{clientId}/ended-session")]
    [AllowAnonymous]
    public ActionResult<int?> GetEndedSession(int clientId)
    {
        return Ok(_endedSessionCommands.TryGetValue(clientId, out var sessionId) ? sessionId : null);
    }

    [HttpPost("clients/{clientId}/ended-session-acknowledged")]
    [AllowAnonymous]
    public ActionResult AcknowledgeEndedSession(int clientId, [FromQuery] int sessionId)
    {
        if (_endedSessionCommands.TryGetValue(clientId, out var pendingSessionId) && pendingSessionId == sessionId)
        {
            _endedSessionCommands.TryRemove(clientId, out _);
            _logger.LogInformation($"Client {clientId} acknowledged ended session {sessionId}");
        }

        return Ok();
    }

    [HttpPost("clients/{clientId}/unlock-force")]
    public ActionResult ForceUnlock(int clientId)
    {
        try
        {
            _lockCommands.TryRemove(clientId, out _);
            _unlockCommands[clientId] = true;
            _logger.LogInformation($"Force unlock command set for client {clientId}");
            return Ok(new { message = $"Force unlock command sent to client {clientId}" });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, $"Error setting force unlock for client {clientId}");
            return StatusCode(500, "Internal server error");
        }
    }

    
    [HttpPost("clients/{clientId}/simulate-mouse")]
    public async Task<ActionResult> SimulateMouse(int clientId, [FromBody] MouseInputRequest request)
    {
        try
        {
            await _hubContext.Clients.Group($"Client_{clientId}").SendAsync("SimulateMouse", request);
            return Ok(new { message = $"Mouse command sent to client {clientId}" });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, $"Error simulating mouse for client {clientId}");
            return StatusCode(500, "Internal server error");
        }
    }

    [HttpPost("clients/{clientId}/simulate-keyboard")]
    public async Task<ActionResult> SimulateKeyboard(int clientId, [FromBody] KeyboardInputRequest request)
    {
        try
        {
            await _hubContext.Clients.Group($"Client_{clientId}").SendAsync("SimulateKeyboard", request);
            return Ok(new { message = $"Keyboard command sent to client {clientId}" });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, $"Error simulating keyboard for client {clientId}");
            return StatusCode(500, "Internal server error");
        }
    }

    [HttpPost("clients/{clientId}/simulate-text")]
    public async Task<ActionResult> SimulateText(int clientId, [FromBody] TextInputRequest request)
    {
        try
        {
            await _hubContext.Clients.Group($"Client_{clientId}").SendAsync("SimulateText", request);
            return Ok(new { message = $"Text command sent to client {clientId}" });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, $"Error simulating text for client {clientId}");
            return StatusCode(500, "Internal server error");
        }
    }

    // New remote monitoring endpoints
    [HttpPost("clients/{clientId}/screenshot")]
    public async Task<ActionResult> CaptureScreenshot(int clientId)
    {
        try
        {
            _logger.LogInformation($"Attempting to capture screenshot from client {clientId}");

            // Request screenshot from client
            await _hubContext.Clients.Group($"Client_{clientId}").SendAsync("CaptureScreenshot");
            _logger.LogInformation($"SignalR 'CaptureScreenshot' message sent to group Client_{clientId}");

            // Store screenshot request for retrieval
            _screenshotRequests[clientId] = DateTime.UtcNow;

            return Ok(new { message = $"Screenshot request sent to client {clientId}" });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, $"Error requesting screenshot from client {clientId}");
            return StatusCode(500, "Internal server error");
        }
    }

    [HttpPost("clients/{clientId}/start-screen-stream")]
    public async Task<ActionResult> StartScreenStream(int clientId, [FromQuery] int fps = 15, [FromQuery] int quality = 60, [FromQuery] double scale = 0.75)
    {
        try
        {
            await _hubContext.Clients.Group($"Client_{clientId}").SendAsync("StartScreenStreaming", fps, quality, scale);
            return Ok(new { message = $"Screen streaming started for client {clientId}" });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, $"Error starting screen stream for client {clientId}");
            return StatusCode(500, "Internal server error");
        }
    }

    [HttpPost("clients/{clientId}/stop-screen-stream")]
    public async Task<ActionResult> StopScreenStream(int clientId)
    {
        try
        {
            await _hubContext.Clients.Group($"Client_{clientId}").SendAsync("StopScreenStreaming");
            return Ok(new { message = $"Screen streaming stopped for client {clientId}" });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, $"Error stopping screen stream for client {clientId}");
            return StatusCode(500, "Internal server error");
        }
    }

    [HttpPost("clients/{clientId}/start-remote-control")]
    public async Task<ActionResult> StartRemoteControlSession(int clientId)
    {
        try
        {
            await _hubContext.Clients.Group($"Client_{clientId}").SendAsync("StartRemoteControl");
            return Ok(new { message = $"Remote control started for client {clientId}" });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, $"Error starting remote control for client {clientId}");
            return StatusCode(500, "Internal server error");
        }
    }

    [HttpPost("clients/{clientId}/stop-remote-control")]
    public async Task<ActionResult> StopRemoteControlSession(int clientId)
    {
        try
        {
            await _hubContext.Clients.Group($"Client_{clientId}").SendAsync("StopRemoteControl");
            return Ok(new { message = $"Remote control stopped for client {clientId}" });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, $"Error stopping remote control for client {clientId}");
            return StatusCode(500, "Internal server error");
        }
    }

    [HttpGet("clients/{clientId}/system-info")]
    public async Task<ActionResult> GetSystemInfo(int clientId)
    {
        try
        {
            // Get client info from database
            using var scope = _serviceProvider.CreateScope();
            var clientService = scope.ServiceProvider.GetRequiredService<IClientService>();
            var client = await clientService.GetClientByIdAsync(clientId);

            if (client == null)
                return NotFound(new { error = "Client not found" });

            // Check if client has active real-time SignalR connection
            var hubType = typeof(CafeManagementHub);
            var clientConnectionsField = hubType.GetField("_clientConnections",
                System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);

            var isConnected = false;
            if (clientConnectionsField?.GetValue(null) is Dictionary<int, List<ClientConnectionInfo>> hubConnections)
            {
                if (hubConnections.TryGetValue(clientId, out var connections) && connections.Count > 0)
                {
                    isConnected = true;
                }
            }

            var cached = _clientSystemInfoRequests.GetCached(clientId);

            if (!isConnected)
            {
                if (cached != null)
                {
                    cached.SystemInfo.IsCached = true;
                    cached.SystemInfo.IsOnline = false;
                    return Ok(cached.SystemInfo);
                }

                var baseline = new ClientSystemInfoDto
                {
                    Hardware = new ClientHardwareInfoDto
                    {
                        ComputerName = client.Name,
                        Manufacturer = "Workstation Klien",
                        Model = $"PC #{client.Id}",
                        Processor = "Menunggu koneksi agen desktop...",
                        BiosVersion = "-"
                    },
                    OperatingSystem = new ClientOperatingSystemInfoDto
                    {
                        Name = "Windows",
                        Version = "-",
                        Architecture = "-",
                        Uptime = "Offline",
                        InstallDate = client.CreatedAt.ToString("yyyy-MM-dd HH:mm")
                    },
                    Processor = new ClientProcessorInfoDto
                    {
                        UsagePercentage = 0
                    },
                    Memory = new ClientMemoryInfoDto
                    {
                        Total = 0,
                        Available = 0,
                        Used = 0,
                        PercentageUsed = 0
                    },
                    DiskDrives = new List<ClientDiskInfoDto>(),
                    NetworkAdapters = new List<ClientNetworkAdapterInfoDto>
                    {
                        new ClientNetworkAdapterInfoDto
                        {
                            Name = "Adapter Terdaftar",
                            IpAddress = client.IPAddress ?? "-",
                            MacAddress = client.MACAddress ?? "-",
                            Status = "Offline"
                        }
                    },
                    Processes = new ClientProcessInfoDto
                    {
                        Total = 0,
                        ClientAgentState = "Offline (Menunggu Agen)"
                    },
                    LastUpdated = DateTime.UtcNow,
                    IsCached = true,
                    IsOnline = false
                };

                return Ok(baseline);
            }

            var request = _clientSystemInfoRequests.Begin(clientId);
            try
            {
                await _hubContext.Clients.Group($"Client_{clientId}").SendAsync(
                    "GetSystemInfo",
                    request.RequestId,
                    HttpContext.RequestAborted);

                var systemInfo = await request.Response.WaitAsync(
                    TimeSpan.FromSeconds(5),
                    HttpContext.RequestAborted);

                systemInfo.IsCached = false;
                systemInfo.IsOnline = true;
                _clientSystemInfoRequests.SetCached(clientId, systemInfo);
                return Ok(systemInfo);
            }
            catch (TimeoutException)
            {
                if (cached != null)
                {
                    cached.SystemInfo.IsCached = true;
                    cached.SystemInfo.IsOnline = isConnected;
                    return Ok(cached.SystemInfo);
                }

                return StatusCode(StatusCodes.Status504GatewayTimeout, new
                {
                    error = "Komputer klien tidak merespons permintaan info sistem dalam batas waktu (timeout).",
                    isOnline = isConnected
                });
            }
            finally
            {
                _clientSystemInfoRequests.Remove(request.RequestId);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, $"Error getting system info for client {clientId}");
            var cached = _clientSystemInfoRequests.GetCached(clientId);
            if (cached != null)
            {
                cached.SystemInfo.IsCached = true;
                return Ok(cached.SystemInfo);
            }
            return StatusCode(500, new { error = "Terjadi kesalahan internal server saat mengambil info sistem." });
        }
    }

    [HttpPost("clients/{clientId}/mouse-click")]
    public async Task<ActionResult> SendMouseClick(int clientId, [FromBody] MouseInputRequest request)
    {
        try
        {
            await _hubContext.Clients.Group($"Client_{clientId}").SendAsync("SimulateMouse", request);
            return Ok(new { message = $"Mouse click sent to client {clientId}" });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, $"Error sending mouse click to client {clientId}");
            return StatusCode(500, "Internal server error");
        }
    }

    [HttpPost("clients/{clientId}/keyboard-input")]
    public async Task<ActionResult> SendKeyboardInput(int clientId, [FromBody] KeyboardInputRequest request)
    {
        try
        {
            await _hubContext.Clients.Group($"Client_{clientId}").SendAsync("SimulateKeyboard", request);
            return Ok(new { message = $"Keyboard input sent to client {clientId}" });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, $"Error sending keyboard input to client {clientId}");
            return StatusCode(500, "Internal server error");
        }
    }

    [HttpPost("clients/{clientId}/text-input")]
    public async Task<ActionResult> SendTextInput(int clientId, [FromBody] TextInputRequest request)
    {
        try
        {
            await _hubContext.Clients.Group($"Client_{clientId}").SendAsync("SimulateText", request);
            return Ok(new { message = $"Text input sent to client {clientId}" });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, $"Error sending text input to client {clientId}");
            return StatusCode(500, "Internal server error");
        }
    }

    // SignalR Hub method for receiving screenshots
    [HttpPost("screenshot/{clientId}")]
    public async Task<ActionResult> ReceiveScreenshot(int clientId, [FromBody] ScreenshotDataRequest request)
    {
        try
        {
            // Store screenshot for immediate retrieval
            _latestScreenshots[clientId] = request.ScreenshotData;

            _logger.LogInformation($"Screenshot received from client {clientId}");
            return Ok(new { message = "Screenshot received successfully" });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, $"Error receiving screenshot from client {clientId}");
            return StatusCode(500, "Internal server error");
        }
    }

    [HttpGet("stats")]
    public async Task<ActionResult<object>> GetStats()
    {
        try
        {
            using var scope = _serviceProvider.CreateScope();
            var clientService = scope.ServiceProvider.GetRequiredService<IClientService>();
            var sessionService = scope.ServiceProvider.GetRequiredService<ISessionService>();
            var dbContext = scope.ServiceProvider.GetRequiredService<IApplicationDbContext>();

            // Get total clients count
            var totalClients = await dbContext.Clients.CountAsync();

            // Get total users count
            var totalUsers = await dbContext.Users.CountAsync();

            // Get online clients
            var onlineClients = await clientService.GetOnlineClientsAsync();

            // Get active sessions
            var activeSessions = await sessionService.GetActiveSessionsAsync();
            var activeSessionsCount = activeSessions.Count();

            var stats = new
            {
                totalClients = totalClients,
                totalUsers = totalUsers,
                activeUsers = totalUsers,
                activeSessions = activeSessionsCount,
                onlineClients = onlineClients.Count()
            };

            return Ok(stats);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error getting admin stats");
            return StatusCode(500, "Internal server error");
        }
    }

    [HttpGet("debug/clients")]
    public async Task<ActionResult<object>> DebugClients()
    {
        try
        {
            using var scope = _serviceProvider.CreateScope();
            var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();

            // Get all clients to debug
            var allClients = await unitOfWork.Clients.GetAllAsync();
            var clientList = allClients.Select(c => new {
                c.Id,
                c.Name,
                c.Status,
                c.IPAddress,
                c.MACAddress,
                c.LastSeen,
                c.CurrentSessionId
            }).ToList();

            _logger.LogInformation($"Debug: Found {clientList.Count} total clients in database");

            return Ok(new {
                TotalClients = clientList.Count,
                Clients = clientList
            });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error debugging clients");
            return StatusCode(500, $"Error: {ex.Message}");
        }
    }

    // Private fields for storing data
    private static readonly Dictionary<int, DateTime> _screenshotRequests = new();
    private static readonly Dictionary<int, string> _latestScreenshots = new();
}

public class StartSessionRequest
{
    public int ClientId { get; set; }
    public int? UserId { get; set; }
    public int DurationMinutes { get; set; }
}

public class ExtendSessionRequest
{
    public int AdditionalMinutes { get; set; }
}

public class MouseInputRequest
{
    public int X { get; set; }
    public int Y { get; set; }
    public string Action { get; set; } = "click"; // "click", "move", "right-click", etc.
}

public class KeyboardInputRequest
{
    public int KeyCode { get; set; }
    public string Action { get; set; } = "keydown"; // "keydown", "keyup"
}

public class TextInputRequest
{
    public string Text { get; set; } = string.Empty;
}

public class ScreenshotDataRequest
{
    public string ScreenshotData { get; set; } = string.Empty; // Base64 encoded image
}

