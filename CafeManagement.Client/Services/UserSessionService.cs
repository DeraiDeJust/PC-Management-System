using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Configuration;
using CafeManagement.Client.Services.Interfaces;
using CafeManagement.Application.DTOs;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Timers;
using Timer = System.Timers.Timer;

namespace CafeManagement.Client.Services;

public interface IUserSessionService
{
    event EventHandler<UserSessionEventArgs>? UserLoggedIn;
    event EventHandler<UserSessionEventArgs>? UserLoggedOut;
    event EventHandler<TimeWarningEventArgs>? TimeWarning;
    event EventHandler? SessionExpired;
    event EventHandler<string>? SessionStatusChanged;

    UserDto? CurrentUser { get; }
    SessionDto? CurrentSession { get; }
    bool IsUserLoggedIn { get; }
    bool IsSessionActive { get; }
    bool IsSessionPaused { get; }
    TimeSpan? TimeRemaining { get; }
    TimeSpan ServerClockOffset { get; }
    DateTime GetServerTimeUtc();
    void SyncServerClock(DateTime? serverTimeUtc);
    string? LastLoginError { get; }

    Task<bool> LoginUserAsync(string username, string password, int clientId);
    Task LogoutUserAsync();
    void PauseSession();
    void ResumeSession();
    void EndSessionLocally(int sessionId);
    void EndAnySessionLocally();
    Task RefreshSessionStatusAsync();
    Task ExtendSessionAsync(int additionalMinutes);
    Task RestoreSessionAsync(SessionDto session);
    void StartSessionMonitoring();
    void StopSessionMonitoring();
}

public class UserSessionService : IUserSessionService, IDisposable
{
    private readonly ILogger<UserSessionService> _logger;
    private readonly HttpClient _httpClient;
    private readonly ISignalRService _signalRService;
    private readonly ICafeManagementService _cafeService;
    private readonly Timer? _monitoringTimer;
    private readonly Timer? _countdownTimer;

    private UserDto? _currentUser;
    private SessionDto? _currentSession;
    private DateTime _sessionEndTime;
    private bool _isMonitoring;
    private bool _isSessionPaused = false;
    private TimeSpan? _frozenTimeRemaining;
    private DateTime _pauseStartTime;
    private TimeSpan _serverClockOffset = TimeSpan.Zero;
    private bool _hasSyncedServerClock = false;

    public event EventHandler<UserSessionEventArgs>? UserLoggedIn;
    public event EventHandler<UserSessionEventArgs>? UserLoggedOut;
    public event EventHandler<TimeWarningEventArgs>? TimeWarning;
    public event EventHandler? SessionExpired;
    public event EventHandler<string>? SessionStatusChanged;

    public UserDto? CurrentUser => _currentUser;
    public SessionDto? CurrentSession => _currentSession;
    public bool IsUserLoggedIn => _currentUser != null;
    public bool IsSessionPaused => _isSessionPaused;
    public bool IsSessionActive => _currentSession != null && (_isSessionPaused || _sessionEndTime > GetServerTimeUtc());
    public TimeSpan? TimeRemaining
    {
        get
        {
            if (_isSessionPaused && _frozenTimeRemaining.HasValue)
            {
                return _frozenTimeRemaining.Value;
            }
            if (!IsSessionActive) return null;
            var nowServer = GetServerTimeUtc();
            return _sessionEndTime > nowServer ? _sessionEndTime - nowServer : TimeSpan.Zero;
        }
    }
    public TimeSpan ServerClockOffset => _serverClockOffset;

    public DateTime GetServerTimeUtc()
    {
        return DateTime.UtcNow + _serverClockOffset;
    }

