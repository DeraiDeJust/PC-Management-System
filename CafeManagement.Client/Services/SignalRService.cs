using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using CafeManagement.Client.Services.Interfaces;
using CafeManagement.Client.ViewModels;
using CafeManagement.Application.DTOs;
using System.Net.Http;
using System.Net.Http.Json;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace CafeManagement.Client.Services;

public class SignalRService : ISignalRService, IDisposable
{
    private HubConnection _hubConnection = null!;
    private readonly ILogger<SignalRService> _logger;
    private readonly HttpClient _httpClient;
    private readonly IConfiguration _configuration;
    private readonly ILockScreenService _lockScreenService;
    private readonly ConnectionRetryService _connectionRetryService;
    private readonly IServiceProvider _serviceProvider;
    private bool _isConnected = false;

    public int ClientId { get; private set; }
    public event EventHandler<ConnectionStatusChangedEventArgs>? ConnectionStatusChanged;
    public event Action<SessionDto>? SessionExtended;
    public event Action<int>? SessionEnded;
    public event Action<QuoteDto, int>? QuoteReceived;
    public event Action<QuoteSettingsDto>? QuoteSettingsUpdated;

    public SignalRService(ILogger<SignalRService> logger, IConfiguration configuration, ILockScreenService lockScreenService, ConnectionRetryService connectionRetryService, IServiceProvider serviceProvider)
    {
        _logger = logger;
        _configuration = configuration ?? throw new ArgumentNullException(nameof(configuration));
        _lockScreenService = lockScreenService;
        _connectionRetryService = connectionRetryService;
        _serviceProvider = serviceProvider;
        _httpClient = new HttpClient();

        var serverUrl = _configuration["ServerSettings:BaseUrl"] ?? (_configuration?["ServerSettings:BaseUrl"] ?? "http://localhost:5000");
        _hubConnection = new HubConnectionBuilder()
            .WithUrl($"{serverUrl}/hub/cafemanagement")
            // Remove WithAutomaticReconnect to prevent conflicts with ConnectionRetryService
            .ConfigureLogging(logging =>
            {
                logging.AddConsole();
                logging.SetMinimumLevel(LogLevel.Information);
            })
            .Build();

        SetupEventHandlers();
        _connectionRetryService.SetConnectCallback(async () => await AttemptConnectAsync());
        _connectionRetryService.SetServerDiscoveredCallback(async (newUrl) => await UpdateServerUrlAsync(newUrl));
    }

