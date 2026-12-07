using CafeManagement.Application.DTOs;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using CafeManagement.Core.Interfaces;
using CafeManagement.Core.Enums;
using CafeManagement.Server.Services;
using CafeManagement.Server.Controllers;

namespace CafeManagement.Server.Hubs;

public class ClientConnectionInfo
{
    public int ClientId { get; set; }
    public string ConnectionId { get; set; } = string.Empty;
    public DateTime ConnectedAt { get; set; }
    public DateTime LastSeen { get; set; }
    public string? IPAddress { get; set; }
}

public interface ICafeManagementHubClient
{
    Task ClientStatusUpdated(ClientDto client);
    Task SessionStarted(SessionDto session);
    Task SessionEnded(SessionDto session);
    Task SessionExtended(SessionDto session);
    Task ClientScreenshotReceived(int clientId, byte[] imageData);
    Task SystemMessage(string message);
    Task ReceiveScreenshot(byte[] imageData);
    Task ReceiveRemoteCommand(byte[] commandData);
    Task ReceiveTextMessage(string message);
    Task SetLockScreenState(bool isLocked);
    Task SetTimeWarning(int minutes);
    Task UnlockWorkstation();
    Task LockWorkstation();
    Task StartRemoteControl();
    Task StopRemoteControl();
    Task ClientDisconnected(int clientId);
    Task ApplyRestrictions(RestrictionPolicySnapshotDto policy);
    Task GetSystemInfo(Guid requestId);
    Task ReceiveQuote(QuoteDto quote, int displayDurationSeconds);
    Task UpdateQuoteSettings(QuoteSettingsDto settings);
    Task StartScreenStreaming(int fps, int quality, double scale);
    Task StopScreenStreaming();
}

public class CafeManagementHub : Hub<ICafeManagementHubClient>
{
    private readonly ILogger<CafeManagementHub> _logger;
    private readonly IServiceProvider _serviceProvider;
    private readonly ClientSystemInfoRequestStore _clientSystemInfoRequests;
    private readonly ClientRestrictionStatusStore _clientRestrictionStatusStore;
    private static readonly Dictionary<string, ClientConnectionInfo> _connectionInfos = new();
    private static readonly Dictionary<int, List<ClientConnectionInfo>> _clientConnections = new();

    public CafeManagementHub(
        ILogger<CafeManagementHub> logger,
        IServiceProvider serviceProvider,
        ClientSystemInfoRequestStore clientSystemInfoRequests,
        ClientRestrictionStatusStore clientRestrictionStatusStore)
    {
        _logger = logger;
        _serviceProvider = serviceProvider;
        _clientSystemInfoRequests = clientSystemInfoRequests;
        _clientRestrictionStatusStore = clientRestrictionStatusStore;
    }

    public override async Task OnConnectedAsync()
    {
        var connectionId = Context.ConnectionId;
        _logger.LogInformation($"Client connected: {connectionId}");

        await base.OnConnectedAsync();
    }

    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        var connectionId = Context.ConnectionId;
        _logger.LogInformation($"Client disconnected: {connectionId}");

        // Remove from enhanced tracking
        if (_connectionInfos.TryGetValue(connectionId, out var connectionInfo))
        {
            var clientId = connectionInfo.ClientId;
            _connectionInfos.Remove(connectionId);

            if (_clientConnections.TryGetValue(clientId, out var connections))
            {
                var removedConnection = connections.FirstOrDefault(c => c.ConnectionId == connectionId);
                if (removedConnection != null)
                {
                    connections.Remove(removedConnection);
                }

                if (connections.Count == 0)
                {
                    _clientConnections.Remove(clientId);

                    // Update client status to offline in database
                    try
                    {
                        using var scope = _serviceProvider.CreateScope();
                        var clientService = scope.ServiceProvider.GetRequiredService<IClientService>();
                        await clientService.UpdateClientStatusAsync(clientId, ClientStatus.Offline);

                        _logger.LogInformation($"Client {clientId} status updated to Offline");

                        // Get updated client data for notification
                        var client = await clientService.GetClientByIdAsync(clientId);
                        if (client != null)
                        {
                            var clientDto = new ClientDto
                            {
                                Id = client.Id,
                                Name = client.Name,
                                IPAddress = client.IPAddress,
                                MACAddress = client.MACAddress,
                                Status = client.Status,
                                LastSeen = client.LastSeen,
                                CurrentSessionId = client.CurrentSessionId,
                                IsOnline = false,
                                ConnectionDetails = new ConnectionDetailsDto
                                {
                                    ConnectionId = connectionId,
                                    ConnectedAt = removedConnection?.ConnectedAt ?? DateTime.UtcNow,
                                    LastSeen = DateTime.UtcNow,
                                    IsActive = false,
                                    IPAddress = removedConnection?.IPAddress
                                }
                            };

                            // Notify all operators/admins about the status change
                            await Clients.Group("Operators").ClientStatusUpdated(clientDto);
                            await Clients.Group("Administrators").ClientStatusUpdated(clientDto);
                        }
                    }
                    catch (Exception ex)
                    {
                        _logger.LogError(ex, $"Error updating client {clientId} status to offline");
                    }

                    // Notify other clients that this client is offline
                    await Clients.Others.ClientDisconnected(clientId);
                }
            }
        }