    public void SyncServerClock(DateTime? serverTimeUtc)
    {
        if (!serverTimeUtc.HasValue) return;

        var serverUtc = serverTimeUtc.Value.Kind == DateTimeKind.Utc
            ? serverTimeUtc.Value
            : (serverTimeUtc.Value.Kind == DateTimeKind.Local ? serverTimeUtc.Value.ToUniversalTime() : DateTime.SpecifyKind(serverTimeUtc.Value, DateTimeKind.Utc));

        var clientNow = DateTime.UtcNow;
        _serverClockOffset = serverUtc - clientNow;
        _hasSyncedServerClock = true;
        _logger.LogInformation("[TimeSync] Synchronized clock offset with server: {OffsetSeconds:F1}s (Server: {ServerUtc:HH:mm:ss} UTC, Client: {ClientUtc:HH:mm:ss} UTC)",
            _serverClockOffset.TotalSeconds, serverUtc, clientNow);
    }

    public string? LastLoginError { get; private set; }

    private readonly IConfiguration _configuration;
    private string _serverBaseUrl => _configuration["ServerSettings:BaseUrl"] ?? "http://localhost:5000";

    public UserSessionService(
        ILogger<UserSessionService> logger,
        HttpClient httpClient,
        ISignalRService signalRService,
        ICafeManagementService cafeService,
        IConfiguration configuration)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
        _signalRService = signalRService ?? throw new ArgumentNullException(nameof(signalRService));
        _cafeService = cafeService ?? throw new ArgumentNullException(nameof(cafeService));

        _configuration = configuration ?? throw new ArgumentNullException(nameof(configuration));

        // Setup monitoring timer (checks every 30 seconds)
        _monitoringTimer = new Timer(30000);
        _monitoringTimer.Elapsed += OnMonitoringTimerElapsed;

        // Setup countdown timer (updates every second)
        _countdownTimer = new Timer(1000);
        _countdownTimer.Elapsed += OnCountdownTimerElapsed;