    private void SetupEventHandlers()
    {
        // Only handle disconnections, let ConnectionRetryService handle reconnections
        _hubConnection.Closed += (exception) =>
        {
            _isConnected = false;
            _logger.LogWarning($"SignalR connection closed: {exception?.Message}");
            _connectionRetryService.OnDisconnected("SignalR connection closed");
            return Task.CompletedTask;
        };

        _hubConnection.Reconnected += async (connectionId) =>
        {
            _isConnected = true;
            _logger.LogInformation($"SignalR reconnected with connectionId {connectionId}");
            await OnReconnected();
        };

        // Handle incoming server commands
        _hubConnection.On<byte[]>("ReceiveRemoteCommand", HandleRemoteCommand);
        _hubConnection.On<string>("ReceiveTextMessage", HandleTextMessage);
        _hubConnection.On<bool>("SetLockScreenState", SetLockScreenState);
        _hubConnection.On<int>("SetTimeWarning", SetTimeWarning);
        _hubConnection.On<System.Text.Json.JsonElement>("SessionEnded", raw =>
        {
            int sessionId = 0;
            if (raw.ValueKind == System.Text.Json.JsonValueKind.Number)
            {
                sessionId = raw.GetInt32();
            }
            else if (raw.ValueKind == System.Text.Json.JsonValueKind.Object)
            {
                if (raw.TryGetProperty("id", out var idProp) || raw.TryGetProperty("Id", out idProp))
                {
                    sessionId = idProp.GetInt32();
                }
            }
            SessionEnded?.Invoke(sessionId);
        });
        _hubConnection.On<System.Text.Json.JsonElement>("SessionExtended", raw =>
        {
            try
            {
                _logger.LogInformation("SignalR received SessionExtended: {Raw}", raw.ToString());
                var options = new System.Text.Json.JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true
                };
                var session = System.Text.Json.JsonSerializer.Deserialize<SessionDto>(raw.GetRawText(), options);
                if (session != null)
                {
                    SessionExtended?.Invoke(session);
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error handling SessionExtended message from SignalR");
            }
        });
        _hubConnection.On("UnlockWorkstation", UnlockWorkstation);
        _hubConnection.On("LockWorkstation", LockWorkstation);
        _hubConnection.On("RestartApplication", RestartClientApplication);
        _hubConnection.On("RestartComputer", RestartClientApplication);
        _hubConnection.On("ShutdownComputer", ShutdownClientComputer);
        _hubConnection.On<Guid>("GetSystemInfo", HandleGetSystemInfo);
        _hubConnection.On("StartRemoteControl", StartRemoteControl);
        _hubConnection.On("StopRemoteControl", StopRemoteControl);
        _hubConnection.On("CaptureScreenshot", CaptureScreenshot);
        _hubConnection.On<int, int, double>("StartScreenStreaming", StartScreenStreaming);
        _hubConnection.On("StopScreenStreaming", StopScreenStreaming);
        _hubConnection.On<RestrictionPolicySnapshotDto>("ApplyRestrictions", HandleApplyRestrictions);
        _hubConnection.On<QuoteDto, int>("ReceiveQuote", (quote, duration) =>
        {
            _logger.LogInformation("SignalR received ReceiveQuote: '{Text}' ({Duration}s)", quote.Text, duration);
            QuoteReceived?.Invoke(quote, duration);
        });
        _hubConnection.On<QuoteSettingsDto>("UpdateQuoteSettings", settings =>
        {
            _logger.LogInformation("SignalR received UpdateQuoteSettings: Interval={Interval}m, Duration={Duration}s",
                settings.IntervalMinutes, settings.DisplayDurationSeconds);
            QuoteSettingsUpdated?.Invoke(settings);
        });
    }

    public async Task ConnectAsync()
    {
        try
        {
            if (_hubConnection.State == HubConnectionState.Connected)
            {
                _logger.LogInformation("SignalR connection already established");
                return;
            }

            _logger.LogInformation("Connecting to SignalR hub...");
            _connectionRetryService.StartRetrying();

            await AttemptConnectAsync();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error connecting to SignalR hub");
            _isConnected = false;
            _connectionRetryService.OnDisconnected(ex.Message);
            throw;
        }
    }

    private async Task AttemptConnectAsync()
    {
        // Check if connection is already in progress or established
        if (_hubConnection.State == HubConnectionState.Connected ||
            _hubConnection.State == HubConnectionState.Connecting ||
            _hubConnection.State == HubConnectionState.Reconnecting)
        {
            _logger.LogInformation($"Connection attempt skipped - current state: {_hubConnection.State}");
            return;
        }

        // Ensure we're in a disconnected state before trying to connect
        if (_hubConnection.State != HubConnectionState.Disconnected)
        {
            _logger.LogWarning($"Connection attempt aborted - invalid state: {_hubConnection.State}");
            return;
        }

        try
        {
            _logger.LogInformation($"Attempting SignalR connection. Current state: {_hubConnection.State}");

            await _hubConnection.StartAsync();
            _isConnected = true;
            _logger.LogInformation("SignalR connection established successfully");

            // Register client with server
            var clientId = await GetClientId();
            if (clientId <= 0)
            {
                throw new InvalidOperationException("Failed to register client ID with server API");
            }
            if (clientId > 0)
            {
                ClientId = clientId;
                await _hubConnection.InvokeAsync("RegisterClient", clientId);
                _logger.LogInformation($"Client {clientId} registered with server");
                _connectionRetryService.OnConnected();
                OnConnectionStatusChanged(new ConnectionStatusChangedEventArgs
                {
                    Status = $"{Environment.MachineName} connected with PC Management System",
                    IsConnected = true,
                    RetryCount = 0,
                    LastAttempt = DateTime.UtcNow
                });
            }
        }
        catch (Exception ex)
        {
            _isConnected = false;
            _logger.LogWarning(ex, $"SignalR connection failed: {ex.Message}");
            throw;
        }
    }

