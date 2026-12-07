using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;
using System.Globalization;
using System.Windows.Data;
using System.ComponentModel;
using Microsoft.Extensions.Configuration;
using CafeManagement.Client.Services;
using CafeManagement.Client.ViewModels;
using CafeManagement.Client.Services.Interfaces;
using CafeManagement.Application.DTOs;
using CafeManagement.Client.Helpers;
using Microsoft.Extensions.DependencyInjection;

namespace CafeManagement.Client.Views;

public partial class LockScreenWindow : Window, INotifyPropertyChanged
{
    private readonly LockScreenViewModel _viewModel;
    private readonly UserLoginViewModel _userLoginViewModel;
    private readonly ISystemTrayService _systemTrayService;
    private readonly ISystemService _systemService;
    private readonly ILockScreenService _lockScreenService;
    private readonly IAdminAccessService _adminAccessService;
    private readonly IUserSessionService _userSessionService;
    private readonly DispatcherTimer _clockTimer;
    private readonly Random _random = new();
    private readonly List<Ellipse> _particles = new();
    private UserDashboardWindow? _dashboardWindow;
    private bool _isTransitioning = false;
    private bool _isShowingLockScreen = false;
    private bool _isPasswordRevealed = false;

    private static readonly SolidColorBrush _inputFocusBorderBrush = new(System.Windows.Media.Color.FromRgb(0x2C, 0x5D, 0x9E));
    private static readonly SolidColorBrush _inputDefaultBorderBrush = new(System.Windows.Media.Color.FromRgb(0xCB, 0xD5, 0xE1));
    private static readonly SolidColorBrush _inputDefaultBackgroundBrush = new(System.Windows.Media.Color.FromRgb(0xFA, 0xFC, 0xFF));
    private static readonly SolidColorBrush _eyeDefaultBrush = new(System.Windows.Media.Color.FromRgb(0x94, 0xA3, 0xB8));
    private static readonly SolidColorBrush _eyeActiveBrush = new(System.Windows.Media.Color.FromRgb(0x25, 0x63, 0xEB));

    static LockScreenWindow()
    {
        _inputFocusBorderBrush.Freeze();
        _inputDefaultBorderBrush.Freeze();
        _inputDefaultBackgroundBrush.Freeze();
        _eyeDefaultBrush.Freeze();
        _eyeActiveBrush.Freeze();
    }

    public bool CanClose { get; set; } = false;

    public UserLoginViewModel UserLoginViewModel => _userLoginViewModel;

    private readonly IQuoteDisplayService? _quoteDisplayService;
    private string _currentQuoteText = string.Empty;
    private string _currentQuoteAuthor = string.Empty;
    private Visibility _quoteVisibility = Visibility.Collapsed;
    private bool _userClosedQuote = false;

    public string CurrentQuoteText
    {
        get => _currentQuoteText;
        set
        {
            if (_currentQuoteText != value)
            {
                _currentQuoteText = value;
                OnPropertyChanged();
            }
        }
    }

    public string CurrentQuoteAuthor
    {
        get => _currentQuoteAuthor;
        set
        {
            if (_currentQuoteAuthor != value)
            {
                _currentQuoteAuthor = value;
                OnPropertyChanged();
            }
        }
    }

    public Visibility QuoteVisibility
    {
        get => _quoteVisibility;
        set
        {
            if (_quoteVisibility != value)
            {
                _quoteVisibility = value;
                OnPropertyChanged();
            }
        }
    }

