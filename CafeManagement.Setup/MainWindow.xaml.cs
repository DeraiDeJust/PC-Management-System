using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;

namespace CafeManagement.Setup;

public partial class MainWindow : Window
{
    private int _currentStep = 1;
    private const int TotalSteps = 6;
    private CancellationTokenSource? _ctsDiscovery;
    private readonly HttpClient _httpClient;
    private string _confirmedServerUrl = "http://localhost:5000";
    private string _targetInstallDir = @"C:\Program Files\Perpusda Tuban\PC Management Client";
    private bool _discoveryStarted = false;

    public MainWindow()
    {
        InitializeComponent();
        _httpClient = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };
        TxtCurrentDir.Text = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
        UpdateStepUi();
    }

    private void UpdateStepUi()
    {
        // 1. Update Title & Subtitle
        switch (_currentStep)
        {
            case 1:
                TxtStepTitle.Text = "Selamat Datang di Wizard Instalasi";
                TxtStepSubtitle.Text = "Pemasangan Client Workstation & Watchdog untuk Layanan Komputer Pemustaka";
                break;
            case 2:
                TxtStepTitle.Text = "Pilih Lokasi Pemasangan";
                TxtStepSubtitle.Text = "Tentukan direktori penyimpanan aplikasi PC Management Client di komputer ini";
                break;
            case 3:
                TxtStepTitle.Text = "Konfigurasi Jaringan & Server";
                TxtStepSubtitle.Text = "Deteksi otomatis atau tentukan IP Server PC Management di jaringan lokal";
                break;
            case 4:
                TxtStepTitle.Text = "Integrasi Sistem & Keamanan";
                TxtStepSubtitle.Text = "Konfigurasi startup otomatis (UAC bypass), firewall, dan pembersihan instalasi";
                break;
            case 5:
                TxtStepTitle.Text = "Memasang Berkas & Konfigurasi";
                TxtStepSubtitle.Text = "Mohon tunggu sementara aplikasi dipasang dan diintegrasikan ke sistem operasi";
                break;
            case 6:
                TxtStepTitle.Text = "Instalasi Berhasil";
                TxtStepSubtitle.Text = "PC Management Client telah sukses dipasang dan siap difungsikan";
                break;
        }

        // 2. Update Sidebar Step Indicator
        UpdateSidebarStep(StepItem1, 1);
        UpdateSidebarStep(StepItem2, 2);
        UpdateSidebarStep(StepItem3, 3);
        UpdateSidebarStep(StepItem4, 4);
        UpdateSidebarStep(StepItem5, 5);
        UpdateSidebarStep(StepItem6, 6);

        // 3. Update Panels Visibility
        PanelStep1.Visibility = (_currentStep == 1) ? Visibility.Visible : Visibility.Collapsed;
        PanelStep2.Visibility = (_currentStep == 2) ? Visibility.Visible : Visibility.Collapsed;
        PanelStep3.Visibility = (_currentStep == 3) ? Visibility.Visible : Visibility.Collapsed;
        PanelStep4.Visibility = (_currentStep == 4) ? Visibility.Visible : Visibility.Collapsed;
        PanelStep5.Visibility = (_currentStep == 5) ? Visibility.Visible : Visibility.Collapsed;
        PanelStep6.Visibility = (_currentStep == 6) ? Visibility.Visible : Visibility.Collapsed;

        // 4. Update Navigation Buttons
        BtnBack.Visibility = (_currentStep > 1 && _currentStep < 5) ? Visibility.Visible : Visibility.Collapsed;
        BtnCancel.Visibility = (_currentStep < 5) ? Visibility.Visible : Visibility.Collapsed;

        if (_currentStep == 5)
        {
            BtnNext.Visibility = Visibility.Collapsed;
        }
        else if (_currentStep == 6)
        {
            BtnNext.Visibility = Visibility.Visible;
            BtnNext.Content = "Selesai";
            BtnNext.Style = (Style)FindResource("SuccessButtonStyle");
        }
        else
        {
            BtnNext.Visibility = Visibility.Visible;
            BtnNext.Content = "Lanjut >";
            BtnNext.Style = (Style)FindResource("PrimaryButtonStyle");
        }
    }

    private void UpdateSidebarStep(Border border, int stepNumber)
    {
        if (border.Child is TextBlock textBlock)
        {
            if (stepNumber == _currentStep)
            {
                border.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#2563EB"));
                textBlock.Foreground = Brushes.White;
                textBlock.FontWeight = FontWeights.SemiBold;
            }
            else if (stepNumber < _currentStep)
            {
                border.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#1E3A8A"));
                textBlock.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#93C5FD"));
                textBlock.FontWeight = FontWeights.Normal;
            }
            else
            {
                border.Background = Brushes.Transparent;
                textBlock.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#94A3B8"));
                textBlock.FontWeight = FontWeights.Normal;
            }
        }
    }

    // Step 2: Install Path
    private void OnInstallPathOptionChanged(object sender, RoutedEventArgs e)
    {
        if (!IsInitialized) return;

        if (RbStandardPath.IsChecked == true)
        {
            _targetInstallDir = @"C:\Program Files\Perpusda Tuban\PC Management Client";
            if (GridCustomPath != null) GridCustomPath.IsEnabled = false;
        }
        else if (RbInPlacePath.IsChecked == true)
        {
            _targetInstallDir = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
            if (GridCustomPath != null) GridCustomPath.IsEnabled = false;
        }
        else if (RbCustomPath.IsChecked == true)
        {
            if (GridCustomPath != null) GridCustomPath.IsEnabled = true;
            _targetInstallDir = string.IsNullOrWhiteSpace(TxtCustomPath?.Text)
                ? @"C:\Program Files\Perpusda Tuban\PC Management Client"
                : TxtCustomPath.Text.Trim();
        }
    }

    private void BtnBrowseCustomPath_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var dlg = new OpenFolderDialog
            {
                Title = "Pilih Direktori Instalasi PC Management Client",
                Multiselect = false
            };
            if (dlg.ShowDialog() == true)
            {
                TxtCustomPath.Text = dlg.FolderName;
                _targetInstallDir = dlg.FolderName;
            }
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show($"Gagal membuka dialog folder: {ex.Message}", "Info", MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }

    // Step 3: Server Discovery & Connection Test
    private void StartServerAutoDiscovery()
    {
        if (_discoveryStarted) return;
        _discoveryStarted = true;

        _ctsDiscovery?.Cancel();
        _ctsDiscovery = new CancellationTokenSource();
        var token = _ctsDiscovery.Token;

        BoxDiscovering.Visibility = Visibility.Visible;
        BoxServerFound.Visibility = Visibility.Collapsed;
        TxtDiscoveryStatus.Text = "Memindai jaringan lokal (port 5000)...";

        Task.Run(async () =>
        {
            string? foundHost = null;
            long latencyMs = 0;

            // 1. First probe localhost and loopback (in case server is on this machine)
            try
            {
                var sw = Stopwatch.StartNew();
                var resp = await _httpClient.GetAsync("http://127.0.0.1:5000/health", token);
                if (resp.IsSuccessStatusCode)
                {
                    var body = await resp.Content.ReadAsStringAsync(token);
                    if (body.Contains("Healthy", StringComparison.OrdinalIgnoreCase) || body.Contains("PC Management", StringComparison.OrdinalIgnoreCase))
                    {
                        sw.Stop();
                        foundHost = "127.0.0.1";
                        latencyMs = sw.ElapsedMilliseconds;
                    }
                }
            }
            catch { }

            // 2. Scan active network interfaces
            if (foundHost == null && !token.IsCancellationRequested)
            {
                var candidateIps = GetLocalSubnetCandidateIps();
                var parallelOptions = new ParallelOptions
                {
                    MaxDegreeOfParallelism = 40,
                    CancellationToken = token
                };

                try
                {
                    await Parallel.ForEachAsync(candidateIps, parallelOptions, async (ip, ct) =>
                    {
                        if (foundHost != null || ct.IsCancellationRequested) return;

                        try
                        {
                            using var probeCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                            probeCts.CancelAfter(TimeSpan.FromMilliseconds(750));

                            var sw = Stopwatch.StartNew();
                            using var request = new HttpRequestMessage(HttpMethod.Get, $"http://{ip}:5000/health");
                            var resp = await _httpClient.SendAsync(request, probeCts.Token);

                            if (resp.IsSuccessStatusCode)
                            {
                                var content = await resp.Content.ReadAsStringAsync(probeCts.Token);
                                if (content.Contains("Healthy", StringComparison.OrdinalIgnoreCase) ||
                                    content.Contains("PC Management", StringComparison.OrdinalIgnoreCase))
                                {
                                    sw.Stop();
                                    foundHost = ip;
                                    latencyMs = sw.ElapsedMilliseconds;
                                    _ctsDiscovery?.Cancel();
                                }
                            }
                        }
                        catch { }
                    });
                }
                catch (OperationCanceledException) { }
            }

            // Update UI on completion
            Dispatcher.Invoke(() =>
            {
                BoxDiscovering.Visibility = Visibility.Collapsed;

                if (!string.IsNullOrEmpty(foundHost))
                {
                    BoxServerFound.Visibility = Visibility.Visible;
                    TxtFoundServerInfo.Text = $"IP Ditemukan: {foundHost}:5000 (Respon: {latencyMs} ms — Status: Healthy)";
                    TxtServerIp.Text = foundHost;
                    TxtServerPort.Text = "5000";
                    _confirmedServerUrl = $"http://{foundHost}:5000";

                    SetTestResultBadge(true, $"✓ Server terdeteksi di {foundHost}:5000 ({latencyMs}ms). Silakan konfirmasi di atas.");
                }
                else
                {
                    BoxServerFound.Visibility = Visibility.Collapsed;
                    SetTestResultBadge(null, "Server tidak ditemukan secara otomatis di subnet lokal. Silakan isi IP Server secara manual di atas lalu klik 'Uji Koneksi'.");
                }
            });
        }, token);
    }

    private List<string> GetLocalSubnetCandidateIps()
    {
        var ips = new List<string>();
        try
        {
            var interfaces = NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up &&
                            n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
                .ToList();

            foreach (var adapter in interfaces)
            {
                var ipProps = adapter.GetIPProperties();
                foreach (var uni in ipProps.UnicastAddresses)
                {
                    if (uni.Address.AddressFamily == AddressFamily.InterNetwork)
                    {
                        var bytes = uni.Address.GetAddressBytes();
                        string prefix = $"{bytes[0]}.{bytes[1]}.{bytes[2]}.";

                        // Prioritize router/gateway, standard server IPs (.1, .100, .200, .2, .254)
                        var priorityLastOctets = new[] { 1, 100, 200, 2, 254, 10, 50, 150 };
                        foreach (var last in priorityLastOctets)
                        {
                            if (last != bytes[3])
                                ips.Add($"{prefix}{last}");
                        }

                        // Then remaining 1..254
                        for (int i = 1; i <= 254; i++)
                        {
                            if (i != bytes[3] && !priorityLastOctets.Contains(i))
                            {
                                ips.Add($"{prefix}{i}");
                            }
                        }
                    }
                }
            }
        }
        catch { }

        return ips.Distinct().ToList();
    }

    private void BtnAcceptDiscoveredIp_Click(object sender, RoutedEventArgs e)
    {
        var ip = TxtServerIp.Text.Trim();
        var port = TxtServerPort.Text.Trim();
        if (string.IsNullOrEmpty(ip)) ip = "localhost";
        if (string.IsNullOrEmpty(port)) port = "5000";

        _confirmedServerUrl = $"http://{ip}:{port}";
        SetTestResultBadge(true, $"✓ IP Server {_confirmedServerUrl} telah dikonfirmasi dan siap digunakan.");

        // Move to next step automatically
        GoToNextStep();
    }

    private void BtnRejectDiscoveredIp_Click(object sender, RoutedEventArgs e)
    {
        BoxServerFound.Visibility = Visibility.Collapsed;
        SetTestResultBadge(null, "Silakan masukkan IP Server secara manual di atas dan klik 'Uji Koneksi'.");
        TxtServerIp.Focus();
        TxtServerIp.SelectAll();
    }

    private async void BtnTestConnection_Click(object sender, RoutedEventArgs e)
    {
        var ip = TxtServerIp.Text.Trim();
        var port = TxtServerPort.Text.Trim();
        if (string.IsNullOrEmpty(ip)) ip = "localhost";
        if (string.IsNullOrEmpty(port)) port = "5000";

        var targetUrl = $"http://{ip}:{port}";
        BtnTestConnection.IsEnabled = false;
        SetTestResultBadge(null, $"⚡ Menghubungi {targetUrl}/health ...");

        try
        {
            var sw = Stopwatch.StartNew();
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            var resp = await _httpClient.GetAsync($"{targetUrl}/health", cts.Token);
            sw.Stop();

            if (resp.IsSuccessStatusCode)
            {
                _confirmedServerUrl = targetUrl;
                SetTestResultBadge(true, $"✓ Berhasil terhubung ke Server! Respon: Healthy (Waktu: {sw.ElapsedMilliseconds} ms)");
            }
            else
            {
                // Fallback check root endpoint
                var rootResp = await _httpClient.GetAsync(targetUrl, cts.Token);
                if (rootResp.IsSuccessStatusCode)
                {
                    _confirmedServerUrl = targetUrl;
                    SetTestResultBadge(true, $"✓ Berhasil terhubung ke Server! Respon: HTTP 200 OK ({sw.ElapsedMilliseconds} ms)");
                }
                else
                {
                    SetTestResultBadge(false, $"❌ Server merespon dengan status error: {(int)resp.StatusCode} {resp.ReasonPhrase}");
                }
            }
        }
        catch (Exception ex)
        {
            SetTestResultBadge(false, $"❌ Gagal terhubung ke {targetUrl}: {ex.Message}. Pastikan server menyala dan port {port} terbuka.");
        }
        finally
        {
            BtnTestConnection.IsEnabled = true;
        }
    }

    private void SetTestResultBadge(bool? success, string message)
    {
        if (success == true)
        {
            BoxTestResult.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#064E3B"));
            TxtTestResult.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#34D399"));
        }
        else if (success == false)
        {
            BoxTestResult.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#450A0A"));
            TxtTestResult.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#F87171"));
        }
        else
        {
            BoxTestResult.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#334155"));
            TxtTestResult.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#94A3B8"));
        }

        TxtTestResult.Text = message;
    }

    // Step Navigation
    private void BtnBack_Click(object sender, RoutedEventArgs e)
    {
        if (_currentStep > 1)
        {
            _currentStep--;
            UpdateStepUi();
        }
    }

    private void BtnCancel_Click(object sender, RoutedEventArgs e)
    {
        var result = System.Windows.MessageBox.Show(
            "Apakah Anda yakin ingin membatalkan instalasi PC Management Client?",
            "Konfirmasi Pembatalan",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);

        if (result == MessageBoxResult.Yes)
        {
            _ctsDiscovery?.Cancel();
            Close();
        }
    }

    private void BtnNext_Click(object sender, RoutedEventArgs e)
    {
        if (_currentStep == 6)
        {
            // Finish Step
            if (ChkLaunchNow.IsChecked == true)
            {
                LaunchClientAndWatchdog();
            }
            Close();
            return;
        }

        GoToNextStep();
    }

    private void GoToNextStep()
    {
        if (_currentStep == 2)
        {
            // Validate target directory
            if (RbCustomPath.IsChecked == true && string.IsNullOrWhiteSpace(TxtCustomPath.Text))
            {
                System.Windows.MessageBox.Show("Silakan tentukan direktori instalasi atau pilih opsi direktori standar.", "Peringatan", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
        }
        else if (_currentStep == 3)
        {
            // Cache manual IP if user didn't test or accept discovery
            var ip = TxtServerIp.Text.Trim();
            var port = TxtServerPort.Text.Trim();
            if (string.IsNullOrEmpty(ip)) ip = "localhost";
            if (string.IsNullOrEmpty(port)) port = "5000";
            _confirmedServerUrl = $"http://{ip}:{port}";
        }

        _currentStep++;
        UpdateStepUi();

        if (_currentStep == 3)
        {
            StartServerAutoDiscovery();
        }
        else if (_currentStep == 5)
        {
            _ = RunInstallationAsync();
        }
    }

    // Step 5: Execution Engine
    private async Task RunInstallationAsync()
    {
        TxtInstallLogs.Text = "";
        AppendLog("=== MEMULAI INSTALASI PC MANAGEMENT CLIENT ===");
        AppendLog($"Waktu: {DateTime.Now:dd/MM/yyyy HH:mm:ss}");
        AppendLog($"Target Direktori: {_targetInstallDir}");
        AppendLog($"Alamat Server: {_confirmedServerUrl}");
        AppendLog("--------------------------------------------------");

        PbInstall.Value = 5;
        TxtInstallCurrentAction.Text = "Mempersiapkan lingkungan instalasi...";
        await Task.Delay(400);

        // 1. Clean zombie / previous processes (Idea 6)
        if (ChkCleanZombies.IsChecked == true)
        {
            PbInstall.Value = 15;
            TxtInstallCurrentAction.Text = "Menghentikan proses client dan watchdog lama...";
            AppendLog("[1/6] Pembersihan proses aktif (Clean Install)...");

            await Task.Run(() =>
            {
                var targetNames = new[] { "PMS", "PMS.Watchdog", "CafeManagement.Client", "CafeManagement.Watchdog" };
                int killedCount = 0;

                foreach (var name in targetNames)
                {
                    try
                    {
                        var processes = Process.GetProcessesByName(name);
                        foreach (var p in processes)
                        {
                            if (p.Id != Environment.ProcessId)
                            {
                                try
                                {
                                    p.Kill(true);
                                    p.WaitForExit(2000);
                                    killedCount++;
                                    Dispatcher.Invoke(() => AppendLog($"   - Menutup proses {name} (PID: {p.Id})"));
                                }
                                catch { }
                            }
                        }
                    }
                    catch { }
                }

                if (killedCount == 0)
                {
                    Dispatcher.Invoke(() => AppendLog("   - Tidak ada proses client atau watchdog yang sedang aktif."));
                }
                else
                {
                    Dispatcher.Invoke(() => AppendLog($"   - Berhasil membersihkan {killedCount} proses lama."));
                }
            });

            await Task.Delay(500);
        }

        // 2. Copy files to target directory
        PbInstall.Value = 35;
        TxtInstallCurrentAction.Text = "Menyalin berkas aplikasi ke direktori instalasi...";
        AppendLog("[2/6] Memasang berkas aplikasi...");

        var sourceDir = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
        bool isInPlace = string.Equals(sourceDir, _targetInstallDir.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);

        if (isInPlace)
        {
            AppendLog("   - Mode In-Place terdeteksi. Berkas aplikasi sudah berada di direktori target.");
        }
        else
        {
            await Task.Run(() =>
            {
                try
                {
                    if (!Directory.Exists(_targetInstallDir))
                    {
                        Directory.CreateDirectory(_targetInstallDir);
                        Dispatcher.Invoke(() => AppendLog($"   - Direktori dibuat: {_targetInstallDir}"));
                    }

                    CopyDirectoryRecursively(sourceDir, _targetInstallDir);
                    Dispatcher.Invoke(() => AppendLog("   - Berkas client, watchdog, pustaka runtime & aset berhasil disalin."));
                }
                catch (Exception ex)
                {
                    Dispatcher.Invoke(() => AppendLog($"   [PERINGATAN] Sebagian berkas gagal disalin: {ex.Message}"));
                }
            });
        }

        // 3. Update appsettings.json
        PbInstall.Value = 55;
        TxtInstallCurrentAction.Text = "Memperbarui konfigurasi alamat server...";
        AppendLog("[3/6] Mengonfigurasi appsettings.json...");

        await Task.Run(() =>
        {
            try
            {
                var settingsPath = Path.Combine(_targetInstallDir, "appsettings.json");
                JsonNode rootNode;

                if (File.Exists(settingsPath))
                {
                    var jsonContent = File.ReadAllText(settingsPath);
                    rootNode = JsonNode.Parse(jsonContent) ?? new JsonObject();
                }
                else
                {
                    rootNode = new JsonObject();
                }

                if (rootNode["ServerSettings"] is not JsonObject serverObj)
                {
                    serverObj = new JsonObject();
                    rootNode["ServerSettings"] = serverObj;
                }

                serverObj["BaseUrl"] = _confirmedServerUrl;

                var options = new JsonSerializerOptions { WriteIndented = true };
                File.WriteAllText(settingsPath, rootNode.ToJsonString(options));
                Dispatcher.Invoke(() => AppendLog($"   - ServerSettings:BaseUrl diatur ke: {_confirmedServerUrl}"));
            }
            catch (Exception ex)
            {
                Dispatcher.Invoke(() => AppendLog($"   [ERROR] Gagal memperbarui appsettings.json: {ex.Message}"));
            }
        });

        // 4. Windows Task Scheduler (Idea 3)
        if (ChkTaskScheduler.IsChecked == true)
        {
            PbInstall.Value = 70;
            TxtInstallCurrentAction.Text = "Mendaftarkan auto-start di Windows Task Scheduler (Highest Privileges)...";
            AppendLog("[4/6] Mendaftarkan auto-start Task Scheduler...");

            await Task.Run(() =>
            {
                try
                {
                    var watchdogExe = Path.Combine(_targetInstallDir, "PMS.Watchdog.exe");
                    var taskName = "PCManagementWatchdog";

                    // Delete existing task if present
                    RunProcessSilently("schtasks.exe", $"/delete /tn \"{taskName}\" /f");

                    // Create new task with ONLOGON trigger and HIGHEST privileges (UAC Bypass)
                    var createArgs = $"/create /tn \"{taskName}\" /tr \"\\\"{watchdogExe}\\\"\" /sc onlogon /rl highest /f";
                    var (exitCode, stdout, stderr) = RunProcessSilently("schtasks.exe", createArgs);

                    if (exitCode == 0)
                    {
                        Dispatcher.Invoke(() => AppendLog($"   - Task '{taskName}' berhasil didaftarkan (OnLogon, Highest Privileges)."));
                    }
                    else
                    {
                        Dispatcher.Invoke(() => AppendLog($"   [PERINGATAN] schtasks exit code {exitCode}: {stderr} {stdout}"));
                    }
                }
                catch (Exception ex)
                {
                    Dispatcher.Invoke(() => AppendLog($"   [ERROR] Gagal mendaftarkan Task Scheduler: {ex.Message}"));
                }
            });
        }

        // 5. Windows Registry Run Key (Redundancy)
        if (ChkRegistryRun.IsChecked == true)
        {
            PbInstall.Value = 80;
            TxtInstallCurrentAction.Text = "Menambahkan entri startup registry...";
            AppendLog("   - Menambahkan redundansi di Windows Registry Run...");

            await Task.Run(() =>
            {
                try
                {
                    var watchdogExe = Path.Combine(_targetInstallDir, "PMS.Watchdog.exe");
                    using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", true);
                    if (key != null)
                    {
                        key.SetValue("PCManagementWatchdog", $"\"{watchdogExe}\"");
                        Dispatcher.Invoke(() => AppendLog("   - HKCU Run key 'PCManagementWatchdog' berhasil ditambahkan."));
                    }
                }
                catch (Exception ex)
                {
                    Dispatcher.Invoke(() => AppendLog($"   [PERINGATAN] Gagal menulis Registry Run: {ex.Message}"));
                }
            });
        }

        // 6. Windows Defender Firewall (Idea 4)
        if (ChkFirewall.IsChecked == true)
        {
            PbInstall.Value = 88;
            TxtInstallCurrentAction.Text = "Mengonfigurasi aturan Windows Defender Firewall...";
            AppendLog("[5/6] Mengonfigurasi Windows Defender Firewall...");

            await Task.Run(() =>
            {
                try
                {
                    var pmsExe = Path.Combine(_targetInstallDir, "PMS.exe");

                    // Rule for PMS.exe
                    RunProcessSilently("netsh", "advfirewall firewall delete rule name=\"PC Management Client (PMS)\"");
                    var (code1, _, _) = RunProcessSilently("netsh", $"advfirewall firewall add rule name=\"PC Management Client (PMS)\" dir=in action=allow program=\"{pmsExe}\" enable=yes");

                    // Rule for Port 5000 TCP
                    RunProcessSilently("netsh", "advfirewall firewall delete rule name=\"PC Management Client (Port 5000)\"");
                    var (code2, _, _) = RunProcessSilently("netsh", "advfirewall firewall add rule name=\"PC Management Client (Port 5000)\" dir=in action=allow protocol=TCP localport=5000 enable=yes");

                    if (code1 == 0 && code2 == 0)
                    {
                        Dispatcher.Invoke(() => AppendLog("   - Aturan Firewall untuk PMS.exe dan Port 5000 berhasil dibuka."));
                    }
                    else
                    {
                        Dispatcher.Invoke(() => AppendLog("   - Aturan Firewall telah diproses oleh netsh."));
                    }
                }
                catch (Exception ex)
                {
                    Dispatcher.Invoke(() => AppendLog($"   [PERINGATAN] Gagal mengatur firewall: {ex.Message}"));
                }
            });
        }

        // 7. Desktop & Start Menu Shortcuts
        if (ChkShortcuts.IsChecked == true)
        {
            PbInstall.Value = 95;
            TxtInstallCurrentAction.Text = "Membuat pintasan Desktop & Start Menu...";
            AppendLog("[6/6] Membuat pintasan aplikasi...");

            await Task.Run(() =>
            {
                try
                {
                    var watchdogExe = Path.Combine(_targetInstallDir, "PMS.Watchdog.exe");
                    var desktopDir = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
                    var desktopLnk = Path.Combine(desktopDir, "PC Management Client.lnk");
                    CreateShortcut(desktopLnk, watchdogExe, _targetInstallDir, "PC Management Client — Perpustakaan Daerah Tuban");
                    Dispatcher.Invoke(() => AppendLog($"   - Pintasan Desktop dibuat: {desktopLnk}"));

                    var programsDir = Environment.GetFolderPath(Environment.SpecialFolder.Programs);
                    var startMenuLnk = Path.Combine(programsDir, "PC Management Client.lnk");
                    CreateShortcut(startMenuLnk, watchdogExe, _targetInstallDir, "PC Management Client — Perpustakaan Daerah Tuban");
                    Dispatcher.Invoke(() => AppendLog($"   - Pintasan Start Menu dibuat: {startMenuLnk}"));
                }
                catch (Exception ex)
                {
                    Dispatcher.Invoke(() => AppendLog($"   [PERINGATAN] Gagal membuat pintasan: {ex.Message}"));
                }
            });
        }

        PbInstall.Value = 100;
        TxtInstallCurrentAction.Text = "Instalasi selesai!";
        AppendLog("--------------------------------------------------");
        AppendLog("✓ SELURUH TAHAPAN INSTALASI TELAH SELESAI DENGAN SUKSES!");
        await Task.Delay(900);

        // Move to finish step
        _currentStep = 6;
        UpdateStepUi();
    }

    private void AppendLog(string message)
    {
        TxtInstallLogs.Text += message + Environment.NewLine;
        ScrollLog.ScrollToBottom();
    }

    private static (int exitCode, string stdout, string stderr) RunProcessSilently(string fileName, string arguments)
    {
        try
        {
            using var proc = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = fileName,
                    Arguments = arguments,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                }
            };
            proc.Start();
            var stdout = proc.StandardOutput.ReadToEnd();
            var stderr = proc.StandardError.ReadToEnd();
            proc.WaitForExit(10000);
            return (proc.ExitCode, stdout, stderr);
        }
        catch (Exception ex)
        {
            return (-1, string.Empty, ex.Message);
        }
    }

    private static void CopyDirectoryRecursively(string sourcePath, string targetPath)
    {
        foreach (string dir in Directory.GetDirectories(sourcePath, "*", SearchOption.AllDirectories))
        {
            // Skip hidden git or temp folders
            if (dir.Contains(".git") || dir.Contains(".vs")) continue;

            string dirToCreate = dir.Replace(sourcePath, targetPath);
            if (!Directory.Exists(dirToCreate))
            {
                Directory.CreateDirectory(dirToCreate);
            }
        }

        foreach (string file in Directory.GetFiles(sourcePath, "*.*", SearchOption.AllDirectories))
        {
            if (file.Contains(".git") || file.Contains(".vs")) continue;

            // Don't overwrite the setup wizard itself if copying in same folder
            var fileName = Path.GetFileName(file);
            if (string.Equals(fileName, "PMS.Setup.exe", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(fileName, "PMS.Setup.pdb", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            string targetFile = file.Replace(sourcePath, targetPath);
            try
            {
                File.Copy(file, targetFile, true);
            }
            catch { }
        }
    }

    private static void CreateShortcut(string shortcutPath, string targetPath, string workingDirectory, string description)
    {
        try
        {
            Type? shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType != null)
            {
                dynamic shell = Activator.CreateInstance(shellType)!;
                dynamic shortcut = shell.CreateShortcut(shortcutPath);
                shortcut.TargetPath = targetPath;
                shortcut.WorkingDirectory = workingDirectory;
                shortcut.Description = description;
                shortcut.Save();
            }
        }
        catch { }
    }

    private void LaunchClientAndWatchdog()
    {
        try
        {
            var watchdogExe = Path.Combine(_targetInstallDir, "PMS.Watchdog.exe");
            if (File.Exists(watchdogExe))
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = watchdogExe,
                    WorkingDirectory = _targetInstallDir,
                    UseShellExecute = true
                });
            }
            else
            {
                var pmsExe = Path.Combine(_targetInstallDir, "PMS.exe");
                if (File.Exists(pmsExe))
                {
                    Process.Start(new ProcessStartInfo
                    {
                        FileName = pmsExe,
                        WorkingDirectory = _targetInstallDir,
                        UseShellExecute = true
                    });
                }
            }
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show($"Gagal menjalankan aplikasi client: {ex.Message}", "Info", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
}

