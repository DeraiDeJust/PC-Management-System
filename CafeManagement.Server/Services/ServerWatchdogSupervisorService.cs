using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace CafeManagement.Server.Services;

/// <summary>
/// Background service that supervises the Server Watchdog process (PCManagement.Server.Watchdog.exe).
/// Creates a mutual watchdog pattern:
/// - Watchdog monitors and restarts the Server if it crashes or is closed.
/// - Server monitors and restarts the Watchdog if it is terminated.
/// </summary>
public class ServerWatchdogSupervisorService : BackgroundService
{
    private readonly ILogger<ServerWatchdogSupervisorService> _logger;
    private readonly IHostApplicationLifetime _appLifetime;
    private readonly string _cleanExitFilePath;
    private volatile bool _isSystemShuttingDown = false;

    public ServerWatchdogSupervisorService(
        ILogger<ServerWatchdogSupervisorService> logger,
        IHostApplicationLifetime appLifetime)
    {
        _logger = logger;
        _appLifetime = appLifetime;
        _cleanExitFilePath = Path.Combine(AppContext.BaseDirectory, ".server_clean_exit");

        _appLifetime.ApplicationStopping.Register(() =>
        {
            _isSystemShuttingDown = true;
            _logger.LogInformation("Server stopping signal detected. Server watchdog supervisor halting.");
        });
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("Server Watchdog Supervisor Service started");

        // Wait briefly after server startup before checking watchdog to allow initialization
        try
        {
            await Task.Delay(2500, stoppingToken);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        while (!stoppingToken.IsCancellationRequested && !_isSystemShuttingDown)
        {
            try
            {
                if (IsCleanExitRequested())
                {
                    _logger.LogDebug("Clean exit detected for server watchdog. Supervision suspended.");
                    break;
                }

                EnsureWatchdogRunning();
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Error occurred in Server Watchdog Supervisor loop");
            }

            try
            {
                await Task.Delay(2500, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }

        _logger.LogInformation("Server Watchdog Supervisor Service stopped");
    }

    private void EnsureWatchdogRunning()
    {
        if (_isSystemShuttingDown || IsCleanExitRequested())
            return;

        // Clean up zombie processes and find living watchdog
        var livingWatchdog = FindLivingWatchdogProcess();
        if (livingWatchdog != null)
        {
            livingWatchdog.Dispose();
            return;
        }

        // Watchdog process is NOT running! Locate executable and relaunch
        string watchdogPath = ResolveWatchdogExePath();
        if (!File.Exists(watchdogPath))
        {
            _logger.LogDebug("Server Watchdog executable not found at: {Path}", watchdogPath);
            return;
        }

        _logger.LogWarning("Server Watchdog process not running! Relaunching {Path}...", watchdogPath);

        try
        {
            string baseDir = Path.GetDirectoryName(watchdogPath) ?? AppContext.BaseDirectory;
            var psi = new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = $"/c start \"\" \"{watchdogPath}\"",
                WorkingDirectory = baseDir,
                CreateNoWindow = true,
                UseShellExecute = false
            };

            Process.Start(psi);
            _logger.LogInformation("Server Watchdog launched detached: {Path}", watchdogPath);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to launch Server Watchdog process");
        }
    }

    private static Process? FindLivingWatchdogProcess()
    {
        try
        {
            var candidates = Process.GetProcessesByName("PCManagement.Server.Watchdog")
                .Concat(Process.GetProcessesByName("PMS.Server.Watchdog"))
                .Concat(Process.GetProcessesByName("CafeManagement.Server.Watchdog"))
                .ToList();

            foreach (var p in candidates)
            {
                try
                {
                    if (!p.HasExited)
                    {
                        p.Refresh();
                        if (!p.HasExited && p.Threads.Count > 0)
                        {
                            return p;
                        }
                    }

                    // Dead zombie process
                    try { p.Kill(); } catch { }
                    p.Dispose();
                }
                catch
                {
                    p.Dispose();
                }
            }
        }
        catch { }

        return null;
    }

    private bool IsCleanExitRequested()
    {
        if (!File.Exists(_cleanExitFilePath))
            return false;

        try
        {
            var fileInfo = new FileInfo(_cleanExitFilePath);
            // Ignore flag files older than 60 seconds (stale from previous crashes)
            if (DateTime.UtcNow - fileInfo.LastWriteTimeUtc > TimeSpan.FromSeconds(60))
            {
                try { File.Delete(_cleanExitFilePath); } catch { }
                return false;
            }

            return true;
        }
        catch
        {
            return false;
        }
    }

    private string ResolveWatchdogExePath()
    {
        string baseDir = AppContext.BaseDirectory;

        string direct = Path.Combine(baseDir, "PCManagement.Server.Watchdog.exe");
        if (File.Exists(direct)) return direct;

        string alt = Path.Combine(baseDir, "PMS.Server.Watchdog.exe");
        if (File.Exists(alt)) return alt;

        // Dev candidate
        var devCandidate = Path.GetFullPath(Path.Combine(baseDir, @"..\..\..\..\CafeManagement.Server.Watchdog\bin\Debug\net10.0-windows\win-x64\PCManagement.Server.Watchdog.exe"));
        if (File.Exists(devCandidate)) return devCandidate;

        var devCandidateRel = Path.GetFullPath(Path.Combine(baseDir, @"..\..\..\..\CafeManagement.Server.Watchdog\bin\Release\net10.0-windows\win-x64\PCManagement.Server.Watchdog.exe"));
        if (File.Exists(devCandidateRel)) return devCandidateRel;

        return direct;
    }
}
