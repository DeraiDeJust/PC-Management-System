using System.Diagnostics;
using System.IO;
using CafeManagement.Client.Services.Interfaces;
using Microsoft.Extensions.Logging;
using Microsoft.Win32;

namespace CafeManagement.Client.Services;

public class WatchdogService : IWatchdogService
{
    private readonly ILogger<WatchdogService> _logger;
    private readonly System.Timers.Timer _checkTimer;
    private readonly string _cleanExitFilePath;
    private volatile bool _isCleanExit = false;

    public WatchdogService(ILogger<WatchdogService> logger)
    {
        _logger = logger;
        _cleanExitFilePath = Path.Combine(AppContext.BaseDirectory, ".clean_exit");

        // Periodic check to ensure watchdog process is continuously alive (every 1 second)
        _checkTimer = new System.Timers.Timer(1000);
        _checkTimer.Elapsed += (s, e) =>
        {
            if (!_isCleanExit)
            {
                EnsureWatchdogRunning();
            }
        };

        // If Windows session is ending, mark clean exit so watchdog won't relaunch client
        SystemEvents.SessionEnding += (s, e) =>
        {
            SignalCleanExit();
        };
    }

    public void Start()
    {
        _isCleanExit = false;
        try
        {
            if (File.Exists(_cleanExitFilePath))
            {
                File.Delete(_cleanExitFilePath);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to clean old exit flag file");
        }

        EnsureWatchdogRunning();
        _checkTimer.Start();
        _logger.LogInformation("Watchdog service started and monitoring active");
    }

    public void EnsureWatchdogRunning()
    {
        if (_isCleanExit) return;

        try
        {
            var processes = Process.GetProcessesByName("PMS.Watchdog");
            if (processes.Length == 0)
            {
                processes = Process.GetProcessesByName("CafeManagement.Watchdog");
            }

            if (processes.Length > 0)
            {
                // Already running
                foreach (var p in processes)
                {
                    p.Dispose();
                }
                return;
            }

            // Watchdog is not running, find executable and launch it
            string baseDir = AppContext.BaseDirectory;
            string watchdogPath = Path.Combine(baseDir, "PMS.Watchdog.exe");
            if (!File.Exists(watchdogPath))
            {
                watchdogPath = Path.Combine(baseDir, "CafeManagement.Watchdog.exe");
            }

            // Fallback for development/debug environment
            if (!File.Exists(watchdogPath))
            {
                var candidate = Path.GetFullPath(Path.Combine(baseDir, @"..\..\..\..\CafeManagement.Watchdog\bin\Debug\net10.0-windows\win-x64\PMS.Watchdog.exe"));
                if (!File.Exists(candidate))
                {
                    candidate = Path.GetFullPath(Path.Combine(baseDir, @"..\..\..\..\CafeManagement.Watchdog\bin\Debug\net10.0-windows\win-x64\CafeManagement.Watchdog.exe"));
                }

                if (File.Exists(candidate))
                {
                    watchdogPath = candidate;
                }
            }

            if (File.Exists(watchdogPath))
            {
                string currentClientPath = Environment.ProcessPath ?? Process.GetCurrentProcess().MainModule?.FileName ?? Path.Combine(baseDir, "PMS.exe");

                var psi = new ProcessStartInfo
                {
                    FileName = "cmd.exe",
                    Arguments = $"/c start \"\" \"{watchdogPath}\" \"{currentClientPath}\"",
                    WorkingDirectory = Path.GetDirectoryName(watchdogPath) ?? baseDir,
                    CreateNoWindow = true,
                    UseShellExecute = false
                };
                Process.Start(psi);
                _logger.LogInformation("Watchdog process launched detached: {Path}", watchdogPath);
            }
            else
            {
                _logger.LogWarning("Watchdog executable not found at: {Path}", watchdogPath);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error while ensuring watchdog is running");
        }
    }

    public void SignalCleanExit()
    {
        _isCleanExit = true;
        _checkTimer.Stop();
        try
        {
            File.WriteAllText(_cleanExitFilePath, DateTime.UtcNow.ToString("o"));
            _logger.LogInformation("Signaled clean exit flag file to watchdog");
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to create clean exit flag file");
        }
    }

    public void Dispose()
    {
        // NOTE: Do NOT call SignalCleanExit() here!
        // Dispose() runs when the DI container shuts down or when the application exits,
        // which includes when killed/closed by Task Manager (WM_CLOSE).
        // Clean exit should only be signaled via explicit Admin action or OS shutdown.
        _checkTimer.Stop();
        _checkTimer.Dispose();
    }
}

