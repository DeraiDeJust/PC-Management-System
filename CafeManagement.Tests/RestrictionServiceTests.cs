using CafeManagement.Application.DTOs;
using CafeManagement.Client.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Win32;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using Xunit;

namespace CafeManagement.Tests;

public class RestrictionServiceTests
{
    [Fact]
    public async Task ApplyPolicyAsync_BlocksAndUnblocksFacebookComSuccessfully()
    {
        var config = new ConfigurationBuilder().Build();
        var logger = NullLogger<RestrictionService>.Instance;
        var service = new RestrictionService(logger, config);

        var policy = new RestrictionPolicySnapshotDto
        {
            Version = 100,
            BlockedWebsites = new List<string> { "facebook.com" },
            BlockedApplications = new List<string>(),
            AllowedWebsites = new List<string> { "localhost", "127.0.0.1" },
            GeneratedAt = DateTime.UtcNow
        };

        // 1. Apply policy blocking facebook.com
        var blockReport = await service.ApplyPolicyAsync(policy, 1);
        Assert.True(blockReport.IsSuccess);
        Assert.Equal(1, blockReport.AppliedWebsitesCount);

        // Verify hosts file
        var hostsPath = @"C:\Windows\System32\drivers\etc\hosts";
        var hostsContent = await File.ReadAllTextAsync(hostsPath);
        Assert.Contains("# BEGIN CAFE MANAGEMENT RESTRICTIONS", hostsContent);
        Assert.Contains("127.0.0.1 facebook.com", hostsContent);
        Assert.Contains("127.0.0.1 www.facebook.com", hostsContent);

        // Verify registry (HKLM or HKCU)
        using var edgeKey = Registry.LocalMachine.OpenSubKey(@"Software\Policies\Microsoft\Edge\URLBlocklist");
        Assert.NotNull(edgeKey);
        var edgeValues = edgeKey.GetValueNames().Select(n => edgeKey.GetValue(n)?.ToString()).ToList();
        Assert.Contains("facebook.com", edgeValues);

        using var chromeKey = Registry.LocalMachine.OpenSubKey(@"Software\Policies\Google\Chrome\URLBlocklist");
        Assert.NotNull(chromeKey);
        var chromeValues = chromeKey.GetValueNames().Select(n => chromeKey.GetValue(n)?.ToString()).ToList();
        Assert.Contains("facebook.com", chromeValues);

        // 2. Unblock / Rollback (empty blocked websites)
        var emptyPolicy = new RestrictionPolicySnapshotDto
        {
            Version = 101,
            BlockedWebsites = new List<string>(),
            BlockedApplications = new List<string>(),
            AllowedWebsites = new List<string> { "localhost", "127.0.0.1" },
            GeneratedAt = DateTime.UtcNow
        };

        var unblockReport = await service.ApplyPolicyAsync(emptyPolicy, 1);
        Assert.True(unblockReport.IsSuccess);
        Assert.Equal(0, unblockReport.AppliedWebsitesCount);

        // Verify hosts file has no restriction markers
        var cleanedHostsContent = await File.ReadAllTextAsync(hostsPath);
        Assert.DoesNotContain("# BEGIN CAFE MANAGEMENT RESTRICTIONS", cleanedHostsContent);
        Assert.DoesNotContain("facebook.com", cleanedHostsContent);

        // Verify registry URLBlocklist subkey is removed
        using var edgeCleanKey = Registry.LocalMachine.OpenSubKey(@"Software\Policies\Microsoft\Edge\URLBlocklist");
        Assert.Null(edgeCleanKey);

        using var chromeCleanKey = Registry.LocalMachine.OpenSubKey(@"Software\Policies\Google\Chrome\URLBlocklist");
        Assert.Null(chromeCleanKey);
    }

