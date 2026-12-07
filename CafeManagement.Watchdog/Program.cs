using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using Microsoft.Win32;

namespace CafeManagement.Watchdog;

internal static class Program
{
    private static Mutex? _instanceMutex;
    private static volatile bool _isSystemShuttingDown = false;

    [STAThread]
    private static void Main(string[] args)
    {
        Log($"Watchdog starting. Args: {string.Join(" ", args)}");

        // Ensure only one instance of Watchdog runs at a time
        bool isOnlyWatchdog = false;
        try
        {
            _instanceMutex = new Mutex(true, @"Local\PMS_Watchdog_Mutex", out bool createdNew);
            if (createdNew)
            {
                isOnlyWatchdog = true;
            }
            else
            {
                isOnlyWatchdog = _instanceMutex.WaitOne(0, false);
            }
        }
        catch (AbandonedMutexException)
        {
            isOnlyWatchdog = true;
        }
        catch (Exception ex)
        {
            Log($"Mutex error: {ex.Message}");
            isOnlyWatchdog = (Process.GetProcessesByName("PMS.Watchdog").Length + Process.GetProcessesByName("CafeManagement.Watchdog").Length) <= 1;
        }

        Log($"isOnlyWatchdog: {isOnlyWatchdog}");

        if (!isOnlyWatchdog)
        {
            Log("Another watchdog instance detected. Exiting.");
            return;
        }

        // Listen for Windows shutdown or logoff to prevent restart loops on reboot
        SystemEvents.SessionEnding += (s, e) =>
        {
            _isSystemShuttingDown = true;
            Log("System session ending detected.");
        };

        AppDomain.CurrentDomain.ProcessExit += (s, e) =>
        {
            Log("ProcessExit triggered.");
            try
            {
                _instanceMutex?.ReleaseMutex();
                _instanceMutex?.Dispose();
            }
            catch
            {
                // Ignored during teardown
            }
        };

        string baseDir = AppContext.BaseDirectory;
        string clientExePath = Path.Combine(baseDir, "PMS.exe");
        if (!File.Exists(clientExePath))
        {
            clientExePath = Path.Combine(baseDir, "CafeManagement.Client.exe");
        }

        // Allow passing explicit path to client executable if needed
        if (args.Length > 0 && File.Exists(args[0]))
        {
            clientExePath = args[0];
            baseDir = Path.GetDirectoryName(clientExePath) ?? baseDir;
        }
        else if (!File.Exists(clientExePath))
        {
            var debugCandidate = Path.GetFullPath(Path.Combine(baseDir, @"..\..\..\..\CafeManagement.Client\bin\Debug\net10.0-windows\win-x64\PMS.exe"));
            if (!File.Exists(debugCandidate))
            {
                debugCandidate = Path.GetFullPath(Path.Combine(baseDir, @"..\..\..\..\CafeManagement.Client\bin\Debug\net10.0-windows\win-x64\CafeManagement.Client.exe"));
            }

            if (File.Exists(debugCandidate))
            {
                clientExePath = debugCandidate;
                baseDir = Path.GetDirectoryName(clientExePath) ?? baseDir;
            }
        }

        Log($"clientExePath resolved to: {clientExePath}");
        string cleanExitPath = Path.Combine(baseDir, ".clean_exit");

        while (!_isSystemShuttingDown)
        {
            try
            {
                // Check if admin explicitly authorized a clean exit
                if (IsCleanExitRequested(cleanExitPath))
                {
                    Log("Clean exit requested at top of loop. Exiting watchdog.");
                    break;
                }

                // Locate running, active client process (filter out dead zombies with 0 threads)
                var activeClient = FindLivingClientProcess();

                if (activeClient != null)
                {
                    Log($"Found living client process PID {activeClient.Id}. Monitoring actively...");
                    try
                    {
                        // Monitor the active client with timed checks (DO NOT BLOCK INDEFINITELY!)
                        while (!_isSystemShuttingDown)
                        {
                            if (IsCleanExitRequested(cleanExitPath))
                            {
                                Log("Clean exit requested during active monitor. Exiting watchdog.");
                                return;
                            }

                            // Wait up to 500ms for process to signal exit
                            if (activeClient.WaitForExit(500))
                            {
                                Log($"Client process PID {activeClient.Id} signaled exit.");
                                break;
                            }

                            // Verify the process is still truly alive (not a 0-thread terminating zombie)
                            if (!IsProcessAlive(activeClient))
                            {
                                Log($"Client process PID {activeClient.Id} is no longer alive (0 threads or terminating zombie).");
                                try { activeClient.Kill(); } catch { }
                                break;
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        Log($"Exception monitoring client: {ex.Message}");
                    }
                    finally
                    {
                        activeClient.Dispose();
                    }

                    // Check if exit was clean or system shutting down
                    if (_isSystemShuttingDown || IsCleanExitRequested(cleanExitPath))
                    {
                        Log("Clean exit requested or system shutting down. Exiting watchdog loop.");
                        break;
                    }

                    // Client was closed or terminated unexpectedly (e.g. killed via Task Manager)!
                    Log("Client died unexpectedly! Cleaning up zombies and relaunching...");
                    CleanUpDeadClientProcesses();

                    Thread.Sleep(300);
                    LaunchClientDetached(clientExePath, baseDir);

                    // Wait and ensure the client is actually running with active threads
                    WaitForClientToStart(clientExePath, baseDir, 5000);
                }
                else
                {
                    // No living client process found!
                    if (_isSystemShuttingDown || IsCleanExitRequested(cleanExitPath))
                    {
                        Log("Clean exit requested while client not running. Exiting watchdog loop.");
                        break;
                    }

                    Log("No living client process detected. Cleaning up zombies and launching client...");
                    CleanUpDeadClientProcesses();
                    LaunchClientDetached(clientExePath, baseDir);

                    // Wait and verify client process starts
                    WaitForClientToStart(clientExePath, baseDir, 5000);
                }
            }
            catch (Exception ex)
            {
                Log($"Watchdog loop error: {ex}");
                Thread.Sleep(1000);
            }
        }
        Log("Watchdog terminating cleanly.");
    }

    private static bool IsProcessAlive(Process process)
    {
        try
        {
            if (process.HasExited) return false;
            process.Refresh();
            if (process.HasExited) return false;
            // In Windows, when a process is killed by Task Manager TerminateProcess,
            // its threads are destroyed immediately (Threads.Count == 0).
            // A process with 0 threads cannot execute code and is a dead zombie.
            return process.Threads.Count > 0;
        }
        catch
        {
            return false;
        }
    }

    private static Process? FindLivingClientProcess()
    {
        try
        {
            var candidates = Process.GetProcessesByName("PMS")
                .Concat(Process.GetProcessesByName("CafeManagement.Client"))
                .ToList();

            Process? validProcess = null;
            foreach (var p in candidates)
            {
                if (IsProcessAlive(p))
                {
                    if (validProcess == null)
                    {
                        validProcess = p;
                    }
                    else
                    {
                        // Multiple active instances? Kill extra duplicate
                        try { p.Kill(); } catch { }
                        p.Dispose();
                    }
                }
                else
                {
                    // Dead zombie process! Force kill it so Windows cleans up kernel handle
                    try { p.Kill(); } catch { }
                    p.Dispose();
                }
            }
            return validProcess;
        }
        catch
        {
            return null;
        }
    }

    private static void CleanUpDeadClientProcesses()
    {
        try
        {
            var candidates = Process.GetProcessesByName("PMS")
                .Concat(Process.GetProcessesByName("CafeManagement.Client"));

            foreach (var p in candidates)
            {
                try
                {
                    if (!IsProcessAlive(p))
                    {
                        Log($"Force terminating zombie process PID {p.Id}");
                        p.Kill();
                    }
                }
                catch { }
                finally
                {
                    p.Dispose();
                }
            }
        }
        catch { }
    }

    private static bool WaitForClientToStart(string clientExePath, string baseDir, int timeoutMs)
    {
        var sw = Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < timeoutMs && !_isSystemShuttingDown)
        {
            Thread.Sleep(400);
            var living = FindLivingClientProcess();
            if (living != null)
            {
                Log($"Living client verified running (PID {living.Id}) after {sw.ElapsedMilliseconds}ms.");
                living.Dispose();
                return true;
            }
        }
        Log($"Client did not report alive within {timeoutMs}ms. Relaunching fallback...");
        LaunchClientDetached(clientExePath, baseDir);
        return false;
    }

    private static bool IsCleanExitRequested(string cleanExitPath)
    {
        if (!File.Exists(cleanExitPath)) return false;

        try
        {
            var fileInfo = new FileInfo(cleanExitPath);
            // Ignore flag files older than 60 seconds (stale from previous crashes)
            if (DateTime.UtcNow - fileInfo.LastWriteTimeUtc > TimeSpan.FromSeconds(60))
            {
                Log($"Ignoring stale clean exit file (age: {(DateTime.UtcNow - fileInfo.LastWriteTimeUtc).TotalSeconds}s)");
                try { File.Delete(cleanExitPath); } catch { }
                return false;
            }

            Log("Valid clean exit file detected!");
            try { File.Delete(cleanExitPath); } catch { }
            return true;
        }
        catch (Exception ex)
        {
            Log($"Error reading clean exit file: {ex.Message}");
            return false;
        }
    }

    private static void LaunchClientDetached(string clientExePath, string baseDir)
    {
        Log($"LaunchClientDetached called for: {clientExePath}");
        if (!File.Exists(clientExePath))
        {
            var pmsPath = Path.Combine(baseDir, "PMS.exe");
            var oldPath = Path.Combine(baseDir, "CafeManagement.Client.exe");
            var debugPms = Path.GetFullPath(Path.Combine(baseDir, @"..\..\..\..\CafeManagement.Client\bin\Debug\net10.0-windows\win-x64\PMS.exe"));
            var debugOld = Path.GetFullPath(Path.Combine(baseDir, @"..\..\..\..\CafeManagement.Client\bin\Debug\net10.0-windows\win-x64\CafeManagement.Client.exe"));

            if (File.Exists(pmsPath)) clientExePath = pmsPath;
            else if (File.Exists(oldPath)) clientExePath = oldPath;
            else if (File.Exists(debugPms)) clientExePath = debugPms;
            else if (File.Exists(debugOld)) clientExePath = debugOld;
            else
            {
                Log($"Client exe not found at: {clientExePath}");
                return;
            }
            baseDir = Path.GetDirectoryName(clientExePath) ?? baseDir;
        }

        try
        {
            // Launch via cmd.exe /c start to completely detach process tree from watchdog
            var psi = new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = $"/c start \"\" \"{clientExePath}\"",
                WorkingDirectory = Path.GetDirectoryName(clientExePath) ?? baseDir,
                CreateNoWindow = true,
                UseShellExecute = false
            };
            Process.Start(psi);
            Log("Client process launched via cmd detached.");
        }
        catch (Exception ex)
        {
            Log($"Failed to launch client detached: {ex.Message}. Falling back to direct start.");
            try
            {
                Process.Start(new ProcessStartInfo(clientExePath)
                {
                    WorkingDirectory = Path.GetDirectoryName(clientExePath) ?? baseDir,
                    UseShellExecute = true
                });
            }
            catch (Exception ex2)
            {
                Log($"Fallback direct launch failed: {ex2.Message}");
            }
        }
    }

    private static void Log(string message)
    {
        try
        {
            string logPath = Path.Combine(AppContext.BaseDirectory, "watchdog.log");
            string line = $"[{DateTime.UtcNow:yyyy-MM-dd HH:mm:ss.fff}] {message}{Environment.NewLine}";
            File.AppendAllText(logPath, line);
        }
        catch { }
    }
}
