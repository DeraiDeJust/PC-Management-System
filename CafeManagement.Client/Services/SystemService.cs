using CafeManagement.Client.Services.Interfaces;
using CafeManagement.Application.DTOs;
using Microsoft.Win32;
using System.Diagnostics;
using System.IO;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;

namespace CafeManagement.Client.Services;

public class SystemService : ISystemService
{
    public string GetLocalIpAddress()
    {
        try
        {
            using var socket = new System.Net.Sockets.Socket(System.Net.Sockets.AddressFamily.InterNetwork, System.Net.Sockets.SocketType.Dgram, 0);
            socket.Connect("8.8.8.8", 65530);
            var endPoint = socket.LocalEndPoint as System.Net.IPEndPoint;
            return endPoint?.Address.ToString() ?? "127.0.0.1";
        }
        catch
        {
            return "127.0.0.1";
        }
    }

    public string GetMacAddress()
    {
        try
        {
            var nics = System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces();
            var firstNic = nics.FirstOrDefault(nic => nic.OperationalStatus == System.Net.NetworkInformation.OperationalStatus.Up && nic.NetworkInterfaceType != System.Net.NetworkInformation.NetworkInterfaceType.Loopback);
            return firstNic?.GetPhysicalAddress().ToString() ?? "00-00-00-00-00-00";
        }
        catch
        {
            return "00-00-00-00-00-00";
        }
    }

    public async Task<ClientSystemInfoDto> GetSystemInfoAsync()
    {
        var memoryStatus = new MemoryStatusEx
        {
            Length = (uint)Marshal.SizeOf<MemoryStatusEx>()
        };
        var hasMemoryStatus = GlobalMemoryStatusEx(ref memoryStatus);
        var totalMemory = hasMemoryStatus ? (long)memoryStatus.TotalPhysical : 0;
        var availableMemory = hasMemoryStatus ? (long)memoryStatus.AvailablePhysical : 0;
        var usedMemory = Math.Max(0, totalMemory - availableMemory);

        var processes = Process.GetProcesses();
        var processCount = processes.Length;
        foreach (var process in processes)
            process.Dispose();

        var diskDrives = DriveInfo.GetDrives()
            .Where(drive => drive.IsReady && drive.DriveType == DriveType.Fixed)
            .Select(drive =>
            {
                var totalSize = drive.TotalSize;
                var freeSpace = drive.AvailableFreeSpace;
                var usedPercentage = totalSize > 0
                    ? Math.Round((double)(totalSize - freeSpace) / totalSize * 100, 1)
                    : 0;

                return new ClientDiskInfoDto
                {
                    Name = drive.Name,
                    DriveType = drive.DriveType.ToString(),
                    TotalSize = totalSize,
                    FreeSpace = freeSpace,
                    PercentageUsed = usedPercentage
                };
            })
            .ToList();

        var networkAdapters = NetworkInterface.GetAllNetworkInterfaces()
            .Where(adapter => adapter.NetworkInterfaceType != NetworkInterfaceType.Loopback)
            .Select(adapter => new ClientNetworkAdapterInfoDto
            {
                Name = adapter.Name,
                Status = adapter.OperationalStatus.ToString(),
                IpAddress = string.Join(", ", adapter.GetIPProperties().UnicastAddresses
                    .Select(address => address.Address.ToString())),
                MacAddress = adapter.GetPhysicalAddress().ToString()
            })
            .ToList();

        var installDateValue = Registry.GetValue(
            @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion",
            "InstallDate",
            null);
        var installDate = TryFormatInstallDate(installDateValue);

        return new ClientSystemInfoDto
        {
            Hardware = new ClientHardwareInfoDto
            {
                ComputerName = Environment.MachineName,
                Manufacturer = ReadRegistryString(@"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\BIOS", "SystemManufacturer"),
                Model = ReadRegistryString(@"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\BIOS", "SystemProductName"),
                Processor = ReadRegistryString(@"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\CentralProcessor\0", "ProcessorNameString"),
                BiosVersion = ReadRegistryString(@"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\BIOS", "BIOSVersion")
            },
            OperatingSystem = new ClientOperatingSystemInfoDto
            {
                Name = RuntimeInformation.OSDescription,
                Version = Environment.OSVersion.Version.ToString(),
                Architecture = RuntimeInformation.OSArchitecture.ToString(),
                InstallDate = installDate,
                Uptime = FormatUptime(TimeSpan.FromMilliseconds(Environment.TickCount64))
            },
            Processor = new ClientProcessorInfoDto
            {
                UsagePercentage = await GetCpuUsagePercentageAsync()
            },
            Memory = new ClientMemoryInfoDto
            {
                Total = totalMemory,
                Available = availableMemory,
                Used = usedMemory,
                PercentageUsed = totalMemory > 0
                    ? Math.Round((double)usedMemory / totalMemory * 100, 1)
                    : 0
            },
            DiskDrives = diskDrives,
            NetworkAdapters = networkAdapters,
            Processes = new ClientProcessInfoDto
            {
                Total = processCount,
                ClientAgentState = "Running"
            },
            LastUpdated = DateTime.UtcNow
        };
    }