    public async Task DisconnectAsync()
    {
        try
        {
            _connectionRetryService.StopRetrying();
            if (_hubConnection.State == HubConnectionState.Connected)
            {
                await _hubConnection.StopAsync();
                _logger.LogInformation("SignalR connection stopped");
            }
            _isConnected = false;
            OnConnectionStatusChanged(new ConnectionStatusChangedEventArgs
            {
                Status = "Connection monitoring stopped",
                IsConnected = false,
                RetryCount = 0,
                LastAttempt = DateTime.UtcNow
            });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error stopping SignalR connection");
        }
    }

    public async Task NotifyUnlockRequested()
    {
        try
        {
            if (_isConnected)
            {
                await _hubConnection.InvokeAsync("RequestUnlock");
                _logger.LogInformation("Unlock request sent to server");
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error sending unlock request");
        }
    }

    public async Task NotifySessionStarted(SessionDto session)
    {
        try
        {
            if (_isConnected)
            {
                await _hubConnection.InvokeAsync("NotifySessionStarted", session);
                _logger.LogInformation($"Session started notification sent: {session.Id}");
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error sending session started notification");
        }
    }

    public async Task NotifySessionEnded(SessionDto session)
    {
        try
        {
            if (_isConnected)
            {
                await _hubConnection.InvokeAsync("NotifySessionEnded", session);
                _logger.LogInformation($"Session ended notification sent: {session.Id}");
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error sending session ended notification");
        }
    }

    public async Task NotifyClientStatusUpdated(int clientId, int status)
    {
        try
        {
            if (_isConnected)
            {
                await _hubConnection.InvokeAsync("NotifyClientStatusUpdate", clientId, status);
                _logger.LogInformation($"Client status updated notification sent: Client {clientId}, Status {status}");
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error sending client status updated notification");
        }
    }

    public async Task SendScreenshot(byte[] imageData)
    {
        try
        {
            if (_isConnected && imageData.Length > 0)
            {
                await _hubConnection.InvokeAsync("ReceiveScreenshot", imageData);
                _logger.LogDebug($"Screenshot sent: {imageData.Length} bytes");
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error sending screenshot");
        }
    }

    public async Task NotifyRemoteControlStarted()
    {
        try
        {
            if (_isConnected)
            {
                await _hubConnection.InvokeAsync("RemoteControlStarted");
                _logger.LogInformation("Remote control started notification sent");
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error sending remote control started notification");
        }
    }

    public async Task NotifyRemoteControlStopped()
    {
        try
        {
            if (_isConnected)
            {
                await _hubConnection.InvokeAsync("RemoteControlStopped");
                _logger.LogInformation("Remote control stopped notification sent");
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error sending remote control stopped notification");
        }
    }

    public async Task SendRemoteCommand(string command, params object[] parameters)
    {
        try
        {
            if (_isConnected)
            {
                await _hubConnection.InvokeAsync("RemoteCommand", command, parameters);
                _logger.LogDebug($"Remote command sent: {command}");
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, $"Error sending remote command: {command}");
        }
    }

    private async Task<int> GetClientId()
    {
        try
        {
            // Get client information
            var clientInfo = new
            {
                Name = Environment.MachineName,
                IpAddress = GetLocalIpAddress(),
                MacAddress = GetMacAddress()
            };

            var content = JsonContent.Create(clientInfo);
            var serverUrl = _configuration["ServerSettings:BaseUrl"] ?? (_configuration?["ServerSettings:BaseUrl"] ?? "http://localhost:5000");
            var response = await _httpClient.PostAsync($"{serverUrl}/api/clients", content);

            if (response.IsSuccessStatusCode)
            {
                var clientDto = await response.Content.ReadFromJsonAsync<ClientDto>();
                return clientDto?.Id ?? 0;
            }

            return 0;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error getting client ID");
            return 0;
        }
    }

    private string GetLocalIpAddress()
    {
        try
        {
            using var socket = new System.Net.Sockets.Socket(System.Net.Sockets.AddressFamily.InterNetwork, System.Net.Sockets.SocketType.Dgram, 0);
            socket.Connect("8.8.8.8", 65530);
            var endPoint = socket.LocalEndPoint as System.Net.IPEndPoint;
            return endPoint?.Address.ToString() ?? "127.0.0.1";
        }
        catch
        {
            return "127.0.0.1";
        }
    }

    private string GetMacAddress()
    {
        try
        {
            var nics = System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces();
            var firstNic = nics.FirstOrDefault(nic => nic.OperationalStatus == System.Net.NetworkInformation.OperationalStatus.Up && nic.NetworkInterfaceType != System.Net.NetworkInformation.NetworkInterfaceType.Loopback);
            return firstNic?.GetPhysicalAddress().ToString() ?? "00-00-00-00-00-00";
        }
        catch
        {
            return "00-00-00-00-00-00";
        }
    }

    // Event handlers for server commands
    private Task HandleRemoteCommand(byte[] commandData)
    {
        try
        {
            var command = System.Text.Encoding.UTF8.GetString(commandData);
            _logger.LogInformation($"Remote command received: {command}");

            // Parse and execute remote command
            // This would integrate with the RemoteControlService
            return Task.CompletedTask;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error handling remote command");
            return Task.CompletedTask;
        }
    }

    private Task HandleTextMessage(string message)
    {
        _logger.LogInformation($"Text message received: {message}");
        return Task.CompletedTask;
    }

    private Task SetLockScreenState(bool isLocked)
    {
        _logger.LogInformation($"Lock screen state set to: {isLocked}");
        return Task.CompletedTask;
    }

    private Task SetTimeWarning(int minutes)
    {
        _logger.LogInformation($"Time warning: {minutes} minutes remaining");
        return Task.CompletedTask;
    }

    private Task UnlockWorkstation()
    {
        try
        {
            _logger.LogInformation("Workstation unlock command received");
            var systemService = _serviceProvider.GetRequiredService<ISystemService>();
            systemService.UnlockWorkstation();
            _lockScreenService.HideLockScreen();
            return Task.CompletedTask;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error handling workstation unlock command");
            return Task.CompletedTask;
        }
    }

    private Task LockWorkstation()
    {
        try
        {
            _logger.LogInformation("Workstation lock command received");
            try
            {
                var userSessionService = _serviceProvider.GetRequiredService<IUserSessionService>();
                userSessionService.EndAnySessionLocally();
            }
            catch (Exception sEx)
            {
                _logger.LogWarning(sEx, "Error ending session locally during LockWorkstation");
            }

            var systemService = _serviceProvider.GetRequiredService<ISystemService>();
            systemService.LockWorkstation();
            _lockScreenService.ShowLockScreen();
            return Task.CompletedTask;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error handling workstation lock command");
            return Task.CompletedTask;
        }
    }

    private async Task RestartClientApplication()
    {
        try
        {
            _logger.LogInformation("Computer restart command received from server");
            await _serviceProvider.GetRequiredService<ISystemService>().RestartComputer();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error handling client restart command");
        }
    }

    private async Task ShutdownClientComputer()
    {
        try
        {
            await _serviceProvider.GetRequiredService<ISystemService>().ShutdownComputer();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error handling computer shutdown command");
        }
    }

    private async Task HandleGetSystemInfo(Guid requestId)
    {
        try
        {
            var systemInfo = await _serviceProvider.GetRequiredService<ISystemService>().GetSystemInfoAsync();
            await _hubConnection.InvokeAsync("SubmitSystemInfo", requestId, systemInfo);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error collecting or submitting client system information");
        }
    }

    private Task StartRemoteControl()
    {
        _logger.LogInformation("Remote control start command received");
        return Task.CompletedTask;
    }

    private Task StopRemoteControl()
    {
        _logger.LogInformation("Remote control stop command received");
        return Task.CompletedTask;
    }

    private async Task CaptureScreenshot()
    {
        try
        {
            _logger.LogInformation("Screenshot capture command received from server");

            // Use ScreenCaptureService to capture screenshot
            var screenCaptureService = _serviceProvider.GetRequiredService<IScreenCaptureService>();
            _logger.LogInformation("ScreenCaptureService retrieved from service provider");

            var screenshotBytes = await screenCaptureService.CaptureFullDesktopAsync();
            _logger.LogInformation($"Screenshot capture completed. Bytes captured: {screenshotBytes?.Length ?? 0}");

            if (screenshotBytes != null && screenshotBytes.Length > 0)
            {
                await SendScreenshot(screenshotBytes);
                _logger.LogInformation($"Screenshot captured and sent: {screenshotBytes.Length} bytes");
            }
            else
            {
                _logger.LogWarning("Screenshot capture failed or returned empty data");
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error handling screenshot capture command");
        }
    }

    private CancellationTokenSource? _streamingCancellationTokenSource;
    private bool _isStreamingActive;

    private Task StartScreenStreaming(int fps, int quality, double scale)
    {
        try
        {
            StopScreenStreaming();

            _isStreamingActive = true;
            _streamingCancellationTokenSource = new CancellationTokenSource();
            var token = _streamingCancellationTokenSource.Token;

            _ = Task.Run(async () =>
            {
                var screenCaptureService = _serviceProvider.GetRequiredService<IScreenCaptureService>();
                int targetFps = Math.Clamp(fps, 1, 30);
                int targetQuality = Math.Clamp(quality, 20, 85);
                double targetScale = Math.Clamp(scale, 0.25, 1.0);
                int frameIntervalMs = Math.Max(25, 1000 / targetFps);

                _logger.LogInformation($"Starting screen streaming: {targetFps} FPS, Quality {targetQuality}%, Scale {targetScale}");

                while (!token.IsCancellationRequested && _isStreamingActive)
                {
                    try
                    {
                        var sw = System.Diagnostics.Stopwatch.StartNew();
                        var frameBytes = await screenCaptureService.CaptureScaledDesktopAsync(targetScale, targetQuality);

                        if (frameBytes.Length > 0 && _hubConnection.State == HubConnectionState.Connected)
                        {
                            await _hubConnection.SendAsync("ReceiveScreenshot", frameBytes, token);
                        }

                        sw.Stop();
                        int remainingDelay = frameIntervalMs - (int)sw.ElapsedMilliseconds;
                        if (remainingDelay > 0)
                        {
                            await Task.Delay(remainingDelay, token);
                        }
                    }
                    catch (OperationCanceledException)
                    {
                        break;
                    }
                    catch (Exception ex)
                    {
                        _logger.LogError(ex, "Error in screen streaming loop");
                        await Task.Delay(200, token);
                    }
                }
            }, token);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error starting screen streaming");
        }

        return Task.CompletedTask;
    }

    private Task StopScreenStreaming()
    {
        try
        {
            _isStreamingActive = false;
            if (_streamingCancellationTokenSource != null)
            {
                _streamingCancellationTokenSource.Cancel();
                _streamingCancellationTokenSource.Dispose();
                _streamingCancellationTokenSource = null;
            }
            _logger.LogInformation("Screen streaming stopped");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error stopping screen streaming");
        }

        return Task.CompletedTask;
    }

    private async Task HandleApplyRestrictions(RestrictionPolicySnapshotDto policy)
    {
        try
        {
            _logger.LogInformation($"Received restriction policy v{policy.Version} from server");
            var restrictionService = _serviceProvider.GetRequiredService<IRestrictionService>();
            var report = await restrictionService.ApplyPolicyAsync(policy, ClientId);

            if (_hubConnection.State == HubConnectionState.Connected)
            {
                await _hubConnection.InvokeAsync("ReportRestrictionStatus", report);
                _logger.LogInformation($"Sent restriction status report for policy v{policy.Version}");
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error handling ApplyRestrictions from server");
        }
    }

    private async Task OnReconnected()
    {
        // Re-register client after reconnection
        var clientId = await GetClientId();
        if (clientId > 0)
        {
            ClientId = clientId;
            await _hubConnection.InvokeAsync("RegisterClient", clientId);
        }
    }

    protected virtual void OnConnectionStatusChanged(ConnectionStatusChangedEventArgs e)
    {
        ConnectionStatusChanged?.Invoke(this, e);
    }

    public async Task UpdateServerUrlAsync(string newServerUrl)
    {
        if (string.IsNullOrWhiteSpace(newServerUrl)) return;

        newServerUrl = newServerUrl.TrimEnd('/');
        var currentUrl = _configuration["ServerSettings:BaseUrl"]?.TrimEnd('/');

        _configuration["ServerSettings:BaseUrl"] = newServerUrl;
        SaveServerUrlToLocalSettings(newServerUrl);

        if (!string.Equals(currentUrl, newServerUrl, StringComparison.OrdinalIgnoreCase) || _hubConnection == null)
        {
            _logger.LogInformation($"[SignalRService] Updating HubConnection URL from '{currentUrl}' to '{newServerUrl}'");
            await RebuildHubConnectionAsync(newServerUrl);
        }
    }

    private async Task RebuildHubConnectionAsync(string serverUrl)
    {
        try
        {
            if (_hubConnection != null)
            {
                try
                {
                    if (_hubConnection.State == HubConnectionState.Connected)
                    {
                        await _hubConnection.StopAsync();
                    }
                    await _hubConnection.DisposeAsync();
                }
                catch { }
            }

            _hubConnection = new HubConnectionBuilder()
                .WithUrl($"{serverUrl}/hub/cafemanagement")
                .ConfigureLogging(logging =>
                {
                    logging.AddConsole();
                    logging.SetMinimumLevel(LogLevel.Information);
                })
                .Build();

            SetupEventHandlers();
            _logger.LogInformation($"[SignalRService] HubConnection successfully rebuilt for {serverUrl}/hub/cafemanagement");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "[SignalRService] Error rebuilding HubConnection");
        }
    }

    private void SaveServerUrlToLocalSettings(string serverUrl)
    {
        try
        {
            var settingsDirectory = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "CafeManagement");
            Directory.CreateDirectory(settingsDirectory);
            var settingsPath = Path.Combine(settingsDirectory, "client-settings.json");
            var settings = File.Exists(settingsPath)
                ? JsonNode.Parse(File.ReadAllText(settingsPath)) as JsonObject ?? new JsonObject()
                : new JsonObject();

            if (settings["ServerSettings"] is not JsonObject serverSettings)
            {
                serverSettings = new JsonObject();
                settings["ServerSettings"] = serverSettings;
            }

            serverSettings["BaseUrl"] = serverUrl;
            File.WriteAllText(settingsPath, settings.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));

            // Also try updating appsettings.json if writable
            try
            {
                var baseAppSettings = Path.Combine(AppContext.BaseDirectory, "appsettings.json");
                if (File.Exists(baseAppSettings))
                {
                    var baseNode = JsonNode.Parse(File.ReadAllText(baseAppSettings)) as JsonObject ?? new JsonObject();
                    if (baseNode["ServerSettings"] is not JsonObject s)
                    {
                        s = new JsonObject();
                        baseNode["ServerSettings"] = s;
                    }
                    s["BaseUrl"] = serverUrl;
                    File.WriteAllText(baseAppSettings, baseNode.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
                }
            }
            catch { }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to persist updated server URL to local settings");
        }
    }

    public void Dispose()
    {
        _connectionRetryService?.StopRetrying();
        _hubConnection?.DisposeAsync().AsTask().Wait();
        _httpClient?.Dispose();
    }
}