    public LockScreenWindow(LockScreenViewModel viewModel, ISystemTrayService systemTrayService)
    {
        InitializeComponent();
        _viewModel = viewModel;
        _systemTrayService = systemTrayService;

        // Create UserLoginViewModel with required services
        var serviceProvider = ((App)System.Windows.Application.Current).ServiceProvider;
        _userLoginViewModel = serviceProvider.GetRequiredService<UserLoginViewModel>();
        _systemService = serviceProvider.GetRequiredService<ISystemService>();
        _lockScreenService = serviceProvider.GetRequiredService<ILockScreenService>();
        _adminAccessService = serviceProvider.GetRequiredService<IAdminAccessService>();
        _userSessionService = serviceProvider.GetRequiredService<IUserSessionService>();
        _quoteDisplayService = serviceProvider.GetService<IQuoteDisplayService>();
        if (_quoteDisplayService != null)
        {
            _quoteDisplayService.QuoteDisplayed += OnQuoteDisplayed;
            _quoteDisplayService.QuoteDismissed += OnQuoteDismissed;

            if (_quoteDisplayService.CurrentQuote != null && _quoteDisplayService.Settings.IsEnabled)
            {
                CurrentQuoteText = $"\"{_quoteDisplayService.CurrentQuote.Text}\"";
                CurrentQuoteAuthor = string.IsNullOrWhiteSpace(_quoteDisplayService.CurrentQuote.Author) ? "" : $"— {_quoteDisplayService.CurrentQuote.Author}";
                QuoteVisibility = Visibility.Visible;
            }
        }

        // Subscribe to login success event only
        _userLoginViewModel.UserLoginSuccess += (sender, args) =>
        {
            System.Diagnostics.Debug.WriteLine("UserLoginSuccess event received in LockScreenWindow");
            Dispatcher.Invoke(() =>
            {
                System.Diagnostics.Debug.WriteLine("About to call ShowDashboardWindow from UserLoginSuccess handler");
                // Close lockscreen and show dashboard
                ShowDashboardWindow();
                System.Diagnostics.Debug.WriteLine("ShowDashboardWindow called successfully");
            });
        };

        _userLoginViewModel.HideDashboardRequested += (sender, args) =>
        {
            Dispatcher.Invoke(() =>
            {
                HideDashboardWindow();
            });
        };

        _userLoginViewModel.PropertyChanged += (sender, args) =>
        {
            if (args.PropertyName == nameof(UserLoginViewModel.Username) || args.PropertyName == nameof(UserLoginViewModel.CanEditUsername))
            {
                Dispatcher.Invoke(UpdatePlaceholders);
            }
            else if (args.PropertyName == nameof(UserLoginViewModel.Password))
            {
                Dispatcher.Invoke(() =>
                {
                    if (string.IsNullOrEmpty(_userLoginViewModel.Password))
                    {
                        if (PasswordBox != null && !string.IsNullOrEmpty(PasswordBox.Password))
                            PasswordBox.Password = string.Empty;
                        if (PasswordTextBox != null && !string.IsNullOrEmpty(PasswordTextBox.Text))
                            PasswordTextBox.Text = string.Empty;
                    }
                    UpdatePlaceholders();
                });
            }
        };

        DataContext = _viewModel;

        // Initialize system tray service
        _systemTrayService.Initialize();
        _systemTrayService.SetMainWindow(this);

        // Clock timer for updating time display
        _clockTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(1)
        };
        _clockTimer.Tick += ClockTimer_Tick;
        _clockTimer.Start();

        // Start particle animation
        StartParticleAnimation();

        // Start background animation
        StartBackgroundAnimation();

        // Handle window input events
        KeyDown += LockScreenWindow_KeyDown;
        Loaded += LockScreenWindow_Loaded;

