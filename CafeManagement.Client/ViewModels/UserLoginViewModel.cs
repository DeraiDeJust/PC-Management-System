using Microsoft.Extensions.Logging;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Input;
using System.Windows;
using CafeManagement.Client.Services;
using CafeManagement.Client.Services.Interfaces;
using CafeManagement.Client.Views;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using System.Timers;
using Timer = System.Timers.Timer;

namespace CafeManagement.Client.ViewModels;

public partial class UserLoginViewModel : ObservableObject, IDisposable
{
    public event EventHandler? UserLoginSuccess;
    public event EventHandler? HideDashboardRequested;

    private readonly IUserSessionService _userSessionService;
    private readonly ICafeManagementService _cafeService;
    private readonly ILockScreenService _lockScreenService;
    private readonly ISystemTrayService _systemTrayService;
    private readonly ISignalRService _signalRService;
    private readonly ILogger<UserLoginViewModel> _logger;

    [ObservableProperty]
    private string _username = "";

    [ObservableProperty]
    private string _password = "";

    [ObservableProperty]
    private string _statusMessage = "Please enter your credentials";

    [ObservableProperty]
    private bool _isLoggingIn = false;

    [ObservableProperty]
    private bool _canLogin = true;

    [ObservableProperty]
    private bool _showTimeRemaining = false;

    [ObservableProperty]
    private string _timeRemainingFormatted = "";

    [ObservableProperty]
    private string _currentUserName = "";

    [ObservableProperty]
    private string _sessionStartTimeFormatted = "";


    [ObservableProperty]
    private string _usageTimeFormatted = "00:00:00";

    [ObservableProperty]
    private string _connectionStatus = "Connecting...";

    [ObservableProperty]
    private bool _isConnected = false;

    [ObservableProperty]
    private string _clientInfo = "";

    [ObservableProperty]
    private bool _isUserLoggedIn = false;