    [Fact]
    public async Task ApplyPolicyAsync_WhenBlocked_ResolvesDnsToLoopback()
    {
        var config = new ConfigurationBuilder().Build();
        var logger = NullLogger<RestrictionService>.Instance;
        var service = new RestrictionService(logger, config);

        var policy = new RestrictionPolicySnapshotDto
        {
            Version = 200,
            BlockedWebsites = new List<string> { "facebook.com" },
            BlockedApplications = new List<string>(),
            AllowedWebsites = new List<string> { "localhost", "127.0.0.1" },
            GeneratedAt = DateTime.UtcNow
        };

        try
        {
            // Apply blocking
            await service.ApplyPolicyAsync(policy, 1);

            // Test DNS resolution via Windows system resolver
            var addresses = await Dns.GetHostAddressesAsync("facebook.com");
            Assert.NotEmpty(addresses);
            Assert.Contains(addresses, ip => ip.ToString() == "127.0.0.1" || ip.ToString() == "::1");

            // Test connection attempt - must fail/refuse because 127.0.0.1 is not Facebook
            using var client = new TcpClient();
            var connectTask = client.ConnectAsync("facebook.com", 80);
            var completedTask = await Task.WhenAny(connectTask, Task.Delay(2000));
            Assert.True(connectTask.IsFaulted || !client.Connected);
        }
        finally
        {
            // Rollback after test
            var rollbackPolicy = new RestrictionPolicySnapshotDto
            {
                Version = 201,
                BlockedWebsites = new List<string>(),
                BlockedApplications = new List<string>(),
                AllowedWebsites = new List<string> { "localhost", "127.0.0.1" },
                GeneratedAt = DateTime.UtcNow
            };
            await service.ApplyPolicyAsync(rollbackPolicy, 1);
        }
    }

    [Fact]
    public async Task ApplyPolicyAsync_WhenApplicationBlocked_TerminatesProcessMatchingHash()
    {
        var config = new ConfigurationBuilder().Build();
        var logger = NullLogger<RestrictionService>.Instance;
        using var service = new RestrictionService(logger, config);

        var testExe = Path.Combine(Environment.SystemDirectory, "notepad.exe");
        if (!File.Exists(testExe))
        {
            testExe = Path.Combine(Environment.SystemDirectory, "calc.exe");
        }

        using var sha256 = System.Security.Cryptography.SHA256.Create();
        using var stream = File.OpenRead(testExe);
        var exeHash = Convert.ToHexString(sha256.ComputeHash(stream));

        var process = Process.Start(testExe);
        Assert.NotNull(process);

        try
        {
            var policy = new RestrictionPolicySnapshotDto
            {
                Version = 300,
                BlockedWebsites = new List<string>(),
                BlockedApplications = new List<string> { exeHash },
                AllowedWebsites = new List<string> { "localhost", "127.0.0.1" },
                GeneratedAt = DateTime.UtcNow
            };

            var report = await service.ApplyPolicyAsync(policy, 1);
            Assert.True(report.IsSuccess);
            Assert.Equal(1, report.AppliedAppsCount);

            var exited = process.WaitForExit(8000);
            Assert.True(exited, "Prohibited process should be terminated by restriction watchdog");
        }
        finally
        {
            if (!process.HasExited)
            {
                try { process.Kill(); } catch { }
            }
            process.Dispose();

            var emptyPolicy = new RestrictionPolicySnapshotDto
            {
                Version = 301,
                BlockedWebsites = new List<string>(),
                BlockedApplications = new List<string>(),
                AllowedWebsites = new List<string> { "localhost", "127.0.0.1" },
                GeneratedAt = DateTime.UtcNow
            };
            await service.ApplyPolicyAsync(emptyPolicy, 1);
        }
    }

    [Fact]
    public async Task ApplyPolicyAsync_WhenApplicationBlockedByName_TerminatesProcessMatchingExeName()
    {
        var config = new ConfigurationBuilder().Build();
        var logger = NullLogger<RestrictionService>.Instance;
        using var service = new RestrictionService(logger, config);

        var testExe = Path.Combine(Environment.SystemDirectory, "notepad.exe");
        if (!File.Exists(testExe))
        {
            testExe = Path.Combine(Environment.SystemDirectory, "calc.exe");
        }

        var process = Process.Start(testExe);
        Assert.NotNull(process);

        try
        {
            var policy = new RestrictionPolicySnapshotDto
            {
                Version = 400,
                BlockedWebsites = new List<string>(),
                BlockedApplications = new List<string> { "notepad.exe" },
                AllowedWebsites = new List<string> { "localhost", "127.0.0.1" },
                GeneratedAt = DateTime.UtcNow
            };

            var report = await service.ApplyPolicyAsync(policy, 1);
            Assert.True(report.IsSuccess);
            Assert.Equal(1, report.AppliedAppsCount);

            var exited = process.WaitForExit(4000);
            Assert.True(exited, "Process blocked by executable name should be terminated by restriction watchdog");
        }
        finally
        {
            if (!process.HasExited)
            {
                try { process.Kill(); } catch { }
            }
            process.Dispose();

            var emptyPolicy = new RestrictionPolicySnapshotDto
            {
                Version = 401,
                BlockedWebsites = new List<string>(),
                BlockedApplications = new List<string>(),
                AllowedWebsites = new List<string> { "localhost", "127.0.0.1" },
                GeneratedAt = DateTime.UtcNow
            };
            await service.ApplyPolicyAsync(emptyPolicy, 1);
        }
    }
}
