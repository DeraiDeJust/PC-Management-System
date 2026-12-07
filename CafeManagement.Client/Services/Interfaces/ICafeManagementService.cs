using CafeManagement.Application.DTOs;
using CafeManagement.Client.Services;

namespace CafeManagement.Client.Services.Interfaces;

public interface ICafeManagementService
{
    Task<bool> RegisterClientAsync();
    Task<bool> RequestUnlockAsync();
    Task AdminUnlockAsync();
    Task<SessionDto?> GetCurrentSessionAsync();
    Task<SessionDto?> GetActiveSessionAsync(int clientId);
    Task NotifyHeartbeatAsync();
    Task<ClientDto?> GetCurrentClientAsync();
    Task<SessionDto?> EndSessionAsync(int sessionId);
}

public interface ISignalRService
{
    int ClientId { get; }
    event EventHandler<ConnectionStatusChangedEventArgs>? ConnectionStatusChanged;
    event Action<SessionDto>? SessionExtended;
    event Action<int>? SessionEnded;
    event Action<QuoteDto, int>? QuoteReceived;
    event Action<QuoteSettingsDto>? QuoteSettingsUpdated;

    Task ConnectAsync();
    Task DisconnectAsync();
    Task NotifyUnlockRequested();
    Task NotifySessionStarted(SessionDto session);
    Task NotifySessionEnded(SessionDto session);
    Task NotifyClientStatusUpdated(int clientId, int status);
    Task SendScreenshot(byte[] imageData);
    Task NotifyRemoteControlStarted();
    Task NotifyRemoteControlStopped();
    Task SendRemoteCommand(string command, params object[] parameters);
    Task UpdateServerUrlAsync(string newServerUrl);
}

public interface ISystemService
{
    string GetLocalIpAddress();
    string GetMacAddress();
    Task<ClientSystemInfoDto> GetSystemInfoAsync();
    Task ExitApplication();
    Task RestartApplication();
    Task RestartComputer();
    Task ShutdownComputer();
    Task LockWorkstation();
    Task UnlockWorkstation();
    Task DisableTaskManager();
    Task EnableTaskManager();
}


public interface IRemoteControlService
{
    Task SendScreenshotAsync(byte[] imageData);
    Task HandleRemoteCommandAsync(string command, object[] parameters);
    Task StartRemoteControlSessionAsync();
    Task StopRemoteControlSessionAsync();
}

public interface IDeploymentService
{
    Task<bool> CheckForUpdatesAsync();
    Task DownloadUpdateAsync(string updateUrl);
    Task InstallUpdateAsync();
    Task<bool> IsClientConfiguredAsync();
    Task ConfigureClientAsync(string serverUrl, string clientId);
}
