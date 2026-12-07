using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;

namespace CafeManagement.Client.Views;

public partial class ServerSettingsWindow : Window
{
    public ServerSettingsWindow(string currentServerUrl)
    {
        InitializeComponent();
        ServerUrlBox.Text = currentServerUrl;
        ServerUrlBox.SelectAll();
        ServerUrlBox.Focus();
    }

    private void CancelButton_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }

    private void SaveButton_Click(object sender, RoutedEventArgs e)
    {
        var serverUrl = ServerUrlBox.Text.Trim().TrimEnd('/');
        if (!Uri.TryCreate(serverUrl, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            System.Windows.MessageBox.Show("Masukkan URL server yang valid dengan http:// atau https://.",
                "Invalid server address", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        try
        {
            var settingsDirectory = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "CafeManagement");
            Directory.CreateDirectory(settingsDirectory);
            var settingsPath = Path.Combine(settingsDirectory, "client-settings.json");
            var settings = File.Exists(settingsPath)
                ? JsonNode.Parse(File.ReadAllText(settingsPath)) as JsonObject ?? new JsonObject()
                : new JsonObject();

            if (settings["ServerSettings"] is not JsonObject serverSettings)
            {
                serverSettings = new JsonObject();
                settings["ServerSettings"] = serverSettings;
            }

            serverSettings["BaseUrl"] = serverUrl;
            File.WriteAllText(settingsPath, settings.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));

            var app = (App)System.Windows.Application.Current;
            var watchdogService = app.ServiceProvider.GetService(typeof(CafeManagement.Client.Services.Interfaces.IWatchdogService)) as CafeManagement.Client.Services.Interfaces.IWatchdogService;
            watchdogService?.SignalCleanExit();

            var executablePath = Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(executablePath))
                throw new InvalidOperationException("Client executable path could not be determined.");

            Process.Start(new ProcessStartInfo(executablePath) { UseShellExecute = true });
            System.Windows.Application.Current.Shutdown();
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show($"Gagal menyimpan alamat server: {ex.Message}",
                "Save failed", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void CloseAppButton_Click(object sender, RoutedEventArgs e)
    {
        var result = System.Windows.MessageBox.Show(
            "Apakah Anda yakin ingin menutup aplikasi PC Management Client dan menghentikan watchdog?",
            "Konfirmasi Tutup Aplikasi",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);

        if (result == MessageBoxResult.Yes)
        {
            try
            {
                var app = (App)System.Windows.Application.Current;
                var watchdogService = app.ServiceProvider.GetService(typeof(CafeManagement.Client.Services.Interfaces.IWatchdogService)) as CafeManagement.Client.Services.Interfaces.IWatchdogService;
                watchdogService?.SignalCleanExit();

                // Terminate watchdog process so it won't relaunch
                foreach (var p in Process.GetProcessesByName("PMS.Watchdog").Concat(Process.GetProcessesByName("CafeManagement.Watchdog")))
                {
                    try { p.Kill(); } catch { }
                    p.Dispose();
                }
            }
            catch { }

            System.Windows.Application.Current.Shutdown();
        }
    }
}