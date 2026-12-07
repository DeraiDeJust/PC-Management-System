using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using Microsoft.Extensions.DependencyInjection;
using CafeManagement.Application.DTOs;
using CafeManagement.Client.Services;
using CafeManagement.Client.Services.Interfaces;
using CafeManagement.Client.ViewModels;
using Color = System.Windows.Media.Color;
using ColorConverter = System.Windows.Media.ColorConverter;
using Point = System.Windows.Point;

namespace CafeManagement.Client.Views;

public partial class UserDashboardWindow : Window, INotifyPropertyChanged
{
    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(
        IntPtr hWnd,
        IntPtr hWndInsertAfter,
        int X,
        int Y,
        int cx,
        int cy,
        uint uFlags);

    private static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
    private const uint SWP_NOMOVE = 0x0002;
    private const uint SWP_NOSIZE = 0x0001;
    private const uint SWP_NOACTIVATE = 0x0010;
    private const uint SWP_SHOWWINDOW = 0x0040;

    private UserLoginViewModel? _userLoginViewModel;
    private bool _isBarMode = false;
    private bool _hasWarnedForCurrentSession = false;
    private readonly DispatcherTimer _topmostTimer;
    private readonly IQuoteDisplayService? _quoteDisplayService;
    private QuoteBubbleWindow? _quoteBubbleWindow;
    private string _currentQuoteText = string.Empty;
    private string _currentQuoteAuthor = string.Empty;
    private bool _isQuoteVisible = false;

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

