using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;

namespace CafeManagement.Server.Watchdog;

public class ServerWatchdogApplicationContext : ApplicationContext
{
    private readonly NotifyIcon _trayIcon;
    private readonly ContextMenuStrip _contextMenu;
    private readonly ToolStripMenuItem _menuStatus;
    private readonly ToolStripMenuItem _menuOpenWeb;
    private readonly ToolStripMenuItem _menuToggleConsole;
    private readonly ToolStripMenuItem _menuRestart;
    private readonly ToolStripMenuItem _menuStop;

    private readonly HttpClient _httpClient;
    private readonly System.Windows.Forms.Timer _monitorTimer;
    private readonly string _serverBaseDir;
    private readonly string _cleanExitFilePath;

    private Process? _serverProcess;
    private bool _isServerConsoleVisible = false;
    private volatile bool _isSystemShuttingDown = false;
    private volatile bool _isCleanExitRequested = false;
    private int _consecutiveFailures = 0;
    private bool _hasShownInitialNotification = false;
    private ServerStatus _currentStatus = ServerStatus.Starting;

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    private const int SW_HIDE = 0;
    private const int SW_RESTORE = 9;

    public ServerWatchdogApplicationContext(string[] args)
    {
        _serverBaseDir = AppContext.BaseDirectory;
        _cleanExitFilePath = Path.Combine(_serverBaseDir, ".server_clean_exit");

        // Clean stale exit flag on startup
        try
        {
            if (File.Exists(_cleanExitFilePath))
            {
                File.Delete(_cleanExitFilePath);
            }
        }
        catch { }

        _httpClient = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };

        // 1. Build Context Menu
        _contextMenu = new ContextMenuStrip();
        _contextMenu.Font = new Font("Segoe UI", 9.5f, FontStyle.Regular);

        _menuStatus = new ToolStripMenuItem("📊 Memeriksa Status Server...")
        {
            Enabled = false,
            Font = new Font("Segoe UI", 9f, FontStyle.Bold)
        };
        _contextMenu.Items.Add(_menuStatus);
        _contextMenu.Items.Add(new ToolStripSeparator());

        _menuOpenWeb = new ToolStripMenuItem("🌐 Buka Web Admin Dashboard", null, (s, e) => OpenWebAdmin())
        {
            Font = new Font("Segoe UI", 9.5f, FontStyle.Bold)
        };
        _contextMenu.Items.Add(_menuOpenWeb);

        _menuToggleConsole = new ToolStripMenuItem("👁️ Tampilkan Konsol Server", null, (s, e) => ToggleServerConsole());
        _contextMenu.Items.Add(_menuToggleConsole);

        _menuRestart = new ToolStripMenuItem("🔄 Restart Server", null, (s, e) => RequestServerRestart());
        _contextMenu.Items.Add(_menuRestart);

        _contextMenu.Items.Add(new ToolStripSeparator());

        _menuStop = new ToolStripMenuItem("⏹️ Hentikan Server... (Perlu Password)", null, (s, e) => RequestServerStop())
        {
            ForeColor = Color.FromArgb(185, 28, 28) // Red 700
        };
        _contextMenu.Items.Add(_menuStop);

        // 2. Build Tray Icon
        _trayIcon = new NotifyIcon
        {
            Icon = ServerIconGenerator.CreateStatusIcon(ServerStatus.Starting),
            ContextMenuStrip = _contextMenu,
            Text = "PC Management Server — Memulai...",
            Visible = true
        };
        _trayIcon.DoubleClick += (s, e) => OpenWebAdmin();

        // 3. Register System Events
        SystemEvents.SessionEnding += (s, e) =>
        {
            _isSystemShuttingDown = true;
            Log("Windows session ending detected. Watchdog stopping cleanly.");
        };

        // 4. Start Monitoring Timer (runs every 4 seconds)
        _monitorTimer = new System.Windows.Forms.Timer { Interval = 4000 };
        _monitorTimer.Tick += async (s, e) => await CheckServerHealthAsync();

        Log("Server Watchdog started successfully.");