        // Test lock screen on Ctrl+L for testing purposes
        KeyDown += (sender, e) =>
        {
            if (e.Key == System.Windows.Input.Key.L && Keyboard.Modifiers == ModifierKeys.Control)
            {
                TestLockScreen();
            }
        };
    }

    private async void LockScreenWindow_Loaded(object sender, RoutedEventArgs e)
    {
        // Start Security Hooks
        KeyboardHook.Start();
        await _systemService.DisableTaskManager();

        // Initialize UserLoginViewModel
        await _userLoginViewModel.InitializeAsync();

        // Animate entrance
        var scaleAnimation = new DoubleAnimation
        {
            From = 0.8,
            To = 1.0,
            Duration = TimeSpan.FromSeconds(0.5),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };

        BeginAnimation(OpacityProperty, scaleAnimation);

        await _viewModel.InitializeAsync();

        UpdatePlaceholders();

        // Initialize quote display on lockscreen if available
        if (_quoteDisplayService != null && _quoteDisplayService.Settings.IsEnabled)
        {
            if (_quoteDisplayService.CurrentQuote != null && !_userClosedQuote)
            {
                CurrentQuoteText = $"\"{_quoteDisplayService.CurrentQuote.Text}\"";
                CurrentQuoteAuthor = string.IsNullOrWhiteSpace(_quoteDisplayService.CurrentQuote.Author) ? "" : $"— {_quoteDisplayService.CurrentQuote.Author}";
                QuoteVisibility = Visibility.Visible;
            }
            else if (_quoteDisplayService.CurrentQuote == null)
            {
                _quoteDisplayService.ShowNextQuote();
            }
        }
    }

    private async void ClockTimer_Tick(object? sender, EventArgs e)
    {
        _viewModel.UpdateCurrentTime();
        await _viewModel.UpdateTimeRemaining();
    }

    private void LockScreenWindow_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Handled)
            return;

        // Ctrl+Alt+U for admin unlock
        if (e.Key == Key.U && (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control &&
            (Keyboard.Modifiers & ModifierKeys.Alt) == ModifierKeys.Alt)
        {
            e.Handled = true;
            var pinWindow = new AdminPinWindow();
            pinWindow.Owner = this;
            if (pinWindow.ShowDialog() == true)
            {
                if (_adminAccessService.ValidatePin(pinWindow.Pin))
                {
                    _userLoginViewModel.StartAdminSession();
                    ShowDashboardWindow();
                }
                else
                {
                    System.Windows.MessageBox.Show("Password / PIN Admin tidak valid!", "Akses Ditolak", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
        }
    }

    private void ServerSettingsButton_Click(object sender, RoutedEventArgs e)
    {
        var pinWindow = new AdminPinWindow { Owner = this };
        if (pinWindow.ShowDialog() != true)
            return;

        if (!_adminAccessService.ValidatePin(pinWindow.Pin))
        {
            System.Windows.MessageBox.Show("Password / PIN Admin tidak valid!", "Akses Ditolak", MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }

        var configuration = ((App)System.Windows.Application.Current).ServiceProvider.GetRequiredService<IConfiguration>();
        var settingsWindow = new ServerSettingsWindow(configuration["ServerSettings:BaseUrl"] ?? "http://localhost:5000")
        {
            Owner = this
        };
        settingsWindow.ShowDialog();
    }

    private void StartParticleAnimation()
    {
        Loaded += (s, e) =>
        {
            InitializeSunbeamMotes();
        };

        SizeChanged += (s, e) =>
        {
            if (e.NewSize.Width > 100 && e.NewSize.Height > 100)
            {
                InitializeSunbeamMotes();
            }
        };
    }

    private void InitializeSunbeamMotes()
    {
        if (ParticleCanvas == null || ActualWidth <= 0 || ActualHeight <= 0)
            return;

        ParticleCanvas.Children.Clear();
        _particles.Clear();

        var moteColors = new[]
        {
            System.Windows.Media.Color.FromArgb(235, 255, 240, 180), // Warm gold
            System.Windows.Media.Color.FromArgb(210, 255, 250, 220), // Sunbeam yellow
            System.Windows.Media.Color.FromArgb(250, 255, 225, 140), // Bright amber gold
            System.Windows.Media.Color.FromArgb(190, 255, 255, 255)  // Sparkling white
        };

        const int moteCount = 38;
        for (int i = 0; i < moteCount; i++)
        {
            double size = 2.5 + _random.NextDouble() * 3.5;
            var chosenColor = moteColors[_random.Next(moteColors.Length)];

            var ellipse = new Ellipse
            {
                Width = size,
                Height = size,
                Fill = new SolidColorBrush(chosenColor),
                IsHitTestVisible = false
            };

            // Soft glowing halo around mote
            ellipse.Effect = new DropShadowEffect
            {
                Color = chosenColor,
                BlurRadius = 5.0,
                ShadowDepth = 0,
                Opacity = 0.75
            };

            // Concentrate motes naturally in the sunbeam stream (X: ~28% to 95%)
            double startX = ActualWidth * (0.28 + _random.NextDouble() * 0.67);
            double startY = _random.NextDouble() * ActualHeight;

            Canvas.SetLeft(ellipse, startX);
            Canvas.SetTop(ellipse, startY);

            var transform = new TranslateTransform();
            ellipse.RenderTransform = transform;

            // Smooth vertical floating
            double driftY = 60 + _random.NextDouble() * 120;
            double durationY = 7.0 + _random.NextDouble() * 8.0;
            var animY = new DoubleAnimation
            {
                From = 0,
                To = -driftY,
                Duration = TimeSpan.FromSeconds(durationY),
                AutoReverse = true,
                RepeatBehavior = RepeatBehavior.Forever,
                EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
            };
            transform.BeginAnimation(TranslateTransform.YProperty, animY);

            // Smooth horizontal drift
            double driftX = 15 + _random.NextDouble() * 30;
            double durationX = 4.5 + _random.NextDouble() * 5.0;
            var animX = new DoubleAnimation
            {
                From = -driftX / 2,
                To = driftX / 2,
                Duration = TimeSpan.FromSeconds(durationX),
                AutoReverse = true,
                RepeatBehavior = RepeatBehavior.Forever,
                EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
            };
            transform.BeginAnimation(TranslateTransform.XProperty, animX);

            // Subtle twinkling / opacity breathing
            double durationO = 2.2 + _random.NextDouble() * 3.5;
            double minOpacity = 0.15 + _random.NextDouble() * 0.20;
            double maxOpacity = 0.75 + _random.NextDouble() * 0.25;
            ellipse.Opacity = minOpacity;
            var animO = new DoubleAnimation
            {
                From = minOpacity,
                To = maxOpacity,
                Duration = TimeSpan.FromSeconds(durationO),
                AutoReverse = true,
                RepeatBehavior = RepeatBehavior.Forever,
                EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
            };
            ellipse.BeginAnimation(UIElement.OpacityProperty, animO);

            ParticleCanvas.Children.Add(ellipse);
            _particles.Add(ellipse);
        }
    }

    private void StartBackgroundAnimation()
    {
        // Start atmospheric animations on load
        Loaded += (s, e) =>
        {
            try
            {
                var plantStoryboard = TryFindResource("PlantSwayAnimation") as Storyboard;
                plantStoryboard?.Begin();

                var sunbeamStoryboard = TryFindResource("SunbeamBreathAnimation") as Storyboard;
                sunbeamStoryboard?.Begin();

                var shimmerStoryboard = TryFindResource("CardShimmerAnimation") as Storyboard;
                shimmerStoryboard?.Begin();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Error starting atmospheric animations: {ex.Message}");
            }
        };
    }

    private void TestLockScreen()
    {
        try
        {
            System.Windows.MessageBox.Show("Testing lock screen functionality!", "Test", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show($"Test failed: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!CanClose)
        {
            e.Cancel = true;
        }
        base.OnClosing(e);
    }

    protected override async void OnClosed(EventArgs e)
    {
        try
        {
            // Remove Security Hooks
            KeyboardHook.Stop();
            await _systemService.EnableTaskManager();

            _clockTimer?.Stop();
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Error during closed cleanup: {ex.Message}");
        }
        base.OnClosed(e);
    }

    private void Window_StateChanged(object sender, EventArgs e)
    {
        if (WindowState == WindowState.Minimized)
        {
            Hide();
            ShowInTaskbar = false;
            _systemTrayService?.Show();
            _systemTrayService?.ShowBalloonTip("PC Management Client", "Application minimized to system tray", ToolTipIcon.Info);
            _systemTrayService?.UpdateToolTip("PC Management - Minimized");
        }
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);

        // Add keyboard handler for minimizing
        this.KeyDown += (sender, e) =>
        {
            if (e.Key == Key.Escape && (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
            {
                WindowState = WindowState.Minimized;
                e.Handled = true;
            }
        };
    }

    public void ShowLockScreen()
    {
        if (_isShowingLockScreen) return;
        _isShowingLockScreen = true;
        try
        {
            HideDashboardWindow();

            _userSessionService?.EndAnySessionLocally();
            _userLoginViewModel?.ResetToLoggedOutState();
            _viewModel?.ClearSessionDisplay();

            Show();
            WindowState = WindowState.Maximized;
            Topmost = true;
            BringIntoView();
            Activate();
            Focus();

            SlidePanelOut();

            if (PasswordBox != null)
            {
                PasswordBox.Password = string.Empty;
            }
            if (PasswordTextBox != null)
            {
                PasswordTextBox.Text = string.Empty;
            }
            SetPasswordRevealState(false);

            UpdatePlaceholders();

            KeyboardHook.Start();
            _ = _systemService.DisableTaskManager();

            _userClosedQuote = false;
            if (_quoteDisplayService != null && _quoteDisplayService.Settings.IsEnabled)
            {
                if (_quoteDisplayService.CurrentQuote != null)
                {
                    CurrentQuoteText = $"\"{_quoteDisplayService.CurrentQuote.Text}\"";
                    CurrentQuoteAuthor = string.IsNullOrWhiteSpace(_quoteDisplayService.CurrentQuote.Author) ? "" : $"— {_quoteDisplayService.CurrentQuote.Author}";
                    QuoteVisibility = Visibility.Visible;
                }
                else
                {
                    _quoteDisplayService.ShowNextQuote();
                }
            }
        }
        finally
        {
            _isShowingLockScreen = false;
        }
    }

    public void ShowPausedLockScreen()
    {
        if (_isShowingLockScreen) return;
        _isShowingLockScreen = true;
        try
        {
            HideDashboardWindow();

            if (_userLoginViewModel != null)
            {
                _userLoginViewModel.IsSessionPaused = true;
                _userLoginViewModel.Username = _userLoginViewModel.CurrentUserName;
                _userLoginViewModel.Password = string.Empty;
                _userLoginViewModel.StatusMessage = string.Empty;
            }

            Show();
            WindowState = WindowState.Maximized;
            Topmost = true;
            BringIntoView();
            Activate();
            SlidePanelOut();
            if (RightSlidePanel != null)
            {
                RightSlidePanel.Visibility = Visibility.Collapsed;
            }

            if (PasswordBox != null)
            {
                PasswordBox.Password = string.Empty;
            }
            if (PasswordTextBox != null)
            {
                PasswordTextBox.Text = string.Empty;
            }
            SetPasswordRevealState(false);
            if (PasswordBox != null)
            {
                PasswordBox.Focus();
            }

            UpdatePlaceholders();

            KeyboardHook.Start();
            _ = _systemService.DisableTaskManager();
        }
        finally
        {
            _isShowingLockScreen = false;
        }
    }

    private async void EndPausedSession_Click(object sender, RoutedEventArgs e)
    {
        var userName = _userLoginViewModel?.CurrentUserName ?? "aktif";
        var result = System.Windows.MessageBox.Show(
            $"Apakah Anda yakin ingin mengakhiri sesi untuk pengguna '{userName}'?",
            "Konfirmasi Akhiri Sesi",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);

        if (result == MessageBoxResult.Yes)
        {
            try
            {
                if (_userLoginViewModel != null)
                {
                    await _userSessionService.LogoutUserAsync();
                    _userLoginViewModel.ResetToLoggedOutState();
                }
                ShowLockScreen();
            }
            catch (Exception ex)
            {
                System.Windows.MessageBox.Show($"Gagal mengakhiri sesi: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
    }

    public void HideLockScreen()
    {
        KeyboardHook.Stop();
        _ = _systemService.EnableTaskManager();
        Hide();
        _lockScreenService.NotifyLockScreenHidden();
    }

    private void UpdatePlaceholders()
    {
        if (UsernamePlaceholder != null && UsernameTextBox != null)
        {
            bool hasUsername = !string.IsNullOrEmpty(UsernameTextBox.Text);
            UsernamePlaceholder.Visibility = (UsernameTextBox.IsFocused || hasUsername)
                ? Visibility.Collapsed
                : Visibility.Visible;
        }

        if (PasswordPlaceholder != null)
        {
            bool isFocused = (PasswordBox != null && PasswordBox.IsFocused) ||
                             (PasswordTextBox != null && PasswordTextBox.IsFocused);
            string currentPassword = _isPasswordRevealed && PasswordTextBox != null
                ? PasswordTextBox.Text
                : (PasswordBox?.Password ?? string.Empty);
            bool hasPassword = !string.IsNullOrEmpty(currentPassword);

            PasswordPlaceholder.Visibility = (isFocused || hasPassword)
                ? Visibility.Collapsed
                : Visibility.Visible;
        }
    }

    private void UsernameTextBox_GotFocus(object sender, RoutedEventArgs e)
    {
        if (UsernameBorder != null)
        {
            UsernameBorder.BorderBrush = _inputFocusBorderBrush;
            UsernameBorder.Background = System.Windows.Media.Brushes.White;
        }
        UpdatePlaceholders();
    }

    private void UsernameTextBox_LostFocus(object sender, RoutedEventArgs e)
    {
        if (UsernameBorder != null)
        {
            UsernameBorder.BorderBrush = _inputDefaultBorderBrush;
            UsernameBorder.Background = _inputDefaultBackgroundBrush;
        }
        UpdatePlaceholders();
    }

    private void UsernameTextBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        UpdatePlaceholders();
    }

    private void PasswordBox_GotFocus(object sender, RoutedEventArgs e)
    {
        if (PasswordBorder != null)
        {
            PasswordBorder.BorderBrush = _inputFocusBorderBrush;
            PasswordBorder.Background = System.Windows.Media.Brushes.White;
        }
        UpdatePlaceholders();
    }

    private void PasswordBox_LostFocus(object sender, RoutedEventArgs e)
    {
        if (PasswordBorder != null)
        {
            PasswordBorder.BorderBrush = _inputDefaultBorderBrush;
            PasswordBorder.Background = _inputDefaultBackgroundBrush;
        }
        UpdatePlaceholders();
    }

    private void PasswordBox_PasswordChanged(object sender, RoutedEventArgs e)
    {
        if (!_isPasswordRevealed && sender is PasswordBox passwordBox && _userLoginViewModel != null)
        {
            _userLoginViewModel.Password = passwordBox.Password;
            if (PasswordTextBox != null && PasswordTextBox.Text != passwordBox.Password)
            {
                PasswordTextBox.Text = passwordBox.Password;
            }
        }
        UpdatePlaceholders();
    }

    private void PasswordTextBox_GotFocus(object sender, RoutedEventArgs e)
    {
        if (PasswordBorder != null)
        {
            PasswordBorder.BorderBrush = _inputFocusBorderBrush;
            PasswordBorder.Background = System.Windows.Media.Brushes.White;
        }
        UpdatePlaceholders();
    }

    private void PasswordTextBox_LostFocus(object sender, RoutedEventArgs e)
    {
        if (PasswordBorder != null)
        {
            PasswordBorder.BorderBrush = _inputDefaultBorderBrush;
            PasswordBorder.Background = _inputDefaultBackgroundBrush;
        }
        UpdatePlaceholders();
    }

    private void PasswordTextBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_isPasswordRevealed && PasswordTextBox != null && _userLoginViewModel != null)
        {
            _userLoginViewModel.Password = PasswordTextBox.Text;
            if (PasswordBox != null && PasswordBox.Password != PasswordTextBox.Text)
            {
                PasswordBox.Password = PasswordTextBox.Text;
            }
        }
        UpdatePlaceholders();
    }

    private void TogglePasswordButton_Click(object sender, RoutedEventArgs e)
    {
        SetPasswordRevealState(!_isPasswordRevealed);
    }

    private void SetPasswordRevealState(bool reveal)
    {
        _isPasswordRevealed = reveal;

        if (_isPasswordRevealed)
        {
            if (PasswordTextBox != null && PasswordBox != null)
            {
                PasswordTextBox.Text = PasswordBox.Password;
                PasswordBox.Visibility = Visibility.Collapsed;
                PasswordTextBox.Visibility = Visibility.Visible;
                PasswordTextBox.Focus();
                PasswordTextBox.CaretIndex = PasswordTextBox.Text.Length;
            }
            if (EyeSlashLine != null) EyeSlashLine.Visibility = Visibility.Visible;
            if (EyeIconText != null) EyeIconText.Foreground = _eyeActiveBrush;
            if (TogglePasswordButton != null) TogglePasswordButton.ToolTip = "Sembunyikan Password";
        }
        else
        {
            if (PasswordTextBox != null && PasswordBox != null)
            {
                PasswordBox.Password = PasswordTextBox.Text;
                PasswordTextBox.Visibility = Visibility.Collapsed;
                PasswordBox.Visibility = Visibility.Visible;
                PasswordBox.Focus();
            }
            if (EyeSlashLine != null) EyeSlashLine.Visibility = Visibility.Collapsed;
            if (EyeIconText != null) EyeIconText.Foreground = _eyeDefaultBrush;
            if (TogglePasswordButton != null) TogglePasswordButton.ToolTip = "Tampilkan Password";
        }

        UpdatePlaceholders();
    }

    public void SlidePanelIn()
    {
        var storyboard = (Storyboard)FindResource("SlidePanelIn");
        storyboard.Begin();
    }

    public void SlidePanelOut()
    {
        var storyboard = (Storyboard)FindResource("SlidePanelOut");
        storyboard.Begin();
    }

    private void ShowDashboardWindow()
    {
        try
        {
            // Prevent multiple calls
            if (_isTransitioning)
            {
                System.Diagnostics.Debug.WriteLine("Already transitioning to dashboard, skipping duplicate call");
                return;
            }

            _isTransitioning = true;

            SlidePanelOut();
            if (_userLoginViewModel != null)
            {
                _userLoginViewModel.IsSessionPaused = false;
            }

            // Close/hide any existing duplicate dashboard windows in the application
            foreach (Window window in System.Windows.Application.Current.Windows)
            {
                if (window is UserDashboardWindow existing && existing != _dashboardWindow)
                {
                    existing.Hide();
                }
            }

            // Create dashboard window if needed or reuse existing
            if (_dashboardWindow == null || !_dashboardWindow.IsLoaded)
            {
                _dashboardWindow = new UserDashboardWindow(_userLoginViewModel);
            }
            else
            {
                _dashboardWindow.UserLoginViewModel = _userLoginViewModel;
                _dashboardWindow.IsBarMode = false;
            }

            // Set dashboard to compact floating widget size, positioned on top-right corner
            var screenWidth = SystemParameters.PrimaryScreenWidth;
            _dashboardWindow.Width = 320;
            _dashboardWindow.UpdateWindowHeight();
            _dashboardWindow.Left = screenWidth - 338; // 18px from right edge
            _dashboardWindow.Top = 18; // 18px from top edge
            _dashboardWindow.WindowState = WindowState.Normal;
            _dashboardWindow.Topmost = true;

            // Show dashboard first with proper activation
            _dashboardWindow.Show();
            _dashboardWindow.BringIntoView();
            _dashboardWindow.Focus();
            _dashboardWindow.Activate();
            _dashboardWindow.EnsureTopmost();

            // Wait a bit then hide lockscreen
            Dispatcher.BeginInvoke(new Action(() =>
            {
                try
                {
                    _dashboardWindow.EnsureTopmost();

                    // Clear lockscreen display AFTER dashboard is visible
                    _viewModel.ClearSessionDisplay();

                    // Hide lockscreen completely
                    HideLockScreen();

                    // Re-enforce topmost once lockscreen is hidden
                    _dashboardWindow.EnsureTopmost();

                    // Update system tray
                    var toolTip = _userLoginViewModel.IsAdminSession
                        ? "PC Management - Administrator Logged In"
                        : "PC Management - User Logged In";
                    _systemTrayService.UpdateToolTip(toolTip);

                    System.Diagnostics.Debug.WriteLine("Dashboard transition completed successfully");
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"Error in dashboard transition: {ex.Message}");
                }
                finally
                {
                    _isTransitioning = false;
                }
            }), System.Windows.Threading.DispatcherPriority.Background);
        }
        catch (Exception ex)
        {
            _isTransitioning = false;
            System.Diagnostics.Debug.WriteLine($"Error showing dashboard: {ex.Message}");
        }
    }

    private void HideDashboardWindow()
    {
        try
        {
            _dashboardWindow?.Hide();
        }
        catch (Exception ex)
        {
            // Log error if needed
            System.Diagnostics.Debug.WriteLine($"Error hiding dashboard: {ex.Message}");
        }
    }

    private void OnQuoteDisplayed(QuoteDto quote, int duration)
    {
        _userClosedQuote = false;
        Dispatcher.InvokeAsync(() =>
        {
            CurrentQuoteText = $"\"{quote.Text}\"";
            CurrentQuoteAuthor = string.IsNullOrWhiteSpace(quote.Author) ? "" : $"— {quote.Author}";
            if (_quoteDisplayService == null || _quoteDisplayService.Settings.IsEnabled)
            {
                QuoteVisibility = Visibility.Visible;
            }
        });
    }

    private void OnQuoteDismissed()
    {
        // On the lockscreen, quotes stay continuously visible to inspire users unless disabled in settings.
        // The auto-hide timer is intended only for the desktop floating speech bubble.
        Dispatcher.InvokeAsync(() =>
        {
            if (_quoteDisplayService != null && !_quoteDisplayService.Settings.IsEnabled)
            {
                QuoteVisibility = Visibility.Collapsed;
            }
        });
    }

    private void CloseQuote_Click(object sender, RoutedEventArgs e)
    {
        _userClosedQuote = true;
        QuoteVisibility = Visibility.Collapsed;
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    protected virtual void OnPropertyChanged([System.Runtime.CompilerServices.CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}

public class BoolToColorConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is bool isConnected)
        {
            return isConnected ? Colors.LimeGreen : Colors.Red;
        }
        return Colors.Red;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
    {
        throw new NotImplementedException();
    }
}

public class BoolToBrushConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is bool isConnected)
        {
            return isConnected ? new SolidColorBrush(Colors.LimeGreen) : new SolidColorBrush(Colors.Red);
        }
        return new SolidColorBrush(Colors.Red);
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
    {
        throw new NotImplementedException();
    }
}

public class InverseBoolToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is bool boolValue)
        {
            return boolValue ? Visibility.Collapsed : Visibility.Visible;
        }
        return Visibility.Visible;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is Visibility visibility)
        {
            return visibility != Visibility.Visible;
        }
        return true;
    }
}

public class StringToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is string stringValue)
        {
            return string.IsNullOrWhiteSpace(stringValue) ? Visibility.Collapsed : Visibility.Visible;
        }
        return Visibility.Collapsed;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
    {
        throw new NotImplementedException();
    }
}

public class BoolToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is bool boolValue)
        {
            return boolValue ? Visibility.Visible : Visibility.Collapsed;
        }
        return Visibility.Collapsed;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is Visibility visibility)
        {
            return visibility == Visibility.Visible;
        }
        return false;
    }
}

