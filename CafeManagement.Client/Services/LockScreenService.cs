using Microsoft.Extensions.Logging;
using Microsoft.Extensions.DependencyInjection;
using CafeManagement.Client.Views;
using CafeManagement.Client.ViewModels;
using CafeManagement.Client.Services.Interfaces;
using System.Windows;

namespace CafeManagement.Client.Services;

public interface ILockScreenService
{
    void ShowLockScreen();
    void ShowLockScreenForPausedSession();
    void HideLockScreen();
    void NotifyLockScreenHidden();
    bool IsLocked { get; }
}

public class LockScreenService : ILockScreenService
{
    private readonly ILogger<LockScreenService> _logger;
    private LockScreenWindow? _lockScreenWindow;
    private LockScreenViewModel? _lockScreenViewModel;

    public bool IsLocked { get; private set; }

    private readonly IServiceProvider _serviceProvider;

    public LockScreenService(ILogger<LockScreenService> logger, IServiceProvider serviceProvider)
    {
        _logger = logger;
        _serviceProvider = serviceProvider;
    }

    public void ShowLockScreen()
    {
        try
        {
            var app = System.Windows.Application.Current;
            if (app == null) return;

            Action action = () =>
            {
                try
                {
                    EnsureWindowCreated();
                    _lockScreenWindow?.ShowLockScreen();
                    IsLocked = true;
                    _logger.LogInformation("Lock screen displayed successfully");
                }
                catch (Exception ex)
                {
                    try { System.IO.File.WriteAllText(System.IO.Path.Combine(AppContext.BaseDirectory, "lockscreen_error.log"), ex.ToString()); } catch { }
                    _logger.LogError(ex, "Failed to show lock screen");
                }
            };

            if (app.Dispatcher.CheckAccess())
            {
                action();
            }
            else
            {
                app.Dispatcher.BeginInvoke(action);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error in ShowLockScreen");
        }
    }

    public void ShowLockScreenForPausedSession()
    {
        try
        {
            var app = System.Windows.Application.Current;
            if (app == null) return;

            Action action = () =>
            {
                try
                {
                    EnsureWindowCreated();
                    _lockScreenWindow?.ShowPausedLockScreen();
                    IsLocked = true;
                    _logger.LogInformation("Paused lock screen displayed successfully");
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Failed to show paused lock screen");
                }
            };

            if (app.Dispatcher.CheckAccess())
            {
                action();
            }
            else
            {
                app.Dispatcher.BeginInvoke(action);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error in ShowLockScreenForPausedSession");
        }
    }

    public void NotifyLockScreenHidden()
    {
        IsLocked = false;
        _logger.LogInformation("Lock screen hidden notification processed");
    }

    public void HideLockScreen()
    {
        try
        {
            var app = System.Windows.Application.Current;
            if (app == null) return;

            Action action = () =>
            {
                try
                {
                    if (_lockScreenWindow != null)
                    {
                        _lockScreenWindow.HideLockScreen();
                    }
                    IsLocked = false;
                    _logger.LogInformation("Lock screen hidden successfully");
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Failed to hide lock screen");
                }
            };

            if (app.Dispatcher.CheckAccess())
            {
                action();
            }
            else
            {
                app.Dispatcher.BeginInvoke(action);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error in HideLockScreen");
        }
    }

    private void EnsureWindowCreated()
    {
        if (_lockScreenWindow != null) return;

        var cafeService = _serviceProvider.GetService<ICafeManagementService>();
        var systemService = _serviceProvider.GetService<ISystemService>();
        var signalRService = _serviceProvider.GetService<ISignalRService>();
        var userSessionService = _serviceProvider.GetService<IUserSessionService>();
        var systemTrayService = _serviceProvider.GetService<ISystemTrayService>();

        _lockScreenViewModel = new LockScreenViewModel(
            cafeService ?? throw new InvalidOperationException("ICafeManagementService not registered"),
            systemService ?? throw new InvalidOperationException("ISystemService not registered"),
            signalRService ?? throw new InvalidOperationException("ISignalRService not registered"),
            userSessionService ?? throw new InvalidOperationException("IUserSessionService not registered")
        );

        _lockScreenWindow = new LockScreenWindow(_lockScreenViewModel, systemTrayService ?? throw new InvalidOperationException("ISystemTrayService not registered"))
        {
            WindowState = WindowState.Maximized,
            WindowStyle = WindowStyle.None,
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false,
            Topmost = true
        };

        if (System.Windows.Application.Current != null)
        {
            System.Windows.Application.Current.MainWindow = _lockScreenWindow;
        }
    }
}