        // Initial launch & attach
        Task.Run(async () =>
        {
            EnsureServerRunning();
            await Task.Delay(1500);
            _monitorTimer.Start();
            await CheckServerHealthAsync();
        });
    }

    private void OpenWebAdmin()
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "http://localhost:5000/admin/",
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Gagal membuka browser: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void ToggleServerConsole()
    {
        if (_serverProcess == null || _serverProcess.HasExited)
        {
            MessageBox.Show("Proses server sedang tidak aktif.", "Info", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        try
        {
            _serverProcess.Refresh();
            var handle = _serverProcess.MainWindowHandle;
            if (handle == IntPtr.Zero)
            {
                MessageBox.Show("Jendela konsol server belum terpasang atau berjalan dalam mode tersembunyi.", "Info", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            if (_isServerConsoleVisible)
            {
                ShowWindow(handle, SW_HIDE);
                _isServerConsoleVisible = false;
                _menuToggleConsole.Text = "👁️ Tampilkan Konsol Server";
            }
            else
            {
                ShowWindow(handle, SW_RESTORE);
                SetForegroundWindow(handle);
                _isServerConsoleVisible = true;
                _menuToggleConsole.Text = "👁️ Sembunyikan Konsol Server";
            }
        }
        catch (Exception ex)
        {
            Log($"Error toggling console: {ex.Message}");
        }
    }

    private void RequestServerRestart()
    {
        var confirm = MessageBox.Show(
            "Apakah Anda yakin ingin me-restart Server PC Management?\nSeluruh koneksi komputer pemustaka akan disegarkan.",
            "Konfirmasi Restart Server",
            MessageBoxButtons.YesNo,
            MessageBoxIcon.Question);

        if (confirm == DialogResult.Yes)
        {
            Log("Admin requested server restart.");
            RestartServerImmediately();
        }
    }

    private void RequestServerStop()
    {
        using var dlg = new StopServerPasswordDialog(_serverBaseDir);
        if (dlg.ShowDialog() == DialogResult.OK)
        {
            Log("Admin password confirmed. Stopping server and exiting watchdog.");
            _isCleanExitRequested = true;
            _monitorTimer.Stop();

            try
            {
                File.WriteAllText(_cleanExitFilePath, DateTime.UtcNow.ToString("o"));
            }
            catch { }

            KillServerProcessCleanly();
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
            Application.Exit();
        }
    }

    private async Task CheckServerHealthAsync()
    {
        if (_isSystemShuttingDown || _isCleanExitRequested)
            return;

        // Check if process is dead
        if (!IsServerProcessAlive(_serverProcess))
        {
            Log("Server process is dead or missing! Relaunching automatically...");
            UpdateStatus(ServerStatus.Starting, "🟡 Server Terhenti — Menghidupkan ulang...");

            _trayIcon.ShowBalloonTip(
                4000,
                "Server PC Management Dipulihkan",
                "Aplikasi server sempat tertutup dan telah dihidupkan kembali secara otomatis oleh Watchdog.",
                ToolTipIcon.Warning);

            EnsureServerRunning();
            return;
        }

        // Probe HTTP health endpoint
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            var resp = await _httpClient.GetAsync("http://127.0.0.1:5000/health", cts.Token);

            if (resp.IsSuccessStatusCode)
            {
                _consecutiveFailures = 0;
                UpdateStatus(ServerStatus.Online, "🟢 PC Management Server (Aktif - Port 5000)");

                if (!_hasShownInitialNotification)
                {
                    _hasShownInitialNotification = true;
                    _trayIcon.ShowBalloonTip(
                        3500,
                        "Server PC Management Aktif",
                        "Server siap melayani komputer pemustaka di http://localhost:5000. Klik 2x ikon ini untuk membuka Admin.",
                        ToolTipIcon.Info);
                }
            }
            else
            {
                HandleHealthFailure($"HTTP {(int)resp.StatusCode}");
            }
        }
        catch (Exception ex)
        {
            HandleHealthFailure(ex.Message);
        }
    }

    private void HandleHealthFailure(string reason)
    {
        _consecutiveFailures++;
        Log($"Health check probe failed ({_consecutiveFailures}/4): {reason}");

        if (_consecutiveFailures < 4)
        {
            UpdateStatus(ServerStatus.Warning, $"🟡 Peringatan: Respon Server Lambat ({_consecutiveFailures}/4)");
        }
        else
        {
            Log("Server unresponsive for 4 consecutive probes (16+ seconds). Force restarting...");
            _consecutiveFailures = 0;
            _trayIcon.ShowBalloonTip(
                4000,
                "Server Tidak Merespons",
                "Server terdeteksi macet dan sedang di-restart otomatis oleh Watchdog.",
                ToolTipIcon.Warning);

            RestartServerImmediately();
        }
    }

    private void UpdateStatus(ServerStatus status, string text)
    {
        if (_currentStatus != status)
        {
            _currentStatus = status;
            _trayIcon.Icon = ServerIconGenerator.CreateStatusIcon(status);
        }

        _menuStatus.Text = text;
        string trayText = text.Length > 63 ? text.Substring(0, 60) + "..." : text;
        _trayIcon.Text = trayText;
    }

    private void EnsureServerRunning()
    {
        if (IsServerProcessAlive(_serverProcess))
            return;

        // Clean up zombie dead processes
        CleanUpZombies();

        // Check if an existing PCManagement.Server process is already running outside this watchdog
        var existing = FindLivingServerProcess();
        if (existing != null)
        {
            _serverProcess = existing;
            Log($"Attached to existing server process PID {_serverProcess.Id}.");
            return;
        }

        string serverExe = ResolveServerExePath();
        if (!File.Exists(serverExe))
        {
            Log($"[CRITICAL] Server executable not found at: {serverExe}");
            UpdateStatus(ServerStatus.Offline, "🔴 File PCManagement.Server.exe Tidak Ditemukan!");
            return;
        }

        try
        {
            Log($"Launching server: {serverExe}");
            var psi = new ProcessStartInfo
            {
                FileName = serverExe,
                WorkingDirectory = Path.GetDirectoryName(serverExe) ?? _serverBaseDir,
                UseShellExecute = true,
                WindowStyle = ProcessWindowStyle.Minimized // Start minimized to keep desktop clean
            };

            _serverProcess = Process.Start(psi);
            if (_serverProcess != null)
            {
                Log($"Server process started with PID {_serverProcess.Id}");

                // Hide the console window after a brief moment so it doesn't clutter taskbar
                Task.Run(async () =>
                {
                    for (int i = 0; i < 10; i++)
                    {
                        await Task.Delay(300);
                        if (_serverProcess == null || _serverProcess.HasExited) break;
                        _serverProcess.Refresh();
                        var handle = _serverProcess.MainWindowHandle;
                        if (handle != IntPtr.Zero)
                        {
                            ShowWindow(handle, SW_HIDE);
                            _isServerConsoleVisible = false;
                            break;
                        }
                    }
                });
            }
        }
        catch (Exception ex)
        {
            Log($"Failed to launch server: {ex.Message}");
            UpdateStatus(ServerStatus.Offline, "🔴 Gagal Menjalankan Server!");
        }
    }

    private void RestartServerImmediately()
    {
        KillServerProcessCleanly();
        Thread.Sleep(500);
        EnsureServerRunning();
    }

    private void KillServerProcessCleanly()
    {
        try
        {
            if (_serverProcess != null && !_serverProcess.HasExited)
            {
                Log($"Terminating server process PID {_serverProcess.Id}");
                _serverProcess.Kill(true);
                _serverProcess.WaitForExit(3000);
                _serverProcess.Dispose();
                _serverProcess = null;
            }
        }
        catch { }

        CleanUpZombies();
    }

    private static bool IsServerProcessAlive(Process? process)
    {
        if (process == null) return false;
        try
        {
            if (process.HasExited) return false;
            process.Refresh();
            if (process.HasExited) return false;
            return process.Threads.Count > 0;
        }
        catch
        {
            return false;
        }
    }

    private static Process? FindLivingServerProcess()
    {
        try
        {
            var candidates = Process.GetProcessesByName("PCManagement.Server")
                .Concat(Process.GetProcessesByName("CafeManagement.Server"))
                .ToList();

            foreach (var p in candidates)
            {
                if (IsServerProcessAlive(p))
                {
                    return p;
                }
                else
                {
                    try { p.Kill(); } catch { }
                    p.Dispose();
                }
            }
        }
        catch { }

        return null;
    }

    private static void CleanUpZombies()
    {
        try
        {
            var candidates = Process.GetProcessesByName("PCManagement.Server")
                .Concat(Process.GetProcessesByName("CafeManagement.Server"));

            foreach (var p in candidates)
            {
                try
                {
                    if (!IsServerProcessAlive(p))
                    {
                        p.Kill();
                        p.Dispose();
                    }
                }
                catch { }
            }
        }
        catch { }
    }

    private string ResolveServerExePath()
    {
        string direct = Path.Combine(_serverBaseDir, "PCManagement.Server.exe");
        if (File.Exists(direct)) return direct;

        string alt = Path.Combine(_serverBaseDir, "CafeManagement.Server.exe");
        if (File.Exists(alt)) return alt;

        // Development candidate
        var dev = Path.GetFullPath(Path.Combine(_serverBaseDir, @"..\..\..\..\CafeManagement.Server\bin\Debug\net10.0\win-x64\PCManagement.Server.exe"));
        if (File.Exists(dev)) return dev;

        return direct;
    }

    private void Log(string message)
    {
        try
        {
            string path = Path.Combine(_serverBaseDir, "server_watchdog.log");
            string line = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {message}{Environment.NewLine}";
            File.AppendAllText(path, line);
        }
        catch { }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _monitorTimer.Stop();
            _monitorTimer.Dispose();
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
            _contextMenu.Dispose();
            _httpClient.Dispose();
        }
        base.Dispose(disposing);
    }
}