    [ObservableProperty]
    private bool _isAdminSession = false;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEditUsername))]
    [NotifyPropertyChangedFor(nameof(LoginCardTitle))]
    [NotifyPropertyChangedFor(nameof(LoginCardSubtitle))]
    [NotifyPropertyChangedFor(nameof(LoginButtonText))]
    [NotifyPropertyChangedFor(nameof(LoginButtonIcon))]
    [NotifyPropertyChangedFor(nameof(StatusPillIcon))]
    [NotifyPropertyChangedFor(nameof(StatusPillText))]
    [NotifyPropertyChangedFor(nameof(HeaderBadgeBackground))]
    [NotifyPropertyChangedFor(nameof(HeaderBadgeIcon))]
    private bool _isSessionPaused = false;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusPillText))]
    private string _pausedRemainingTimeFormatted = "00:00:00";

    [ObservableProperty]
    private bool _isTimeWarningActive = false;

    public bool CanEditUsername => !IsSessionPaused;
    public string LoginCardTitle => IsSessionPaused ? "SESI DIJEDA" : "LOGIN PENGGUNA";
    public string LoginCardSubtitle => IsSessionPaused ? "Masukkan kata sandi untuk melanjutkan sesi aktif" : "Masukkan kredensial akun untuk memulai sesi";
    public string LoginButtonText => IsSessionPaused ? "BUKA KUNCI SESI" : "Login";
    public string LoginButtonIcon => IsSessionPaused ? "\U0001F513" : "\u27A1\uFE0F";
    public string StatusPillIcon => IsSessionPaused ? "\u23F8\uFE0F" : "\U0001F512";
    public string StatusPillText => IsSessionPaused ? $"Sesi Sedang Dijeda \u2014 Sisa Waktu: {PausedRemainingTimeFormatted}" : "Komputer Terkunci";
    public string HeaderBadgeBackground => IsSessionPaused ? "#F59E0B" : "#2563EB";
    public string HeaderBadgeIcon => IsSessionPaused ? "\u23F8\uFE0F" : "\U0001F464";

    private int? _clientId;
    private readonly Timer? _updateTimer;
    private DateTime _sessionStartTime;
    private DateTime _pauseStartTime = DateTime.MinValue;

    public void StartAdminSession()
    {
        IsAdminSession = true;
        IsUserLoggedIn = true;
        CanLogin = false;
        CurrentUserName = "Administrator";
        Username = "admin";
        TimeRemainingFormatted = "Unlimited";
        _sessionStartTime = DateTime.UtcNow;
        SessionStartTimeFormatted = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
        UsageTimeFormatted = "00:00:00";
        ShowTimeRemaining = true;
        IsTimeWarningActive = false;
        StatusMessage = "Sesi Administrator aktif";
        _updateTimer?.Start();
    }

    public UserLoginViewModel(
        IUserSessionService userSessionService,
        ICafeManagementService cafeService,
        ILockScreenService lockScreenService,
        ISystemTrayService systemTrayService,
        ISignalRService signalRService,
        ILogger<UserLoginViewModel> logger)
    {
        _userSessionService = userSessionService ?? throw new ArgumentNullException(nameof(userSessionService));
        _cafeService = cafeService ?? throw new ArgumentNullException(nameof(cafeService));
        _lockScreenService = lockScreenService ?? throw new ArgumentNullException(nameof(lockScreenService));
        _systemTrayService = systemTrayService ?? throw new ArgumentNullException(nameof(systemTrayService));
        _signalRService = signalRService ?? throw new ArgumentNullException(nameof(signalRService));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));

        // Setup update timer (updates every second)
        _updateTimer = new Timer(1000);
        _updateTimer.Elapsed += OnUpdateTimerElapsed;
        _updateTimer.AutoReset = true;

        SetupEventHandlers();
        UpdateClientInfo();
    }

    [RelayCommand]
    private async Task LoginAsync()
    {
        _logger.LogInformation("Login button clicked! Username: '{Username}', Has Password: {HasPassword}", Username, !string.IsNullOrEmpty(Password));

        if (string.IsNullOrWhiteSpace(Username) || string.IsNullOrWhiteSpace(Password))
        {
            _logger.LogWarning("Login failed: Empty username or password");
            StatusMessage = "Please enter both username and password";
            return;
        }

        try
        {
            _logger.LogInformation("Starting login process for user: {Username}", Username);
            IsLoggingIn = true;
            CanLogin = false;
            StatusMessage = "Logging in...";

            if (_clientId == null)
            {
                var clientDto = await _cafeService.GetCurrentClientAsync();
                if (clientDto != null)
                {
                    _clientId = clientDto.Id;
                }
            }

            if (_clientId == null)
            {
                _logger.LogError("Login failed: Client ID is null");
                StatusMessage = "Error: Komputer klien belum terdaftar di server.";
                return;
            }

            System.Diagnostics.Debug.WriteLine("DEBUG: About to call _userSessionService.LoginUserAsync");
            var success = await _userSessionService.LoginUserAsync(Username, Password, _clientId.Value);
            System.Diagnostics.Debug.WriteLine($"DEBUG: _userSessionService.LoginUserAsync returned: {success}");

            _logger.LogInformation("Login result for user {Username}: {Success}", Username, success);
            System.Diagnostics.Debug.WriteLine("DEBUG: Reached login result processing");
            System.Diagnostics.Debug.WriteLine($"Login success value: {success}");

            if (success)
            {
                _logger.LogInformation("Login successful for user: {Username}", Username);
                _userSessionService.ResumeSession();
                if (_pauseStartTime != DateTime.MinValue)
                {
                    var nowServer = _userSessionService.GetServerTimeUtc();
                    var pausedSpan = nowServer > _pauseStartTime ? nowServer - _pauseStartTime : TimeSpan.Zero;
                    _sessionStartTime = _sessionStartTime.Add(pausedSpan);
                    _pauseStartTime = DateTime.MinValue;
                }
                IsSessionPaused = false;
                Password = ""; // Clear password for security
                StatusMessage = $"Welcome, {_userSessionService.CurrentUser?.Username}!";

                if (_userSessionService.CurrentSession != null)
                {
                    var session = _userSessionService.CurrentSession;
                    CurrentUserName = _userSessionService.CurrentUser?.Username ?? "";
                    SessionStartTimeFormatted = session.StartTime.ToString("yyyy-MM-dd HH:mm:ss");
                    ShowTimeRemaining = true;
                }

                // Trigger login success event for LockScreenWindow to handle the single dashboard transition
                UserLoginSuccess?.Invoke(this, EventArgs.Empty);
            }
            else
            {
                _logger.LogWarning("Login failed for user: {Username}", Username);
                StatusMessage = _userSessionService.LastLoginError ?? "Login gagal. Periksa username dan kata sandi Anda.";
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error during login");
            StatusMessage = "Login error. Please try again.";
        }
        finally
        {
            IsLoggingIn = false;
            CanLogin = true;
        }
    }

    [RelayCommand]
    public void PauseSession()
    {
        if (!IsUserLoggedIn) return;
        _logger.LogInformation("Pausing session for user: {Username}", CurrentUserName);
        IsSessionPaused = true;
        _userSessionService.PauseSession();

        if (_userSessionService.TimeRemaining.HasValue)
        {
            var rem = _userSessionService.TimeRemaining.Value;
            PausedRemainingTimeFormatted = $"{rem.Hours:D2}:{rem.Minutes:D2}:{rem.Seconds:D2}";
        }
        else if (!string.IsNullOrEmpty(TimeRemainingFormatted))
        {
            PausedRemainingTimeFormatted = TimeRemainingFormatted;
        }
        else
        {
            PausedRemainingTimeFormatted = "00:00:00";
        }

        _pauseStartTime = _userSessionService.GetServerTimeUtc();
        StatusMessage = string.Empty;
        Password = string.Empty;
        _lockScreenService.ShowLockScreenForPausedSession();
    }

    [RelayCommand]
    private async Task LogoutAsync()
    {
        try
        {
            StatusMessage = "Logging out...";
            await _userSessionService.LogoutUserAsync();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error during logout");
            StatusMessage = "Logout error. Please try again.";
        }
        finally
        {
            IsAdminSession = false;
            IsSessionPaused = false;
            Username = "";
            Password = "";
            ShowTimeRemaining = false;
            TimeRemainingFormatted = "";
            CurrentUserName = "";
            SessionStartTimeFormatted = "";
            UsageTimeFormatted = "00:00:00";
            IsUserLoggedIn = false;
            CanLogin = true;
            IsLoggingIn = false;
            _updateTimer?.Stop();

            HideDashboardRequested?.Invoke(this, EventArgs.Empty);

            System.Windows.Application.Current.Dispatcher.Invoke(() =>
            {
                foreach (Window window in System.Windows.Application.Current.Windows)
                {
                    if (window is UserDashboardWindow dashboard)
                    {
                        dashboard.Hide();
                    }
                }

                _lockScreenService.ShowLockScreen();
            });

            StatusMessage = "Logged out successfully";
        }
    }

    [RelayCommand]
    private async Task ExtendSessionAsync()
    {
        if (_userSessionService.CurrentSession == null)
            return;

        try
        {
            StatusMessage = "Extending session...";
            await _userSessionService.ExtendSessionAsync(30); // Extend by 30 minutes
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error extending session");
            StatusMessage = "Error extending session.";
        }
    }

    [RelayCommand]
    private async Task RequestUnlockAsync()
    {
        try
        {
            if (await _cafeService.RequestUnlockAsync())
            {
                StatusMessage = "Unlock request sent to administrator";
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error requesting unlock");
            StatusMessage = "Error requesting unlock.";
        }
    }

    [RelayCommand]
    public async Task InitializeAsync()
    {
        try
        {
            _logger.LogInformation("UserLoginViewModel InitializeAsync started");
            StatusMessage = "Initializing client...";

            // Register client with server
            _logger.LogInformation("Registering client with server");
            await _cafeService.RegisterClientAsync();

            // Get client ID for login
            _logger.LogInformation("Getting current client information");
            var clientDto = await _cafeService.GetCurrentClientAsync();
            if (clientDto != null)
            {
                _clientId = clientDto.Id;
                _logger.LogInformation("Client registered successfully with ID: {ClientId}", _clientId);

                // Check if there's an existing active session for this client
                _logger.LogInformation("Checking for existing active session for client {ClientId}", _clientId);
                var existingSession = await _cafeService.GetActiveSessionAsync(_clientId.Value);

                if (existingSession != null)
                {
                    var username = existingSession.User?.Username ?? "Unknown";
                    _logger.LogInformation("Found existing active session for user: {Username}, ending session to start fresh", username);

                    // End the existing session and save time
                    try
                    {
                        await _cafeService.EndSessionAsync(existingSession.Id);
                        _logger.LogInformation("Previous session ended successfully for user: {Username}", username);
                    }
                    catch (Exception ex)
                    {
                        _logger.LogError(ex, "Error ending previous session for user: {Username}", username);
                    }
                }

                // Always show login form after ending any existing session
                StatusMessage = "Ready for login";
                ConnectionStatus = "Connected";
                IsConnected = true;

                // Clear any previous session display data
                ShowTimeRemaining = false;
                TimeRemainingFormatted = "";
                CurrentUserName = "";
                SessionStartTimeFormatted = "";
                UsageTimeFormatted = "00:00:00";
                IsUserLoggedIn = false;
            }
            else
            {
                _logger.LogWarning("GetCurrentClientAsync returned null - client registration failed");
                StatusMessage = "Error: Could not register client";
                ConnectionStatus = "Connection failed";
                IsConnected = false;
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error initializing login view model");
            StatusMessage = $"Initialization error: {ex.Message}";
            ConnectionStatus = "Connection failed";
            IsConnected = false;
        }
    }

    private void SetupEventHandlers()
    {
        _userSessionService.UserLoggedIn += OnUserLoggedIn;
        _userSessionService.UserLoggedOut += OnUserLoggedOut;
        _userSessionService.TimeWarning += OnTimeWarning;
        _userSessionService.SessionExpired += OnSessionExpired;
        _userSessionService.SessionStatusChanged += OnSessionStatusChanged;
        _signalRService.ConnectionStatusChanged += (sender, args) =>
        {
            System.Windows.Application.Current?.Dispatcher.Invoke(() =>
            {
                ConnectionStatus = args.Status;
                IsConnected = args.IsConnected;
            });
        };
    }

    private void OnUserLoggedIn(object? sender, UserSessionEventArgs args)
    {
        System.Windows.Application.Current.Dispatcher.Invoke(() =>
        {
            IsUserLoggedIn = true;
            if (args.Session != null)
            {
                _sessionStartTime = args.Session.StartTime.Kind == DateTimeKind.Utc 
                    ? args.Session.StartTime 
                    : (args.Session.StartTime.Kind == DateTimeKind.Local ? args.Session.StartTime.ToUniversalTime() : DateTime.SpecifyKind(args.Session.StartTime, DateTimeKind.Utc));
                SessionStartTimeFormatted = _sessionStartTime.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss");
            }
            _updateTimer?.Start();
        });
    }

    public void ResetToLoggedOutState()
    {
        var app = System.Windows.Application.Current;
        if (app == null) return;

        app.Dispatcher.Invoke(() =>
        {
            IsAdminSession = false;
            IsUserLoggedIn = false;
            IsSessionPaused = false;
            PausedRemainingTimeFormatted = "00:00:00";
            _pauseStartTime = DateTime.MinValue;
            CanLogin = true;
            IsLoggingIn = false;
            Username = "";
            Password = "";
            ShowTimeRemaining = false;
            CurrentUserName = "";
            SessionStartTimeFormatted = "";
            UsageTimeFormatted = "00:00:00";
            TimeRemainingFormatted = "00:00:00";
            IsTimeWarningActive = false;
            StatusMessage = "Komputer Siap Digunakan - Silakan Login";
            _updateTimer?.Stop();

            HideDashboardRequested?.Invoke(this, EventArgs.Empty);

            foreach (Window window in app.Windows)
            {
                if (window is UserDashboardWindow dashboard)
                {
                    dashboard.Hide();
                }
            }
        });
    }

    private void OnUserLoggedOut(object? sender, EventArgs args)
    {
        ResetToLoggedOutState();
        _lockScreenService.ShowLockScreen();
    }

    private void OnTimeWarning(object? sender, TimeWarningEventArgs args)
    {
        System.Windows.Application.Current.Dispatcher.Invoke(() =>
        {
            StatusMessage = args.Message;
        });
    }

    private void OnSessionExpired(object? sender, EventArgs args)
    {
        System.Windows.Application.Current.Dispatcher.Invoke(() =>
        {
            IsAdminSession = false;
            IsUserLoggedIn = false;
            IsSessionPaused = false;
            CanLogin = true;
            IsLoggingIn = false;
            Password = "";
            ShowTimeRemaining = false;
            CurrentUserName = "";
            SessionStartTimeFormatted = "";
            UsageTimeFormatted = "00:00:00";
            TimeRemainingFormatted = "00:00:00";
            IsTimeWarningActive = false;
            StatusMessage = "Waktu sesi habis! Silakan minta operator menambah kuota waktu, lalu login kembali.";
            _updateTimer?.Stop();

            HideDashboardRequested?.Invoke(this, EventArgs.Empty);

            foreach (Window window in System.Windows.Application.Current.Windows)
            {
                if (window is UserDashboardWindow dashboard)
                {
                    dashboard.Hide();
                }
            }

            _lockScreenService.ShowLockScreen();
        });
    }

    private void OnSessionStatusChanged(object? sender, string message)
    {
        System.Windows.Application.Current.Dispatcher.Invoke(() =>
        {
            StatusMessage = message;
            UpdateTimeRemaining();
            if (IsSessionPaused && _userSessionService.TimeRemaining.HasValue)
            {
                var rem = _userSessionService.TimeRemaining.Value;
                PausedRemainingTimeFormatted = $"{rem.Hours:D2}:{rem.Minutes:D2}:{rem.Seconds:D2}";
            }
        });
    }

    public void Dispose()
    {
        _userSessionService.UserLoggedIn -= OnUserLoggedIn;
        _userSessionService.UserLoggedOut -= OnUserLoggedOut;
        _userSessionService.TimeWarning -= OnTimeWarning;
        _userSessionService.SessionExpired -= OnSessionExpired;
        _userSessionService.SessionStatusChanged -= OnSessionStatusChanged;

        _updateTimer?.Stop();
        _updateTimer?.Dispose();
    }

    private void UpdateClientInfo()
    {
        try
        {
            var computerName = Environment.MachineName;
            var localIp = "127.0.0.1"; // This should come from system service
            ClientInfo = $"{computerName} - {localIp}";
        }
        catch
        {
            ClientInfo = "Client Computer";
        }
    }

    partial void OnUsernameChanged(string value)
    {
        CanLogin = !string.IsNullOrWhiteSpace(value) && !string.IsNullOrWhiteSpace(Password) && !IsLoggingIn;
    }

    partial void OnPasswordChanged(string value)
    {
        CanLogin = !string.IsNullOrWhiteSpace(Username) && !string.IsNullOrWhiteSpace(value) && !IsLoggingIn;
    }

    [RelayCommand]
    private void HideToTray()
    {
        try
        {
            _logger.LogInformation("Hiding application to system tray");
            _systemTrayService.Hide();
            HideDashboardRequested?.Invoke(this, EventArgs.Empty);
            StatusMessage = "Application hidden to system tray";
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error hiding application to system tray");
        }
    }

    public void UpdateTimeRemaining()
    {
        if (IsAdminSession)
        {
            TimeRemainingFormatted = "Unlimited";
            IsTimeWarningActive = false;
            return;
        }

        if (_userSessionService.TimeRemaining.HasValue)
        {
            var remaining = _userSessionService.TimeRemaining.Value;
            TimeRemainingFormatted = $"{remaining.Hours:D2}:{remaining.Minutes:D2}:{remaining.Seconds:D2}";

            // Peringatan ketika waktu tersisa <= 5 menit (300 detik)
            bool shouldWarn = remaining.TotalSeconds > 0 && remaining.TotalSeconds <= 300;
            if (IsTimeWarningActive != shouldWarn)
            {
                IsTimeWarningActive = shouldWarn;
            }
        }
        else
        {
            IsTimeWarningActive = false;
        }
    }

    private void OnUpdateTimerElapsed(object? sender, ElapsedEventArgs e)
    {
        if (!IsUserLoggedIn || IsSessionPaused)
            return;

        try
        {
            // Update time remaining
            UpdateTimeRemaining();

            // Calculate usage time
            var nowServer = _userSessionService.GetServerTimeUtc();
            var usageDuration = nowServer > _sessionStartTime ? nowServer - _sessionStartTime : TimeSpan.Zero;
            UsageTimeFormatted = $"{usageDuration.Hours:D2}:{usageDuration.Minutes:D2}:{usageDuration.Seconds:D2}";

        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error updating timer display");
        }
    }

}