        SetupSignalRHandlers();
    }

    public async Task<bool> LoginUserAsync(string username, string password, int clientId)
    {
        try
        {
            _logger.LogInformation($"Attempting user login: {username}");

            var loginRequest = new
            {
                Username = username,
                Password = password,
                ClientId = clientId
            };

            var response = await _httpClient.PostAsJsonAsync($"{_serverBaseUrl}/api/auth/login", loginRequest);

            if (response.IsSuccessStatusCode)
            {
                var loginResponse = await response.Content.ReadFromJsonAsync<UserLoginResponse>();
                if (loginResponse?.Success == true && loginResponse.User != null && loginResponse.Session != null)
                {
                    LastLoginError = null;
                    _currentUser = loginResponse.User;
                    _currentSession = loginResponse.Session;
                    SyncServerClock(_currentSession.ServerTimeUtc ?? response.Headers.Date?.UtcDateTime);
                    var startUtc = _currentSession.StartTime.Kind == DateTimeKind.Utc 
                        ? _currentSession.StartTime 
                        : (_currentSession.StartTime.Kind == DateTimeKind.Local ? _currentSession.StartTime.ToUniversalTime() : DateTime.SpecifyKind(_currentSession.StartTime, DateTimeKind.Utc));
                    _sessionEndTime = _currentSession.EndTime ?? startUtc.AddMinutes(_currentSession.DurationMinutes);

                    _logger.LogInformation($"User logged in successfully: {_currentUser.Username}, Session: {_currentSession.Id}");

                    // Notify server of session start
                    await _signalRService.NotifySessionStarted(_currentSession);

                    // Start session monitoring
                    StartSessionMonitoring();

                    // Raise events
                    UserLoggedIn?.Invoke(this, new UserSessionEventArgs
                    {
                        User = _currentUser,
                        Session = _currentSession,
                        TimeRemaining = TimeRemaining
                    });

                    SessionStatusChanged?.Invoke(this, $"Logged in as {_currentUser.Username}");

                    return true;
                }
                else
                {
                    LastLoginError = loginResponse?.Message ?? "Login gagal.";
                }
            }
            else
            {
                try
                {
                    var errorResponse = await response.Content.ReadFromJsonAsync<UserLoginResponse>();
                    LastLoginError = errorResponse?.Message ?? $"Login gagal ({response.StatusCode}).";
                }
                catch
                {
                    LastLoginError = "Login gagal. Periksa username dan kata sandi.";
                }
            }

            _logger.LogWarning($"Login failed for user: {username}. Reason: {LastLoginError}");
            SessionStatusChanged?.Invoke(this, LastLoginError);
            return false;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, $"Error during user login: {username}");
            LastLoginError = $"Terjadi kesalahan: {ex.Message}";
            SessionStatusChanged?.Invoke(this, LastLoginError);
            return false;
        }
    }

    public async Task LogoutUserAsync()
    {
        try
        {
            if (_currentUser == null && _currentSession == null)
            {
                _logger.LogWarning("No active user session to logout");
                return;
            }

            _logger.LogInformation("Logging out user: {Username}", _currentUser?.Username ?? "Unknown");

            // Stop monitoring first
            StopSessionMonitoring();

            var sessionToEnd = _currentSession;
            if (sessionToEnd == null)
            {
                try
                {
                    sessionToEnd = await _cafeService.GetCurrentSessionAsync();
                    if (sessionToEnd == null && _signalRService.ClientId > 0)
                    {
                        sessionToEnd = await _cafeService.GetActiveSessionAsync(_signalRService.ClientId);
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogDebug(ex, "Could not fetch active session during logout fallback");
                }
            }

            // End session on server first
            if (sessionToEnd != null)
            {
                try
                {
                    var response = await _httpClient.PostAsync($"{_serverBaseUrl}/api/sessions/{sessionToEnd.Id}/end", null);
                    if (response.IsSuccessStatusCode)
                    {
                        _logger.LogInformation("Successfully ended session {SessionId} on server via HTTP", sessionToEnd.Id);
                    }
                    else
                    {
                        _logger.LogWarning("HTTP POST end session returned {StatusCode}, attempting fallback via CafeManagementService", response.StatusCode);
                        await _cafeService.EndSessionAsync(sessionToEnd.Id);
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Failed to end session on server via HTTP, falling back to CafeManagementService");
                    try
                    {
                        await _cafeService.EndSessionAsync(sessionToEnd.Id);
                    }
                    catch (Exception fallbackEx)
                    {
                        _logger.LogError(fallbackEx, "Fallback EndSession via CafeManagementService also failed");
                    }
                }

                // Notify server of session end with status completed
                try
                {
                    sessionToEnd.Status = 1; // 1 = Completed
                    sessionToEnd.EndTime = DateTime.UtcNow;
                    await _signalRService.NotifySessionEnded(sessionToEnd);
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Failed to notify SignalR of session end");
                }
            }

            // Raise logged out event
            var oldUser = _currentUser;
            var oldSession = _currentSession ?? sessionToEnd;

            _currentUser = null;
            _currentSession = null;
            _sessionEndTime = DateTime.UtcNow;
            _isSessionPaused = false;
            _frozenTimeRemaining = null;

            UserLoggedOut?.Invoke(this, new UserSessionEventArgs
            {
                User = oldUser,
                Session = oldSession,
                TimeRemaining = null
            });

            SessionStatusChanged?.Invoke(this, "Logged out successfully");

            _logger.LogInformation($"User logged out successfully: {oldUser.Username}");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error during user logout");
            SessionStatusChanged?.Invoke(this, $"Logout error: {ex.Message}");
        }
    }

    public void PauseSession()
    {
        if (_isSessionPaused || _currentSession == null) return;
        _isSessionPaused = true;
        _pauseStartTime = GetServerTimeUtc();
        _frozenTimeRemaining = IsSessionActive ? (_sessionEndTime > _pauseStartTime ? _sessionEndTime - _pauseStartTime : TimeSpan.Zero) : TimeSpan.Zero;
        _countdownTimer?.Stop();
        _monitoringTimer?.Stop();

        _logger.LogInformation("Session {SessionId} paused locally. Frozen time: {FrozenTime}", _currentSession.Id, _frozenTimeRemaining);

        var sessionId = _currentSession.Id;
        _ = Task.Run(async () =>
        {
            try
            {
                await _httpClient.PostAsync($"{_serverBaseUrl}/api/sessions/{sessionId}/pause", null);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to notify server of session pause");
            }
        });
    }

    public void ResumeSession()
    {
        if (!_isSessionPaused) return;
        _isSessionPaused = false;
        var nowServer = GetServerTimeUtc();
        var pauseDuration = nowServer > _pauseStartTime ? nowServer - _pauseStartTime : TimeSpan.Zero;
        if (_sessionEndTime > DateTime.MinValue)
        {
            _sessionEndTime = _sessionEndTime.Add(pauseDuration);
        }
        var sessionId = _currentSession?.Id;
        _frozenTimeRemaining = null;
        _countdownTimer?.Start();
        _monitoringTimer?.Start();

        _logger.LogInformation("Session {SessionId} resumed locally. Paused duration: {PauseDuration}", sessionId, pauseDuration);

        if (sessionId.HasValue)
        {
            _ = Task.Run(async () =>
            {
                try
                {
                    await _httpClient.PostAsync($"{_serverBaseUrl}/api/sessions/{sessionId.Value}/resume", null);
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Failed to notify server of session resume");
                }
            });
        }
    }

    public void EndSessionLocally(int sessionId)
    {
        if (_currentSession != null && sessionId != 0 && _currentSession.Id != sessionId)
            return;

        EndAnySessionLocally();
    }

    public void EndAnySessionLocally()
    {
        if (_currentUser == null && _currentSession == null)
        {
            StopSessionMonitoring();
            return;
        }

        var endedUser = _currentUser;
        var endedSession = _currentSession;
        StopSessionMonitoring();
        _currentUser = null;
        _currentSession = null;
        _sessionEndTime = DateTime.UtcNow;
        _isSessionPaused = false;
        _frozenTimeRemaining = null;

        UserLoggedOut?.Invoke(this, new UserSessionEventArgs
        {
            User = endedUser,
            Session = endedSession,
            TimeRemaining = null
        });
        SessionStatusChanged?.Invoke(this, "Session ended by administrator");
        _logger.LogInformation("Locally ended session for user {Username}", endedUser?.Username ?? "Admin/Guest");
    }

    public async Task RefreshSessionStatusAsync()
    {
        try
        {
            if (_currentSession == null)
                return;

            // Get current session status from server
            var response = await _httpClient.GetAsync($"{_serverBaseUrl}/api/sessions/{_currentSession.Id}");

            if (response.IsSuccessStatusCode)
            {
                var updatedSession = await response.Content.ReadFromJsonAsync<SessionDto>();
                if (updatedSession != null)
                {
                    var durationChanged = _currentSession.DurationMinutes != updatedSession.DurationMinutes;
                    var oldDuration = _currentSession.DurationMinutes;
                    _currentSession = updatedSession;
                    SyncServerClock(updatedSession.ServerTimeUtc ?? response.Headers.Date?.UtcDateTime);

                    var startUtc = _currentSession.StartTime.Kind == DateTimeKind.Utc 
                        ? _currentSession.StartTime 
                        : (_currentSession.StartTime.Kind == DateTimeKind.Local ? _currentSession.StartTime.ToUniversalTime() : DateTime.SpecifyKind(_currentSession.StartTime, DateTimeKind.Utc));
                    _sessionEndTime = _currentSession.EndTime ?? startUtc.AddMinutes(_currentSession.DurationMinutes);

                    if (_isSessionPaused && durationChanged)
                    {
                        var addedMinutes = updatedSession.DurationMinutes - oldDuration;
                        if (_frozenTimeRemaining.HasValue && addedMinutes > 0)
                        {
                            _frozenTimeRemaining = _frozenTimeRemaining.Value.Add(TimeSpan.FromMinutes(addedMinutes));
                        }
                        else
                        {
                            _frozenTimeRemaining = _sessionEndTime > _pauseStartTime ? _sessionEndTime - _pauseStartTime : TimeSpan.FromMinutes(updatedSession.DurationMinutes);
                        }
                    }

                    _logger.LogDebug($"Session status refreshed: {_currentSession.Status}, End time: {_sessionEndTime}");

                    if (durationChanged)
                    {
                        SessionStatusChanged?.Invoke(this, $"Durasi sesi diperbarui: {updatedSession.DurationMinutes} menit");
                    }
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error refreshing session status");
        }
    }

    public async Task ExtendSessionAsync(int additionalMinutes)
    {
        try
        {
            if (_currentSession == null)
            {
                _logger.LogWarning("No active session to extend");
                return;
            }

            _logger.LogInformation($"Extending session by {additionalMinutes} minutes");

            var extendRequest = new { AdditionalMinutes = additionalMinutes };
            var response = await _httpClient.PostAsJsonAsync($"{_serverBaseUrl}/api/sessions/{_currentSession.Id}/extend", extendRequest);

            if (response.IsSuccessStatusCode)
            {
                await RefreshSessionStatusAsync();

                TimeWarning?.Invoke(this, new TimeWarningEventArgs
                {
                    MinutesRemaining = (int)TimeRemaining?.TotalMinutes,
                    Message = $"Session extended by {additionalMinutes} minutes"
                });

                SessionStatusChanged?.Invoke(this, $"Session extended by {additionalMinutes} minutes");
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error extending session");
            SessionStatusChanged?.Invoke(this, $"Error extending session: {ex.Message}");
        }
    }

    public void StartSessionMonitoring()
    {
        if (_isMonitoring || _currentSession == null)
            return;

        _logger.LogInformation("Starting session monitoring");
        _isMonitoring = true;
        _monitoringTimer?.Start();
        _countdownTimer?.Start();
    }

    public void StopSessionMonitoring()
    {
        if (!_isMonitoring)
            return;

        _logger.LogInformation("Stopping session monitoring");
        _isMonitoring = false;
        _monitoringTimer?.Stop();
        _countdownTimer?.Stop();
    }

    public async Task RestoreSessionAsync(SessionDto session)
    {
        try
        {
            var username = session.User?.Username ?? "Unknown";
            _logger.LogInformation($"Restoring session for user: {username}");

            // Use the user from session if available, otherwise create a minimal user DTO
            _currentUser = session.User ?? new UserDto
            {
                Id = session.UserId,
                Username = username,
                Email = "",
                Role = 0, // User role
                IsActive = true
            };

            _currentSession = session;
            SyncServerClock(session.ServerTimeUtc);
            var startUtc = session.StartTime.Kind == DateTimeKind.Utc 
                ? session.StartTime 
                : (session.StartTime.Kind == DateTimeKind.Local ? session.StartTime.ToUniversalTime() : DateTime.SpecifyKind(session.StartTime, DateTimeKind.Utc));
            _sessionEndTime = session.EndTime ?? startUtc.AddMinutes(session.DurationMinutes);

            _logger.LogInformation($"Session restored successfully: User {_currentUser.Username}, Session: {_currentSession.Id}");

            // Start session monitoring
            StartSessionMonitoring();

            // Raise events
            UserLoggedIn?.Invoke(this, new UserSessionEventArgs
            {
                User = _currentUser,
                Session = _currentSession,
                TimeRemaining = TimeRemaining
            });

            SessionStatusChanged?.Invoke(this, $"Session restored for {_currentUser.Username}");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error restoring session");
            SessionStatusChanged?.Invoke(this, $"Error restoring session: {ex.Message}");
        }
    }

    private void SetupSignalRHandlers()
    {
        _signalRService.SessionExtended += OnSessionExtended;
        _signalRService.SessionEnded += EndSessionLocally;
    }

    private void OnSessionExtended(SessionDto session)
    {
        if (_currentSession == null || (_currentSession.Id != session.Id && session.Id != 0))
            return;

        var oldDuration = _currentSession.DurationMinutes;
        _currentSession = session;
            SyncServerClock(session.ServerTimeUtc);

        var startUtc = session.StartTime.Kind == DateTimeKind.Utc 
            ? session.StartTime 
            : (session.StartTime.Kind == DateTimeKind.Local ? session.StartTime.ToUniversalTime() : DateTime.SpecifyKind(session.StartTime, DateTimeKind.Utc));

        _sessionEndTime = session.EndTime ?? startUtc.AddMinutes(session.DurationMinutes);

        if (_isSessionPaused)
        {
            var addedMinutes = session.DurationMinutes - oldDuration;
            if (_frozenTimeRemaining.HasValue && addedMinutes > 0)
            {
                _frozenTimeRemaining = _frozenTimeRemaining.Value.Add(TimeSpan.FromMinutes(addedMinutes));
            }
            else
            {
                _frozenTimeRemaining = _sessionEndTime > _pauseStartTime ? _sessionEndTime - _pauseStartTime : TimeSpan.FromMinutes(session.DurationMinutes);
            }
        }

        _logger.LogInformation("Session {SessionId} extended. Duration: {DurationMinutes} mins. End time: {EndTime}. Paused: {IsPaused}",
            session.Id, session.DurationMinutes, _sessionEndTime, _isSessionPaused);

        SessionStatusChanged?.Invoke(this, $"Durasi sesi ditambah oleh administrator. Total durasi: {session.DurationMinutes} menit");
    }

    private void ExpireCurrentSessionLocally()
    {
        if (_currentSession == null && _currentUser == null)
            return;

        StopSessionMonitoring();
        var endedUser = _currentUser;
        var endedSession = _currentSession;
        _currentUser = null;
        _currentSession = null;
        _sessionEndTime = DateTime.MinValue;
        _isSessionPaused = false;
        _frozenTimeRemaining = null;

        UserLoggedOut?.Invoke(this, new UserSessionEventArgs
        {
            User = endedUser,
            Session = endedSession,
            TimeRemaining = null
        });
        SessionExpired?.Invoke(this, EventArgs.Empty);
        SessionStatusChanged?.Invoke(this, "Waktu sesi telah habis.");

        if (endedSession != null)
        {
            _ = Task.Run(async () =>
            {
                try
                {
                    await _cafeService.EndSessionAsync(endedSession.Id);
                }
                catch
                {
                    // Ignore background cleanup errors
                }
            });
        }
    }

    private async void OnMonitoringTimerElapsed(object? sender, ElapsedEventArgs e)
    {
        await RefreshSessionStatusAsync();

        if (IsSessionActive)
        {
            _logger.LogDebug($"Session active. Time remaining: {TimeRemaining?.TotalMinutes:F1} minutes");
        }
        else
        {
            _logger.LogInformation("Session expired or ended");
            ExpireCurrentSessionLocally();
        }
    }

    private void OnCountdownTimerElapsed(object? sender, ElapsedEventArgs e)
    {
        if (!IsSessionActive)
        {
            if (_currentSession != null && _sessionEndTime <= GetServerTimeUtc())
            {
                _logger.LogInformation("Session expired locally via countdown timer");
                ExpireCurrentSessionLocally();
            }
            return;
        }

        var remaining = TimeRemaining;
        if (remaining.HasValue)
        {
            var totalMinutes = (int)remaining.Value.TotalMinutes;

            // Trigger time warnings at specific intervals
            if (totalMinutes == 5 || totalMinutes == 1)
            {
                TimeWarning?.Invoke(this, new TimeWarningEventArgs
                {
                    MinutesRemaining = totalMinutes,
                    Message = $"Sisa waktu {totalMinutes} menit! Harap segera logout dari semua akun Anda."
                });
            }
        }
    }

    public void Dispose()
    {
        _signalRService.SessionExtended -= OnSessionExtended;
        _signalRService.SessionEnded -= EndSessionLocally;
        StopSessionMonitoring();
        _monitoringTimer?.Dispose();
        _countdownTimer?.Dispose();
    }
}

// Event argument classes
public class UserSessionEventArgs : EventArgs
{
    public UserDto? User { get; set; }
    public SessionDto? Session { get; set; }
    public TimeSpan? TimeRemaining { get; set; }
}

public class TimeWarningEventArgs : EventArgs
{
    public int MinutesRemaining { get; set; }
    public string Message { get; set; } = "";
}

// Response DTOs
public class UserLoginResponse
{
    public bool Success { get; set; }
    public string Message { get; set; } = "";
    public UserDto? User { get; set; }
    public SessionDto? Session { get; set; }
}
