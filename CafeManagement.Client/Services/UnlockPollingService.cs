using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using System.Net.Http;
using System.Net.Http.Json;
using CafeManagement.Client.Services.Interfaces;

namespace CafeManagement.Client.Services;

public class UnlockPollingService : BackgroundService
{
    private readonly ILogger<UnlockPollingService> _logger;
    private readonly IConfiguration _configuration;
    private readonly ILockScreenService _lockScreenService;
    private readonly ISignalRService _signalRService;
    private readonly IUserSessionService _userSessionService;
    private readonly ICafeManagementService _cafeManagementService;
    private readonly HttpClient _httpClient;
    private readonly int _pollingIntervalSeconds = 2; // Check every 2 seconds

    public UnlockPollingService(
        ILogger<UnlockPollingService> logger,
        IConfiguration configuration,
        ILockScreenService lockScreenService,
        ISignalRService signalRService,
        IUserSessionService userSessionService,
        ICafeManagementService cafeManagementService)
    {
        _logger = logger;
        _configuration = configuration;
        _lockScreenService = lockScreenService;
        _signalRService = signalRService;
        _userSessionService = userSessionService;
        _cafeManagementService = cafeManagementService;
        _httpClient = new HttpClient();
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("Lock and unlock polling service started");

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await CheckUnlockCommand();
                await Task.Delay(TimeSpan.FromSeconds(_pollingIntervalSeconds), stoppingToken);
            }
            catch (OperationCanceledException)
            {
                _logger.LogInformation("Unlock polling service stopping");
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error in unlock polling service");
                await Task.Delay(TimeSpan.FromSeconds(_pollingIntervalSeconds), stoppingToken);
            }
        }
    }

    private async Task CheckUnlockCommand()
    {
        try
        {
            var clientId = _signalRService.ClientId;
            if (clientId <= 0)
            {
                var currentClient = await _cafeManagementService.GetCurrentClientAsync();
                if (currentClient != null && currentClient.Id > 0)
                {
                    clientId = currentClient.Id;
                }
                else
                {
                    return;
                }
            }

            var serverUrl = _configuration["ServerSettings:BaseUrl"] ?? (_configuration?["ServerSettings:BaseUrl"] ?? "http://localhost:5000");

            // 1. Check ended session
            try
            {
                var endedSessionResponse = await _httpClient.GetAsync($"{serverUrl}/api/admin/clients/{clientId}/ended-session");
                if (endedSessionResponse.IsSuccessStatusCode && endedSessionResponse.StatusCode != System.Net.HttpStatusCode.NoContent)
                {
                    var text = await endedSessionResponse.Content.ReadAsStringAsync();
                    if (!string.IsNullOrWhiteSpace(text) && int.TryParse(text.Trim(), out var endedSessionId))
                    {
                        _userSessionService.EndSessionLocally(endedSessionId);
                        var acknowledgement = await _httpClient.PostAsync(
                            $"{serverUrl}/api/admin/clients/{clientId}/ended-session-acknowledged?sessionId={endedSessionId}",
                            null);
                        if (!acknowledgement.IsSuccessStatusCode)
                        {
                            _logger.LogWarning($"Failed to acknowledge ended session: {acknowledgement.StatusCode}");
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Error checking ended session");
            }

            // 2. Check unlock command
            try
            {
                var unlockResponse = await _httpClient.GetAsync($"{serverUrl}/api/admin/clients/{clientId}/should-unlock");
                if (unlockResponse.IsSuccessStatusCode && unlockResponse.StatusCode != System.Net.HttpStatusCode.NoContent)
                {
                    var unlockText = await unlockResponse.Content.ReadAsStringAsync();
                    if (bool.TryParse(unlockText.Trim(), out var shouldUnlock) && shouldUnlock)
                    {
                        if (_lockScreenService.IsLocked)
                        {
                            _logger.LogInformation("Unlock command received via polling");
                            _lockScreenService.HideLockScreen();
                            return;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Error checking unlock status");
            }

            // 3. Check lock command
            try
            {
                var lockResponse = await _httpClient.GetAsync($"{serverUrl}/api/admin/clients/{clientId}/should-lock");
                if (lockResponse.IsSuccessStatusCode && lockResponse.StatusCode != System.Net.HttpStatusCode.NoContent)
                {
                    var lockText = await lockResponse.Content.ReadAsStringAsync();
                    if (bool.TryParse(lockText.Trim(), out var shouldLock) && shouldLock)
                    {
                        _logger.LogInformation("Lock command received via polling");
                        _userSessionService.EndAnySessionLocally();
                        _lockScreenService.ShowLockScreen();

                        if (_lockScreenService.IsLocked)
                        {
                            var acknowledgement = await _httpClient.PostAsync(
                                $"{serverUrl}/api/admin/clients/{clientId}/lock-acknowledged",
                                null);
                            if (!acknowledgement.IsSuccessStatusCode)
                            {
                                _logger.LogWarning($"Failed to acknowledge lockscreen display: {acknowledgement.StatusCode}");
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Error checking lock status");
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error checking unlock command");
        }
    }

    public override void Dispose()
    {
        _httpClient?.Dispose();
        base.Dispose();
    }
}
