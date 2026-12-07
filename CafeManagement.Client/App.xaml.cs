using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Windows;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Configuration;
using CafeManagement.Client.Services;
using CafeManagement.Client.Services.Interfaces;
using CafeManagement.Client.ViewModels;
using CafeManagement.Client.Views;
using System.Globalization;
using System.Windows.Controls;
using System.Windows.Data;

namespace CafeManagement.Client;

/// <summary>
/// Interaction logic for App.xaml
/// </summary>
public partial class App : System.Windows.Application
{
    private static Mutex? _clientMutex;
    private IHost? _host;
    public IServiceProvider ServiceProvider => _host?.Services ?? throw new InvalidOperationException("Host not initialized");

    protected override void OnStartup(StartupEventArgs e)
    {
        AppDomain.CurrentDomain.UnhandledException += (s, args) =>
        {
            try { File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "client_crash.log"), args.ExceptionObject?.ToString()); } catch { }
        };
        DispatcherUnhandledException += (s, args) =>
        {
            try { File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "client_crash.log"), args.Exception?.ToString()); } catch { }
        };
        TaskScheduler.UnobservedTaskException += (s, args) =>
        {
            try { File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "client_crash.log"), args.Exception?.ToString()); } catch { }
        };

        // Enforce single instance of client application
        bool isOnlyInstance = false;
        try
        {
            _clientMutex = new Mutex(true, @"Local\PMS_Client_Instance_Mutex", out bool createdNew);
            if (createdNew)
            {
                isOnlyInstance = true;
            }
            else
            {
                // Wait briefly (up to 2s) in case previous instance is being torn down by Task Manager
                isOnlyInstance = _clientMutex.WaitOne(TimeSpan.FromSeconds(2), false);
            }
        }
        catch (AbandonedMutexException)
        {
            // Previous instance crashed or was killed by Task Manager, we now own the mutex
            isOnlyInstance = true;
        }
        catch
        {
            int currentPid = Environment.ProcessId;
            var otherLiving = Process.GetProcessesByName("PMS")
                .Concat(Process.GetProcessesByName("CafeManagement.Client"))
                .Where(p => p.Id != currentPid && !p.HasExited && p.Threads.Count > 0);
            isOnlyInstance = !otherLiving.Any();
        }

        if (!isOnlyInstance)
        {
            // Fallback safety check: verify if any other PMS process is truly ALIVE with active threads
            int currentPid = Environment.ProcessId;
            var livingOthers = Process.GetProcessesByName("PMS")
                .Concat(Process.GetProcessesByName("CafeManagement.Client"))
                .Where(p => p.Id != currentPid && !p.HasExited && p.Threads.Count > 0)
                .ToList();

            if (livingOthers.Count == 0)
            {
                // Mutex belonged to a dead/terminating 0-thread zombie; we are the sole living instance
                isOnlyInstance = true;
            }
            else
            {
                Shutdown();
                return;
            }
        }

        // Configure services
        _host = Host.CreateDefaultBuilder()
            .ConfigureAppConfiguration((context, config) =>
            {
                config.SetBasePath(AppContext.BaseDirectory);
                config.AddJsonFile("appsettings.json", optional: false, reloadOnChange: true);
                var userSettingsPath = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "CafeManagement",
                    "client-settings.json");
                config.AddJsonFile(userSettingsPath, optional: true, reloadOnChange: true);
            })
            .ConfigureServices((context, services) =>
            {
                // Register HttpClient
                services.AddHttpClient<CafeManagementService>();

                // Register services
                services.AddSingleton<ISignalRService, SignalRService>();
                services.AddSingleton<ICafeManagementService, CafeManagementService>();
                services.AddSingleton<ISystemService, SystemService>();
                services.AddSingleton<ILockScreenService, LockScreenService>();
                services.AddSingleton<IAdminAccessService, AdminAccessService>();
                services.AddSingleton<IScreenCaptureService, ScreenCaptureService>();
                services.AddSingleton<IUserSessionService, UserSessionService>();
                services.AddSingleton<ISystemTrayService, SystemTrayService>();
                services.AddSingleton<IRestrictionService, RestrictionService>();
                services.AddSingleton<IWatchdogService, WatchdogService>();
                services.AddSingleton<IQuoteDisplayService, QuoteDisplayService>();
                services.AddSingleton<IServerDiscoveryService, ServerDiscoveryService>();

                // Register background services
                services.AddSingleton<ConnectionRetryService>();
                services.AddHostedService(sp => sp.GetRequiredService<ConnectionRetryService>());
                services.AddHostedService<UnlockPollingService>();

                // Register view models
                services.AddTransient<LockScreenViewModel>();
                services.AddTransient<UserLoginViewModel>();

                // Register views
                services.AddTransient<LockScreenWindow>();
            })
            .ConfigureLogging(logging =>
            {
                logging.AddConsole();
                logging.AddDebug();
            })
            .Build();

        try
        {
            // Start the host
            _host.Start();

            // Start watchdog service to keep client process protected
            var watchdogService = _host.Services.GetRequiredService<IWatchdogService>();
            watchdogService.Start();

            // Connect SignalR immediately in background
            _ = Task.Run(async () =>
            {
                try
                {
                    var signalRService = _host.Services.GetRequiredService<ISignalRService>();
                    await signalRService.ConnectAsync();
                }
                catch
                {
                    // Ignore startup connection errors; ConnectionRetryService will retry
                }
            });

            // Initialize restriction service with cached policy
            _ = Task.Run(async () =>
            {
                try
                {
                    var restrictionService = _host.Services.GetRequiredService<IRestrictionService>();
                    await restrictionService.InitializeAsync();
                }
                catch
                {
                    // Ignore startup restriction cache init errors
                }
            });

            // Initialize quote display service
            _ = Task.Run(async () =>
            {
                try
                {
                    var quoteDisplayService = _host.Services.GetRequiredService<IQuoteDisplayService>();
                    await quoteDisplayService.InitializeAsync();
                }
                catch
                {
                    // Ignore startup quote display init errors
                }
            });

            var lockScreenService = _host.Services.GetRequiredService<ILockScreenService>();
            lockScreenService.ShowLockScreen();
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show($"Application startup failed: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown();
        }

        base.OnStartup(e);
    }

    private void HideFromTaskbar(Window window)
    {
        // Get window handle
        var helper = new System.Windows.Interop.WindowInteropHelper(window);
        var hwnd = helper.Handle;

        // Set window extended style to remove from taskbar
        var extendedStyle = GetWindowLong(hwnd, GWL_EXSTYLE);
        SetWindowLong(hwnd, GWL_EXSTYLE, extendedStyle | WS_EX_TOOLWINDOW);
    }

    // Windows API constants and functions
    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_TOOLWINDOW = 0x00000080;

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hwnd, int index);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern int SetWindowLong(IntPtr hwnd, int index, int newStyle);

    protected override void OnExit(ExitEventArgs e)
    {
        // NOTE: Do NOT call SignalCleanExit() here!
        // WM_CLOSE from Task Manager triggers OnExit.
        // Clean exit should only be signaled on OS shutdown or explicit Admin close.
        _host?.Dispose();
        try
        {
            _clientMutex?.ReleaseMutex();
            _clientMutex?.Dispose();
        }
        catch
        {
            // Ignore during exit
        }
        base.OnExit(e);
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