        await base.OnDisconnectedAsync(exception);
    }

    public async Task RegisterClient(int clientId)
    {
        var connectionId = Context.ConnectionId;
        var httpContext = Context.GetHttpContext();
        var clientIP = httpContext?.Connection?.RemoteIpAddress?.ToString() ?? "Unknown";

        var connectionInfo = new ClientConnectionInfo
        {
            ClientId = clientId,
            ConnectionId = connectionId,
            ConnectedAt = DateTime.UtcNow,
            LastSeen = DateTime.UtcNow,
            IPAddress = clientIP
        };

        _connectionInfos[connectionId] = connectionInfo;

        if (!_clientConnections.ContainsKey(clientId))
        {
            _clientConnections[clientId] = new List<ClientConnectionInfo>();
        }
        _clientConnections[clientId].Add(connectionInfo);

        // Add this connection to a group for the client
        await Groups.AddToGroupAsync(connectionId, $"Client_{clientId}");

        // Update client status to idle in database (initial state after login)
        try
        {
            using var scope = _serviceProvider.CreateScope();
            var clientService = scope.ServiceProvider.GetRequiredService<IClientService>();
            await clientService.UpdateClientStatusAsync(clientId, ClientStatus.Idle);

            _logger.LogInformation($"Client {clientId} status updated to Idle");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, $"Error updating client {clientId} status to online");
        }

        // Push restriction policy snapshot to registering client
        try
        {
            using var scope = _serviceProvider.CreateScope();
            var policyService = scope.ServiceProvider.GetRequiredService<IRestrictionPolicyService>();
            var policy = await policyService.BuildSnapshotForClientAsync(clientId);
            await Clients.Client(connectionId).ApplyRestrictions(policy);
            _logger.LogInformation($"Dispatched restriction policy v{policy.Version} to client {clientId}");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, $"Failed to push restriction policy to client {clientId} upon registration");
        }

        // Request initial system info in background to cache hardware and OS info
        try
        {
            var req = _clientSystemInfoRequests.Begin(clientId);
            await Clients.Client(connectionId).GetSystemInfo(req.RequestId);
            _logger.LogInformation($"Dispatched initial system info request to client {clientId}");
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, $"Failed to request initial system info for client {clientId}");
        }

        _logger.LogInformation($"Client {clientId} registered with connection {connectionId} from IP {clientIP}");
    }

    public async Task ReportRestrictionStatus(RestrictionStatusReportDto report)
    {
        _clientRestrictionStatusStore.UpdateStatus(report);
        _logger.LogInformation("Client {ClientId} reported restriction policy v{Version}. Success: {IsSuccess}. Web: {WebCount}, App: {AppCount}",
            report.ClientId, report.PolicyVersion, report.IsSuccess, report.AppliedWebsitesCount, report.AppliedAppsCount);

        var statusText = report.IsSuccess ? "berhasil diterapkan" : "gagal diterapkan";
        await Clients.Group("Operators").SystemMessage($"Komputer #{report.ClientId}: Pembatasan {statusText} (v{report.PolicyVersion}).");
    }

    public Task SubmitSystemInfo(Guid requestId, ClientSystemInfoDto systemInfo)
    {
        if (!_connectionInfos.TryGetValue(Context.ConnectionId, out var connectionInfo))
            throw new HubException("Register this client before submitting system information.");

        _clientSystemInfoRequests.SetCached(connectionInfo.ClientId, systemInfo);

        if (!_clientSystemInfoRequests.TryComplete(connectionInfo.ClientId, requestId, systemInfo))
            _logger.LogInformation("Cached system information from client {ClientId} for request {RequestId}", connectionInfo.ClientId, requestId);

        return Task.CompletedTask;
    }

    public async Task JoinOperatorGroup()
    {
        var connectionId = Context.ConnectionId;
        await Groups.AddToGroupAsync(connectionId, "Operators");
        _logger.LogInformation($"Operator connected: {connectionId}");
    }

    public async Task JoinAdminGroup()
    {
        var connectionId = Context.ConnectionId;
        await Groups.AddToGroupAsync(connectionId, "Administrators");
        await Groups.AddToGroupAsync(connectionId, "Operators"); // Admins are also operators
        _logger.LogInformation($"Administrator connected: {connectionId}");
    }

    // Server methods to broadcast updates
    public async Task NotifyClientStatusUpdate(ClientDto client)
    {
        await Clients.Group("Operators").ClientStatusUpdated(client);
        await Clients.Group($"Client_{client.Id}").ClientStatusUpdated(client);
    }

    public async Task NotifySessionStarted(SessionDto session)
    {
        await Clients.Group("Operators").SessionStarted(session);
        await Clients.Group("Administrators").SessionStarted(session);
        await Clients.Group($"Client_{session.ClientId}").SessionStarted(session);
    }

    public async Task NotifySessionEnded(SessionDto session)
    {
        try
        {
            using var scope = _serviceProvider.CreateScope();
            var sessionService = scope.ServiceProvider.GetRequiredService<ISessionService>();
            var ended = await sessionService.EndSessionAsync(session.Id);
            var mapper = scope.ServiceProvider.GetRequiredService<AutoMapper.IMapper>();
            var sessionDto = mapper.Map<SessionDto>(ended);
            await Clients.Group("Operators").SessionEnded(sessionDto);
            await Clients.Group("Administrators").SessionEnded(sessionDto);
            await Clients.Group($"Client_{session.ClientId}").SessionEnded(sessionDto);
            return;
        }
        catch (InvalidOperationException)
        {
            // Session already completed in database
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Session {SessionId} ended processing encountered an issue", session.Id);
        }

        session.Status = (int)SessionStatus.Completed;
        session.EndTime ??= DateTime.UtcNow;
        await Clients.Group("Operators").SessionEnded(session);
        await Clients.Group("Administrators").SessionEnded(session);
        await Clients.Group($"Client_{session.ClientId}").SessionEnded(session);
    }

    public async Task NotifySessionExtended(SessionDto session)
    {
        await Clients.Group("Operators").SessionExtended(session);
        await Clients.Group("Administrators").SessionExtended(session);
        await Clients.Group($"Client_{session.ClientId}").SessionExtended(session);
    }

    public async Task BroadcastSystemMessage(string message, string targetGroup = "All")
    {
        if (targetGroup == "All")
        {
            await Clients.All.SystemMessage(message);
        }
        else if (targetGroup == "Operators")
        {
            await Clients.Group("Operators").SystemMessage(message);
        }
        else if (targetGroup == "Administrators")
        {
            await Clients.Group("Administrators").SystemMessage(message);
        }
    }

    public async Task NotifyClientDisconnected(int clientId)
    {
        await Clients.Group("Operators").SystemMessage($"Client {clientId} has disconnected");
    }

    public async Task<ClientStatusDto[]> GetConnectedClients()
    {
        // Return list of connected clients with their status using enhanced tracking
        var connectedClients = _clientConnections.Keys
            .Select(clientId => new ClientStatusDto
            {
                ClientId = clientId,
                IsConnected = true,
                ConnectionCount = _clientConnections[clientId].Count
            })
            .ToArray();

        return connectedClients;
    }

    public async Task UpdateLastSeen()
    {
        var connectionId = Context.ConnectionId;

        if (_connectionInfos.TryGetValue(connectionId, out var connectionInfo))
        {
            connectionInfo.LastSeen = DateTime.UtcNow;
            _logger.LogDebug($"Updated last seen for connection {connectionId} (client {connectionInfo.ClientId})");
        }
    }

    public Dictionary<int, List<ClientConnectionInfo>> GetAllConnectionInfos()
    {
        return _clientConnections;
    }

    public ClientConnectionInfo? GetConnectionInfo(int clientId)
    {
        if (_clientConnections.TryGetValue(clientId, out var connections))
        {
            return connections.FirstOrDefault();
        }
        return null;
    }

    // Screen sharing methods
    public async Task JoinScreenViewer(int clientId)
    {
        await Groups.AddToGroupAsync(Context.ConnectionId, $"ScreenViewers_{clientId}");
    }

    public async Task LeaveScreenViewer(int clientId)
    {
        await Groups.RemoveFromGroupAsync(Context.ConnectionId, $"ScreenViewers_{clientId}");
    }

    public async Task StartScreenStream(int clientId, int fps = 15, int quality = 60, double scale = 0.75)
    {
        await Groups.AddToGroupAsync(Context.ConnectionId, $"ScreenViewers_{clientId}");
        await Clients.Group($"Client_{clientId}").StartScreenStreaming(fps, quality, scale);
    }

    public async Task StopScreenStream(int clientId)
    {
        await Groups.RemoveFromGroupAsync(Context.ConnectionId, $"ScreenViewers_{clientId}");
        await Clients.Group($"Client_{clientId}").StopScreenStreaming();
    }

    public async Task ReceiveScreenshot(byte[] imageData)
    {
        var connectionId = Context.ConnectionId;

        if (_connectionInfos.TryGetValue(connectionId, out var connectionInfo))
        {
            var clientId = connectionInfo.ClientId;
            connectionInfo.LastSeen = DateTime.UtcNow;

            // Broadcast directly to viewers watching this client
            await Clients.Group($"ScreenViewers_{clientId}").ClientScreenshotReceived(clientId, imageData);

            // Also broadcast to Operators group for backward compatibility
            await Clients.Group("Operators").ClientScreenshotReceived(clientId, imageData);
        }
    }

    public async Task RemoteControlStarted()
    {
        var connectionId = Context.ConnectionId;

        if (_connectionInfos.TryGetValue(connectionId, out var connectionInfo))
        {
            var clientId = connectionInfo.ClientId;
            connectionInfo.LastSeen = DateTime.UtcNow; // Update activity

            // Notify all operators that remote control has started
            await Clients.Group("Operators").SystemMessage($"Remote control started for client {clientId}");
            await Clients.Group("Administrators").SystemMessage($"Remote control started for client {clientId}");

            _logger.LogInformation($"Remote control started for client {clientId}");
        }
    }

    public async Task RemoteControlStopped()
    {
        var connectionId = Context.ConnectionId;

        if (_connectionInfos.TryGetValue(connectionId, out var connectionInfo))
        {
            var clientId = connectionInfo.ClientId;
            connectionInfo.LastSeen = DateTime.UtcNow; // Update activity

            // Notify all operators that remote control has stopped
            await Clients.Group("Operators").SystemMessage($"Remote control stopped for client {clientId}");
            await Clients.Group("Administrators").SystemMessage($"Remote control stopped for client {clientId}");

            _logger.LogInformation($"Remote control stopped for client {clientId}");
        }
    }

    public async Task RemoteCommand(string command, object[] parameters)
    {
        var connectionId = Context.ConnectionId;

        // Forward the remote command to the specified client
        if (_connectionInfos.TryGetValue(connectionId, out var connectionInfo))
        {
            var clientId = connectionInfo.ClientId;
            connectionInfo.LastSeen = DateTime.UtcNow; // Update activity

            // Send command to specific client
            await Clients.Group($"Client_{clientId}").ReceiveRemoteCommand(System.Text.Encoding.UTF8.GetBytes($"{command}:{string.Join(",", parameters)}"));

            _logger.LogDebug($"Remote command forwarded to client {clientId}: {command}");
        }
    }

    // Client control methods
    public async Task RequestUnlock()
    {
        var connectionId = Context.ConnectionId;

        if (_connectionInfos.TryGetValue(connectionId, out var connectionInfo))
        {
            var clientId = connectionInfo.ClientId;
            connectionInfo.LastSeen = DateTime.UtcNow; // Update activity

            // Notify operators that unlock is requested
            await Clients.Group("Operators").SystemMessage($"Client {clientId} is requesting unlock");

            _logger.LogInformation($"Unlock request received from client {clientId}");
        }
    }

    // Methods for sending commands to clients
    public async Task SendScreenshotRequestToClient(int clientId)
    {
        await Clients.Group($"Client_{clientId}").SystemMessage("Screenshot requested");
    }

    public async Task SendRemoteCommandToClient(int clientId, string command, params object[] parameters)
    {
        var commandData = System.Text.Encoding.UTF8.GetBytes($"{command}:{string.Join(",", parameters)}");
        await Clients.Group($"Client_{clientId}").ReceiveRemoteCommand(commandData);
    }

    public async Task LockClient(int clientId)
    {
        try
        {
            using var scope = _serviceProvider.CreateScope();
            var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var sessionService = scope.ServiceProvider.GetRequiredService<ISessionService>();

            var activeSessions = await unitOfWork.Sessions.FindAsync(s => s.ClientId == clientId && s.Status == SessionStatus.Active);
            foreach (var activeSession in activeSessions)
            {
                var session = await sessionService.EndSessionAsync(activeSession.Id);
                AdminController.SetEndedSessionCommand(clientId, session.Id);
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
                await Clients.Group($"Client_{clientId}").SessionEnded(sessionDto);
                await Clients.Group("Operators").SessionEnded(sessionDto);
                await Clients.Group("Administrators").SessionEnded(sessionDto);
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
                        AdminController.SetEndedSessionCommand(clientId, session.Id);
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
                        await Clients.Group($"Client_{clientId}").SessionEnded(sessionDto);
                        await Clients.Group("Operators").SessionEnded(sessionDto);
                        await Clients.Group("Administrators").SessionEnded(sessionDto);
                    }
                }

                client.Status = ClientStatus.Locked;
                client.CurrentSessionId = null;
                client.LastSeen = DateTime.UtcNow;
                await unitOfWork.Clients.UpdateAsync(client);
                await unitOfWork.SaveChangesAsync();
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, $"Error ending active session while locking client {clientId}");
        }

        AdminController.SetLockCommand(clientId);
        await Clients.Group($"Client_{clientId}").LockWorkstation();
        _logger.LogInformation($"Lock command sent to client {clientId}");
    }

    public async Task UnlockClient(int clientId)
    {
        try
        {
            using var scope = _serviceProvider.CreateScope();
            var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var client = await unitOfWork.Clients.GetByIdAsync(clientId);
            if (client != null && client.Status == ClientStatus.Locked)
            {
                client.Status = ClientStatus.Online;
                await unitOfWork.Clients.UpdateAsync(client);
                await unitOfWork.SaveChangesAsync();
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, $"Error updating client status on unlock for client {clientId}");
        }

        AdminController.SetUnlockCommand(clientId);
        await Clients.Group($"Client_{clientId}").UnlockWorkstation();
        _logger.LogInformation($"Unlock command sent to client {clientId}");
    }

    public async Task SendTextMessageToClient(int clientId, string message)
    {
        await Clients.Group($"Client_{clientId}").ReceiveTextMessage(message);
        _logger.LogInformation($"Text message sent to client {clientId}: {message}");
    }

    public async Task SetClientTimeWarning(int clientId, int minutes)
    {
        await Clients.Group($"Client_{clientId}").SetTimeWarning(minutes);
        _logger.LogInformation($"Time warning sent to client {clientId}: {minutes} minutes");
    }

    public async Task StartRemoteControlForClient(int clientId)
    {
        await Clients.Group($"Client_{clientId}").StartRemoteControl();
        _logger.LogInformation($"Remote control start command sent to client {clientId}");
    }

    public async Task StopRemoteControlForClient(int clientId)
    {
        await Clients.Group($"Client_{clientId}").StopRemoteControl();
        _logger.LogInformation($"Remote control stop command sent to client {clientId}");
    }
}

public class ClientStatusDto
{
    public int ClientId { get; set; }
    public bool IsConnected { get; set; }
    public int ConnectionCount { get; set; }
}