using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace CafeManagement.Server.Watchdog;

internal static class Program
{
    private static Mutex? _instanceMutex;

    [STAThread]
    private static void Main(string[] args)
    {
        // Enforce single instance of Server Watchdog
        bool isOnlyInstance = false;
        try
        {
            _instanceMutex = new Mutex(true, @"Local\PMS_Server_Watchdog_Mutex", out bool createdNew);
            if (createdNew)
            {
                isOnlyInstance = true;
            }
            else
            {
                isOnlyInstance = _instanceMutex.WaitOne(TimeSpan.FromSeconds(1), false);
            }
        }
        catch (AbandonedMutexException)
        {
            isOnlyInstance = true;
        }
        catch
        {
            var others = Process.GetProcessesByName("PCManagement.Server.Watchdog")
                .Concat(Process.GetProcessesByName("PMS.Server.Watchdog"))
                .Where(p => p.Id != Environment.ProcessId);
            isOnlyInstance = !others.Any();
        }

        if (!isOnlyInstance)
        {
            // Already running! Open Web Admin in browser for the user
            try
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = "http://localhost:5000/admin/",
                    UseShellExecute = true
                });
            }
            catch { }
            return;
        }

        AppDomain.CurrentDomain.UnhandledException += (s, e) =>
        {
            try
            {
                string crashPath = Path.Combine(AppContext.BaseDirectory, "server_watchdog_crash.log");
                File.WriteAllText(crashPath, e.ExceptionObject?.ToString());
            }
            catch { }
        };

        Application.SetHighDpiMode(HighDpiMode.SystemAware);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        try
        {
            Application.Run(new ServerWatchdogApplicationContext(args));
        }
        finally
        {
            try
            {
                _instanceMutex?.ReleaseMutex();
                _instanceMutex?.Dispose();
            }
            catch { }
        }
    }
}