    private static string ReadRegistryString(string keyPath, string valueName)
    {
        try
        {
            var value = Registry.GetValue(keyPath, valueName, null);
            return value switch
            {
                string text => text,
                string[] values => string.Join(", ", values),
                _ => string.Empty
            };
        }
        catch
        {
            return string.Empty;
        }
    }

    private static string TryFormatInstallDate(object? value)
    {
        try
        {
            var unixSeconds = Convert.ToInt64(value, System.Globalization.CultureInfo.InvariantCulture);
            return DateTimeOffset.FromUnixTimeSeconds(unixSeconds).LocalDateTime.ToString("yyyy-MM-dd");
        }
        catch
        {
            return string.Empty;
        }
    }

    private static string FormatUptime(TimeSpan uptime)
    {
        return $"{(int)uptime.TotalDays}d {uptime.Hours:D2}h {uptime.Minutes:D2}m";
    }

    private static async Task<double> GetCpuUsagePercentageAsync()
    {
        if (!GetSystemTimes(out var idleStart, out var kernelStart, out var userStart))
            return 0;

        await Task.Delay(250);

        if (!GetSystemTimes(out var idleEnd, out var kernelEnd, out var userEnd))
            return 0;

        var idleDelta = idleEnd.ToUInt64() - idleStart.ToUInt64();
        var totalDelta = kernelEnd.ToUInt64() - kernelStart.ToUInt64()
            + userEnd.ToUInt64() - userStart.ToUInt64();
        if (totalDelta == 0)
            return 0;

        var busyDelta = totalDelta > idleDelta ? totalDelta - idleDelta : 0;
        return Math.Round((double)busyDelta / totalDelta * 100, 1);
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx buffer);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetSystemTimes(out NativeFileTime idleTime, out NativeFileTime kernelTime, out NativeFileTime userTime);

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatusEx
    {
        public uint Length;
        public uint MemoryLoad;
        public ulong TotalPhysical;
        public ulong AvailablePhysical;
        public ulong TotalPageFile;
        public ulong AvailablePageFile;
        public ulong TotalVirtual;
        public ulong AvailableVirtual;
        public ulong AvailableExtendedVirtual;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeFileTime
    {
        public uint Low;
        public uint High;

        public readonly ulong ToUInt64() => ((ulong)High << 32) | Low;
    }

    public Task ExitApplication()
    {
        System.Windows.Application.Current.Shutdown();
        return Task.CompletedTask;
    }

    public Task RestartComputer()
    {
        try
        {
            var psi = new ProcessStartInfo("shutdown", "/r /f /t 0")
            {
                CreateNoWindow = true,
                UseShellExecute = false
            };
            Process.Start(psi);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Failed to restart computer: {ex.Message}");
        }
        return Task.CompletedTask;
    }

    public Task RestartApplication()
    {
        return RestartComputer();
    }

    public Task ShutdownComputer()
    {
        try
        {
            var psi = new ProcessStartInfo("shutdown", "/s /f /t 0")
            {
                CreateNoWindow = true,
                UseShellExecute = false
            };
            Process.Start(psi);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Failed to shutdown computer: {ex.Message}");
        }
        return Task.CompletedTask;
    }

    public Task LockWorkstation()
    {
        try
        {
            // Kill explorer.exe to restrict desktop access while locked
            var processes = Process.GetProcessesByName("explorer");
            foreach (var process in processes)
            {
                process.Kill();
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Failed to kill explorer: {ex.Message}");
        }
        return Task.CompletedTask;
    }

    public Task UnlockWorkstation()
    {
        try
        {
            // Start explorer.exe if it's not running (to restore desktop access)
            var processes = Process.GetProcessesByName("explorer");
            if (processes.Length == 0)
            {
                Process.Start("explorer.exe");
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Failed to start explorer: {ex.Message}");
        }
        return Task.CompletedTask;
    }

    public Task DisableTaskManager()
    {
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Policies\System");
            if (key != null)
            {
                key.SetValue("DisableTaskMgr", 1, Microsoft.Win32.RegistryValueKind.DWord);
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Failed to disable task manager: {ex.Message}");
        }
        return Task.CompletedTask;
    }

    public Task EnableTaskManager()
    {
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Policies\System", true);
            if (key != null)
            {
                key.DeleteValue("DisableTaskMgr", false);
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Failed to enable task manager: {ex.Message}");
        }
        return Task.CompletedTask;
    }

    [DllImport("user32.dll")]
    private static extern bool LockWorkStation();
}
