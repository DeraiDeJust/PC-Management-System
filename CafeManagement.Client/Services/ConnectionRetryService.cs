using System;
using System.Threading;
using System.Threading.Tasks;
using System.Timers;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using CafeManagement.Client.Services.Interfaces;

namespace CafeManagement.Client.Services;

public class ConnectionRetryService : BackgroundService, IDisposable
{
    private readonly ILogger<ConnectionRetryService> _logger;
    private readonly IServerDiscoveryService _serverDiscoveryService;
    private readonly IConfiguration _configuration;
    private readonly System.Timers.Timer _retryTimer;
    private readonly object _lock = new object();
    private int _retryCount = 0;
    private bool _shouldRetry = false;
    private bool _isAttemptingConnection = false;
    private bool _isDiscovering = false;
    private DateTime _lastRetryAttempt = DateTime.MinValue;
    private const int RETRY_INTERVAL_MS = 5000; // 5 seconds
    private Func<Task>? _connectAsyncCallback;
    private Func<string, Task>? _onServerDiscoveredCallback;

    public event EventHandler<ConnectionStatusChangedEventArgs>? ConnectionStatusChanged;

    public ConnectionRetryService(
        ILogger<ConnectionRetryService> logger,
        IServerDiscoveryService serverDiscoveryService,
        IConfiguration configuration)
    {
        _logger = logger;
        _serverDiscoveryService = serverDiscoveryService;
        _configuration = configuration;
        _retryTimer = new System.Timers.Timer(RETRY_INTERVAL_MS);
        _retryTimer.AutoReset = false; // We manage restarts to prevent re-entrant async tasks
        _retryTimer.Elapsed += OnRetryTimerElapsed;
    }

    public void SetConnectCallback(Func<Task> connectAsync)
    {
        _connectAsyncCallback = connectAsync;
    }

    public void SetServerDiscoveredCallback(Func<string, Task> onServerDiscovered)
    {
        _onServerDiscoveredCallback = onServerDiscovered;
    }

    protected override Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("Connection retry service started");

        stoppingToken.Register(() =>
        {
            _logger.LogInformation("Connection retry service stopped");
        });