    public bool IsQuoteVisible
    {
        get => _isQuoteVisible;
        set
        {
            if (_isQuoteVisible != value)
            {
                _isQuoteVisible = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(QuoteVisibility));
                UpdateWindowHeight();
            }
        }
    }

    public Visibility QuoteVisibility => _isQuoteVisible ? Visibility.Visible : Visibility.Collapsed;

    public bool IsBarMode
    {
        get => _isBarMode;
        set
        {
            if (_isBarMode != value)
            {
                _isBarMode = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(CardVisibility));
                OnPropertyChanged(nameof(BarVisibility));
                UpdateWindowHeight();
                EnsureTopmost();
            }
        }
    }

    public Visibility CardVisibility => _isBarMode ? Visibility.Collapsed : Visibility.Visible;
    public Visibility BarVisibility => _isBarMode ? Visibility.Visible : Visibility.Collapsed;

    public UserLoginViewModel UserLoginViewModel
    {
        get => _userLoginViewModel;
        set
        {
            if (_userLoginViewModel != null)
            {
                _userLoginViewModel.PropertyChanged -= OnViewModelPropertyChanged;
            }
            _userLoginViewModel = value;
            if (_userLoginViewModel != null)
            {
                _userLoginViewModel.PropertyChanged += OnViewModelPropertyChanged;
            }
            OnPropertyChanged();
        }
    }

    private bool _isWarningAnimationRunning = false;

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(UserLoginViewModel.IsTimeWarningActive))
        {
            Dispatcher.InvokeAsync(() =>
            {
                if (UserLoginViewModel?.IsTimeWarningActive == true)
                {
                    if (!_hasWarnedForCurrentSession)
                    {
                        _hasWarnedForCurrentSession = true;
                        if (_isBarMode)
                        {
                            IsBarMode = false;
                        }
                        ShakeWindow();
                    }
                    StartWarningAnimation();
                }
                else
                {
                    _hasWarnedForCurrentSession = false;
                    StopWarningAnimation();
                }
                UpdateWindowHeight();
            });
        }
    }

    public void StartWarningAnimation()
    {
        if (_isWarningAnimationRunning) return;
        _isWarningAnimationRunning = true;

        try
        {
            // 1. Animated rotating border brush on MainBorder
            var mainBrush = new LinearGradientBrush
            {
                StartPoint = new Point(0, 0),
                EndPoint = new Point(1, 1),
                RelativeTransform = new RotateTransform(0, 0.5, 0.5)
            };
            mainBrush.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString("#EF4444"), 0.0));
            mainBrush.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString("#FCA5A5"), 0.25));
            mainBrush.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString("#EF4444"), 0.5));
            mainBrush.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString("#7F1D1D"), 0.75));
            mainBrush.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString("#EF4444"), 1.0));

            MainBorder.BorderBrush = mainBrush;
            MainBorder.BorderThickness = new Thickness(2);

            var rotTransform = (RotateTransform)mainBrush.RelativeTransform;
            var rotateAnim = new DoubleAnimation
            {
                From = 0.0,
                To = 360.0,
                Duration = TimeSpan.FromSeconds(3),
                RepeatBehavior = RepeatBehavior.Forever
            };
            rotTransform.BeginAnimation(RotateTransform.AngleProperty, rotateAnim);

            // 2. Pulsing red shadow glow
            if (MainShadowEffect != null)
            {
                MainShadowEffect.Color = (Color)ColorConverter.ConvertFromString("#EF4444");

                var blurAnim = new DoubleAnimation
                {
                    From = 8.0,
                    To = 20.0,
                    Duration = TimeSpan.FromMilliseconds(900),
                    AutoReverse = true,
                    RepeatBehavior = RepeatBehavior.Forever
                };
                MainShadowEffect.BeginAnimation(DropShadowEffect.BlurRadiusProperty, blurAnim);

                var opacityAnim = new DoubleAnimation
                {
                    From = 0.45,
                    To = 0.9,
                    Duration = TimeSpan.FromMilliseconds(900),
                    AutoReverse = true,
                    RepeatBehavior = RepeatBehavior.Forever
                };
                MainShadowEffect.BeginAnimation(DropShadowEffect.OpacityProperty, opacityAnim);
            }

            // 3. Animated rotating border brush on WarningBannerBorder
            if (WarningBannerBorder != null)
            {
                var bannerBrush = new LinearGradientBrush
                {
                    StartPoint = new Point(0, 0),
                    EndPoint = new Point(1, 1),
                    RelativeTransform = new RotateTransform(0, 0.5, 0.5)
                };
                bannerBrush.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString("#EF4444"), 0.0));
                bannerBrush.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString("#FECACA"), 0.3));
                bannerBrush.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString("#EF4444"), 0.6));
                bannerBrush.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString("#991B1B"), 1.0));

                WarningBannerBorder.BorderBrush = bannerBrush;
                WarningBannerBorder.BorderThickness = new Thickness(1.5);

                var bannerRot = (RotateTransform)bannerBrush.RelativeTransform;
                var bannerRotAnim = new DoubleAnimation
                {
                    From = 0.0,
                    To = 360.0,
                    Duration = TimeSpan.FromSeconds(2.5),
                    RepeatBehavior = RepeatBehavior.Forever
                };
                bannerRot.BeginAnimation(RotateTransform.AngleProperty, bannerRotAnim);
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Error starting warning animation: {ex.Message}");
        }
    }

    public void StopWarningAnimation()
    {
        if (!_isWarningAnimationRunning) return;
        _isWarningAnimationRunning = false;

        try
        {
            // Reset MainBorder
            var rotTransform = (MainBorder.BorderBrush as LinearGradientBrush)?.RelativeTransform as RotateTransform;
            rotTransform?.BeginAnimation(RotateTransform.AngleProperty, null);
            MainBorder.ClearValue(Border.BorderBrushProperty);
            MainBorder.ClearValue(Border.BorderThicknessProperty);

            // Reset Shadow
            if (MainShadowEffect != null)
            {
                MainShadowEffect.BeginAnimation(DropShadowEffect.BlurRadiusProperty, null);
                MainShadowEffect.BeginAnimation(DropShadowEffect.OpacityProperty, null);
                MainShadowEffect.Color = (Color)ColorConverter.ConvertFromString("#000000");
                MainShadowEffect.BlurRadius = 8;
                MainShadowEffect.Opacity = 0.35;
            }

            // Reset WarningBannerBorder
            if (WarningBannerBorder != null)
            {
                var bannerRot = (WarningBannerBorder.BorderBrush as LinearGradientBrush)?.RelativeTransform as RotateTransform;
                bannerRot?.BeginAnimation(RotateTransform.AngleProperty, null);
                WarningBannerBorder.ClearValue(Border.BorderBrushProperty);
                WarningBannerBorder.ClearValue(Border.BorderThicknessProperty);
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Error stopping warning animation: {ex.Message}");
        }
    }

    public void UpdateWindowHeight()
    {
        if (_isBarMode)
        {
            Height = 44;
        }
        else
        {
            var targetHeight = (UserLoginViewModel?.IsTimeWarningActive == true) ? 190 : 138;
            var screenHeight = SystemParameters.PrimaryScreenHeight;
            if (Top + targetHeight > screenHeight)
            {
                Top = Math.Max(0, screenHeight - targetHeight - 10);
            }
            Height = targetHeight;
        }
        EnsureTopmost();
        _quoteBubbleWindow?.UpdatePosition(this);
    }

    public void ShakeWindow()
    {
        try
        {
            var transform = BorderTranslateTransform ?? (MainBorder.RenderTransform as TranslateTransform);
            if (transform == null)
            {
                transform = new TranslateTransform();
                MainBorder.RenderTransform = transform;
            }

            var anim = new DoubleAnimationUsingKeyFrames
            {
                Duration = TimeSpan.FromMilliseconds(600)
            };
            anim.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromPercent(0.0)));
            anim.KeyFrames.Add(new LinearDoubleKeyFrame(-8, KeyTime.FromPercent(0.1)));
            anim.KeyFrames.Add(new LinearDoubleKeyFrame(8, KeyTime.FromPercent(0.2)));
            anim.KeyFrames.Add(new LinearDoubleKeyFrame(-6, KeyTime.FromPercent(0.3)));
            anim.KeyFrames.Add(new LinearDoubleKeyFrame(6, KeyTime.FromPercent(0.4)));
            anim.KeyFrames.Add(new LinearDoubleKeyFrame(-4, KeyTime.FromPercent(0.5)));
            anim.KeyFrames.Add(new LinearDoubleKeyFrame(4, KeyTime.FromPercent(0.6)));
            anim.KeyFrames.Add(new LinearDoubleKeyFrame(-2, KeyTime.FromPercent(0.7)));
            anim.KeyFrames.Add(new LinearDoubleKeyFrame(2, KeyTime.FromPercent(0.8)));
            anim.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromPercent(1.0)));

            transform.BeginAnimation(TranslateTransform.XProperty, anim);
        }
        catch
        {
            // Ignore animation errors
        }
    }

    public UserDashboardWindow(UserLoginViewModel userLoginViewModel)
    {
        InitializeComponent();
        UserLoginViewModel = userLoginViewModel;
        DataContext = this;

        // Subscribe to quote display service
        var app = System.Windows.Application.Current as App;
        _quoteDisplayService = app?.ServiceProvider.GetService<IQuoteDisplayService>();
        if (_quoteDisplayService != null)
        {
            _quoteDisplayService.QuoteDisplayed += OnQuoteDisplayed;
            _quoteDisplayService.QuoteDismissed += OnQuoteDismissed;

            if (_quoteDisplayService.CurrentQuote != null && _quoteDisplayService.Settings.IsEnabled)
            {
                CurrentQuoteText = $"\"{_quoteDisplayService.CurrentQuote.Text}\"";
                CurrentQuoteAuthor = string.IsNullOrWhiteSpace(_quoteDisplayService.CurrentQuote.Author) ? "" : $"— {_quoteDisplayService.CurrentQuote.Author}";
                _isQuoteVisible = true;
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    ShowQuoteBubble(_quoteDisplayService.CurrentQuote.Text, _quoteDisplayService.CurrentQuote.Author);
                }), System.Windows.Threading.DispatcherPriority.Loaded);
            }
        }

        this.Unloaded += (s, e) =>
        {
            if (_quoteDisplayService != null)
            {
                _quoteDisplayService.QuoteDisplayed -= OnQuoteDisplayed;
                _quoteDisplayService.QuoteDismissed -= OnQuoteDismissed;
            }
        };

        // Track window movement and resizing so the speech bubble stays glued underneath
        this.LocationChanged += (s, e) => _quoteBubbleWindow?.UpdatePosition(this);
        this.SizeChanged += (s, e) => _quoteBubbleWindow?.UpdatePosition(this);
        this.Closed += (s, e) =>
        {
            if (_quoteDisplayService != null)
            {
                _quoteDisplayService.QuoteDisplayed -= OnQuoteDisplayed;
                _quoteDisplayService.QuoteDismissed -= OnQuoteDismissed;
            }
            _quoteBubbleWindow?.Close();
            _quoteBubbleWindow = null;
        };

        // Periodic timer to keep widget on top of all applications
        _topmostTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(1)
        };
        _topmostTimer.Tick += (s, e) => EnsureTopmost();

        // Handle window events
        this.Closing += UserDashboardWindow_Closing;
        this.Deactivated += (s, e) => EnsureTopmost();
        this.Loaded += (s, e) =>
        {
            EnsureTopmost();
            if (!_topmostTimer.IsEnabled)
            {
                _topmostTimer.Start();
            }
            if (UserLoginViewModel?.IsTimeWarningActive == true)
            {
                StartWarningAnimation();
            }
            if (_quoteDisplayService != null && _quoteDisplayService.Settings.IsEnabled)
            {
                if (!_isQuoteVisible)
                {
                    _quoteDisplayService.ShowNextQuote();
                }
                else if (_quoteDisplayService.CurrentQuote != null)
                {
                    ShowQuoteBubble(_quoteDisplayService.CurrentQuote.Text, _quoteDisplayService.CurrentQuote.Author);
                }
            }
        };
        this.IsVisibleChanged += (s, e) =>
        {
            if (IsVisible)
            {
                EnsureTopmost();
                if (!_topmostTimer.IsEnabled)
                {
                    _topmostTimer.Start();
                }
                if (UserLoginViewModel?.IsTimeWarningActive == true)
                {
                    StartWarningAnimation();
                }
                if (_quoteDisplayService != null && _quoteDisplayService.Settings.IsEnabled)
                {
                    if (!_isQuoteVisible)
                    {
                        _quoteDisplayService.ShowNextQuote();
                    }
                    else if (_quoteDisplayService.CurrentQuote != null)
                    {
                        ShowQuoteBubble(_quoteDisplayService.CurrentQuote.Text, _quoteDisplayService.CurrentQuote.Author);
                    }
                }
            }
            else
            {
                _topmostTimer.Stop();
                StopWarningAnimation();
                _quoteBubbleWindow?.Hide();
            }
        };
    }

    private void OnQuoteDisplayed(QuoteDto quote, int duration)
    {
        Dispatcher.InvokeAsync(() =>
        {
            CurrentQuoteText = $"\"{quote.Text}\"";
            CurrentQuoteAuthor = string.IsNullOrWhiteSpace(quote.Author) ? "" : $"— {quote.Author}";
            IsQuoteVisible = true;
            ShowQuoteBubble(quote.Text, quote.Author);
        });
    }

    private void ShowQuoteBubble(string text, string? author)
    {
        if (!IsVisible) return;

        if (_quoteBubbleWindow == null)
        {
            _quoteBubbleWindow = new QuoteBubbleWindow();
            _quoteBubbleWindow.DismissRequested += () =>
            {
                _quoteDisplayService?.DismissQuote();
                _isQuoteVisible = false;
            };
        }

        _quoteBubbleWindow.ShowQuote(text, author, this);
    }

    private void OnQuoteDismissed()
    {
        Dispatcher.InvokeAsync(() =>
        {
            IsQuoteVisible = false;
            _quoteBubbleWindow?.Dismiss();
        });
    }

    private void CloseQuote_Click(object sender, RoutedEventArgs e)
    {
        _quoteDisplayService?.DismissQuote();
        IsQuoteVisible = false;
        _quoteBubbleWindow?.Dismiss();
    }

    public void EnsureTopmost()
    {
        if (!IsVisible) return;

        try
        {
            if (WindowState == WindowState.Minimized)
            {
                WindowState = WindowState.Normal;
            }

            Topmost = true;

            var hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd != IntPtr.Zero)
            {
                SetWindowPos(hwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_SHOWWINDOW);
            }

            _quoteBubbleWindow?.EnsureTopmost();
        }
        catch
        {
            // Ignore any topmost enforcement errors
        }
    }

    private void Window_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2)
        {
            ToggleBarMode();
            return;
        }

        if (e.ButtonState == MouseButtonState.Pressed)
        {
            try
            {
                DragMove();
                EnsureTopmost();
            }
            catch
            {
                // Ignore any drag move errors when mouse capture is lost
            }
        }
    }

    private void ToggleBarMode_Click(object sender, RoutedEventArgs e)
    {
        ToggleBarMode();
    }

    public void ToggleBarMode()
    {
        IsBarMode = !IsBarMode;
    }

    private void PauseButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            UserLoginViewModel?.PauseSession();
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show($"Terjadi kesalahan saat menjeda sesi: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async void LogoutButton_Click(object sender, RoutedEventArgs e)
    {
        var result = System.Windows.MessageBox.Show(
            "Apakah Anda yakin ingin mengakhiri sesi dan keluar?",
            "Konfirmasi Keluar Sesi",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);

        if (result == MessageBoxResult.Yes)
        {
            try
            {
                bool loggedOut = false;
                if (UserLoginViewModel != null)
                {
                    if (UserLoginViewModel.LogoutCommand.CanExecute(null))
                    {
                        await UserLoginViewModel.LogoutCommand.ExecuteAsync(null);
                        loggedOut = true;
                    }
                }

                if (!loggedOut)
                {
                    var app = System.Windows.Application.Current as App;
                    var sessionService = app?.ServiceProvider.GetService<IUserSessionService>();
                    if (sessionService != null)
                    {
                        await sessionService.LogoutUserAsync();
                    }
                }
                Hide();
            }
            catch (Exception ex)
            {
                System.Windows.MessageBox.Show($"Terjadi kesalahan saat keluar: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
    }

    private void UserDashboardWindow_Closing(object? sender, CancelEventArgs e)
    {
        // Prevent closing - only allow hiding
        e.Cancel = true;
        StopWarningAnimation();
        Hide();
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    protected virtual void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}