        return Task.CompletedTask;
    }

    public void StartRetrying()
    {
        lock (_lock)
        {
            _shouldRetry = true;
            _retryCount = 0;
            _lastRetryAttempt = DateTime.MinValue;
            _retryTimer.Stop();
            _retryTimer.Start();

            _logger.LogInformation("Started connection retry mechanism");
            OnConnectionStatusChanged(new ConnectionStatusChangedEventArgs
            {
                Status = "Menghubungkan ke PC Management System...",
                RetryCount = _retryCount,
                IsConnected = false,
                LastAttempt = DateTime.MinValue
            });
        }
    }

    public void StopRetrying()
    {
        lock (_lock)
        {
            _shouldRetry = false;
            _retryTimer.Stop();
            _retryCount = 0;
            _isDiscovering = false;

            _logger.LogInformation("Stopped connection retry mechanism");
            OnConnectionStatusChanged(new ConnectionStatusChangedEventArgs
            {
                Status = "Pemantauan koneksi dinonaktifkan",
                RetryCount = _retryCount,
                IsConnected = false,
                LastAttempt = _lastRetryAttempt
            });
        }
    }

    public void OnConnected()
    {
        lock (_lock)
        {
            _shouldRetry = false;
            _isAttemptingConnection = false;
            _isDiscovering = false;
            _retryTimer.Stop();
            int previousCount = _retryCount;
            _retryCount = 0;

            _logger.LogInformation($"Connection successfully established after {previousCount} retry attempts");
            OnConnectionStatusChanged(new ConnectionStatusChangedEventArgs
            {
                Status = "Terhubung ke PC Management System",
                RetryCount = 0,
                IsConnected = true,
                LastAttempt = DateTime.UtcNow
            });
        }
    }

    public void OnDisconnected(string reason = "Unknown")
    {
        lock (_lock)
        {
            if (_shouldRetry) return;

            _shouldRetry = true;
            _retryCount = 0;
            _isDiscovering = false;
            _retryTimer.Stop();
            _retryTimer.Start();

            _logger.LogInformation($"Connection lost: {reason}. Starting retry mechanism");
            OnConnectionStatusChanged(new ConnectionStatusChangedEventArgs
            {
                Status = "Koneksi terputus. Menghubungkan ulang...",
                RetryCount = _retryCount,
                IsConnected = false,
                LastAttempt = DateTime.MinValue
            });
        }
    }

    private async void OnRetryTimerElapsed(object? sender, ElapsedEventArgs e)
    {
        if (!_shouldRetry || _connectAsyncCallback == null) return;

        lock (_lock)
        {
            if (_isAttemptingConnection || _isDiscovering) return;
            _isAttemptingConnection = true;
        }

        try
        {
            int currentAttempt;
            lock (_lock)
            {
                _retryCount++;
                currentAttempt = _retryCount;
                _lastRetryAttempt = DateTime.UtcNow;
            }

            // Trigger auto-discovery immediately on attempt #1 to find the server right away,
            // and re-probe every 5 attempts (5, 10, 15, ...) if disconnected
            if (currentAttempt == 1 || currentAttempt % 5 == 0)
            {
                _isDiscovering = true;
                _logger.LogInformation($"[AutoDiscovery] Connection attempt #{currentAttempt}. Initiating Auto-Discovery...");

                OnConnectionStatusChanged(new ConnectionStatusChangedEventArgs
                {
                    Status = currentAttempt == 1
                        ? "Mencari Server PC Management di jaringan lokal..."
                        : $"Gagal terhubung ({currentAttempt}x). Mencari Server PC Management di jaringan lokal...",
                    RetryCount = currentAttempt,
                    IsConnected = false,
                    LastAttempt = _lastRetryAttempt
                });

                try
                {
                    var currentUrl = _configuration["ServerSettings:BaseUrl"] ?? "http://localhost:5000";
                    using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(25));
                    var discoveredUrl = await _serverDiscoveryService.DiscoverServerAsync(currentUrl, cts.Token);

                    if (!string.IsNullOrEmpty(discoveredUrl))
                    {
                        _logger.LogInformation($"[AutoDiscovery] Server confirmed/found at: {discoveredUrl}");

                        OnConnectionStatusChanged(new ConnectionStatusChangedEventArgs
                        {
                            Status = $"Server ditemukan di {discoveredUrl}! Menghubungkan ulang...",
                            RetryCount = currentAttempt,
                            IsConnected = false,
                            LastAttempt = DateTime.UtcNow
                        });

                        if (_onServerDiscoveredCallback != null)
                        {
                            await _onServerDiscoveredCallback.Invoke(discoveredUrl);
                        }
                    }
                    else
                    {
                        _logger.LogWarning($"[AutoDiscovery] Server not found on local network after {currentAttempt} attempts.");
                        OnConnectionStatusChanged(new ConnectionStatusChangedEventArgs
                        {
                            Status = $"Server belum terdeteksi di jaringan lokal. Mencoba lagi (Percobaan {currentAttempt})...",
                            RetryCount = currentAttempt,
                            IsConnected = false,
                            LastAttempt = DateTime.UtcNow
                        });
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "[AutoDiscovery] Error during server discovery");
                }
                finally
                {
                    _isDiscovering = false;
                }
            }
            else
            {
                _logger.LogInformation($"Connection retry attempt #{currentAttempt}");
                OnConnectionStatusChanged(new ConnectionStatusChangedEventArgs
                {
                    Status = $"Menghubungkan ke PC Management System... (Percobaan {currentAttempt})",
                    RetryCount = currentAttempt,
                    IsConnected = false,
                    LastAttempt = _lastRetryAttempt
                });
            }

            // Attempt connection
            try
            {
                await _connectAsyncCallback.Invoke();
                _logger.LogInformation($"Connection retry attempt #{currentAttempt} completed successfully");
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, $"Connection retry attempt #{currentAttempt} failed: {ex.Message}");
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unhandled exception in OnRetryTimerElapsed");
        }
        finally
        {
            lock (_lock)
            {
                _isAttemptingConnection = false;
                if (_shouldRetry)
                {
                    _retryTimer.Stop();
                    _retryTimer.Start(); // Re-arm timer for next interval
                }
            }
        }
    }

    protected virtual void OnConnectionStatusChanged(ConnectionStatusChangedEventArgs e)
    {
        ConnectionStatusChanged?.Invoke(this, e);
    }

    public new void Dispose()
    {
        _retryTimer?.Dispose();
        GC.SuppressFinalize(this);
    }
}

public class ConnectionStatusChangedEventArgs : EventArgs
{
    public string Status { get; set; } = string.Empty;
    public int RetryCount { get; set; }
    public bool IsConnected { get; set; }
    public DateTime LastAttempt { get; set; }
}
