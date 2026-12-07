using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using CafeManagement.Application.DTOs;
using CafeManagement.Client.Services.Interfaces;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Win32;

namespace CafeManagement.Client.Services;

public sealed class RestrictionService : IRestrictionService, IDisposable
{
    private readonly ILogger<RestrictionService> _logger;
    private readonly IConfiguration _configuration;
    private readonly string _cacheFilePath;

    private readonly HashSet<string> _activeBlockedHashes = new(StringComparer.OrdinalIgnoreCase);
    private readonly System.Timers.Timer _processWatchdogTimer;
    private readonly object _watchdogLock = new();
    private bool _isCheckingProcesses = false;
    private static readonly ConcurrentDictionary<string, (DateTime LastWriteUtc, string Hash)> _hashCache = new(StringComparer.OrdinalIgnoreCase);

    private const string HostsBeginMarker = "# BEGIN CAFE MANAGEMENT RESTRICTIONS";
    private const string HostsEndMarker = "# END CAFE MANAGEMENT RESTRICTIONS";
    private const string HostsFilePath = @"C:\Windows\System32\drivers\etc\hosts";

    private static readonly string[] BrowserPolicyPaths =
    {
        @"Software\Policies\Microsoft\Edge",
        @"Software\Policies\Google\Chrome"
    };

    public RestrictionService(
        ILogger<RestrictionService> logger,
        IConfiguration configuration)
    {
        _logger = logger;
        _configuration = configuration;

        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var appFolder = Path.Combine(localAppData, "CafeManagement");
        Directory.CreateDirectory(appFolder);
        _cacheFilePath = Path.Combine(appFolder, "restrictions-cache.json");

        _processWatchdogTimer = new System.Timers.Timer(2000)
        {
            AutoReset = true
        };
        _processWatchdogTimer.Elapsed += (s, e) => OnWatchdogTimerElapsed();
    }

    public async Task InitializeAsync()
    {
        try
        {
            if (File.Exists(_cacheFilePath))
            {
                var json = await File.ReadAllTextAsync(_cacheFilePath);
                var cachedPolicy = JsonSerializer.Deserialize<RestrictionPolicySnapshotDto>(json);
                if (cachedPolicy != null)
                {
                    _logger.LogInformation("Applying cached restriction policy v{Version} on startup...", cachedPolicy.Version);
                    await ApplyPolicyAsync(cachedPolicy, 0);
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to apply cached restriction policy on startup");
        }
    }

    public async Task<RestrictionStatusReportDto> ApplyPolicyAsync(RestrictionPolicySnapshotDto policy, int clientId)
    {
        var windowsEdition = GetWindowsEdition();
        var isWindowsHome = windowsEdition.Contains("Home", StringComparison.OrdinalIgnoreCase) ||
                            windowsEdition.Contains("Core", StringComparison.OrdinalIgnoreCase);

        var report = new RestrictionStatusReportDto
        {
            ClientId = clientId,
            PolicyVersion = policy.Version,
            AppliedWebsitesCount = policy.BlockedWebsites.Count,
            AppliedAppsCount = policy.BlockedApplications.Count,
            WindowsEdition = windowsEdition,
            AppliedAt = DateTime.UtcNow
        };

        try
        {
            // 1. Enforce browser policies (HKLM + HKCU)
            var allowlist = BuildEffectiveAllowlist(policy.AllowedWebsites);
            var browserSuccess = ApplyBrowserPolicies(policy.BlockedWebsites, allowlist);

            // 2. Enforce system-wide DNS / hosts file block (works for all browsers and apps)
            var hostsSuccess = ApplyHostsFileRestrictions(policy.BlockedWebsites);

            if (browserSuccess || hostsSuccess)
            {
                report.BrowserEnforcement = policy.BlockedWebsites.Count > 0
                    ? $"Aktif ({policy.BlockedWebsites.Count} website diblokir via HKLM/HKCU & Hosts)"
                    : "Aktif (Semua situs diizinkan)";
            }
            else
            {
                report.BrowserEnforcement = "Sebagian / Gagal menerapkan pemblokiran website";
            }

            // 3. Evaluate & apply application enforcement
            lock (_watchdogLock)
            {
                _activeBlockedHashes.Clear();
                foreach (var h in policy.BlockedApplications)
                {
                    if (!string.IsNullOrWhiteSpace(h))
                        _activeBlockedHashes.Add(h.Trim());
                }

                if (_activeBlockedHashes.Count > 0)
                {
                    _processWatchdogTimer.Start();
                }
                else
                {
                    _processWatchdogTimer.Stop();
                }
            }

            if (isWindowsHome)
            {
                if (policy.BlockedApplications.Count > 0)
                {
                    CheckAndTerminateProhibitedProcesses(policy.BlockedApplications);
                    report.AppEnforcement = $"Watchdog proses aktif ({policy.BlockedApplications.Count} hash); WDAC/AppLocker tidak didukung di Windows Home";
                }
                else
                {
                    report.AppEnforcement = "Tidak didukung pada Windows Home (AppLocker/WDAC butuh Windows Pro/Enterprise)";
                }
            }
            else
            {
                if (policy.BlockedApplications.Count > 0)
                {
                    CheckAndTerminateProhibitedProcesses(policy.BlockedApplications);
                    report.AppEnforcement = $"Didukung pada {windowsEdition} (Watchdog & AppLocker kompatibel)";
                }
                else
                {
                    report.AppEnforcement = $"Didukung pada {windowsEdition}";
                }
            }

            // 4. Cache policy locally for offline reboot persistence
            await SavePolicyCacheAsync(policy);

            report.IsSuccess = true;
            report.Message = $"Kebijakan v{policy.Version} berhasil diterapkan.";
            _logger.LogInformation("Restriction policy v{Version} successfully applied for client {ClientId}", policy.Version, clientId);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to apply restriction policy v{Version}", policy.Version);
            report.IsSuccess = false;
            report.Message = $"Gagal menerapkan kebijakan: {ex.Message}";
        }

        return report;
    }

    private bool ApplyBrowserPolicies(List<string> blockedWebsites, List<string> allowlist)
    {
        bool anySucceeded = false;

        // Build expanded patterns for Chrome/Edge (apex, wildcards, protocols)
        var expandedBlocklist = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in blockedWebsites)
        {
            var site = raw.Trim();
            if (string.IsNullOrEmpty(site)) continue;

            if (site.StartsWith("*."))
            {
                var apex = site[2..];
                expandedBlocklist.Add(site);
                expandedBlocklist.Add(apex);
                expandedBlocklist.Add($"*://*.{apex}/*");
                expandedBlocklist.Add($"*://{apex}/*");
            }
            else
            {
                expandedBlocklist.Add(site);
                expandedBlocklist.Add($"*.{site}");
                expandedBlocklist.Add($"*://*.{site}/*");
                expandedBlocklist.Add($"*://{site}/*");
            }
        }

        var blocklistArray = expandedBlocklist.ToList();

        // Write to BOTH HKLM and HKCU so that policies work for standalone and domain PCs
        var hives = new[] { Registry.LocalMachine, Registry.CurrentUser };

        foreach (var hive in hives)
        {
            foreach (var basePath in BrowserPolicyPaths)
            {
                try
                {
                    using var rootKey = hive.CreateSubKey(basePath, true);
                    if (rootKey == null) continue;

                    // URLBlocklist
                    try { rootKey.DeleteSubKeyTree("URLBlocklist", false); } catch { }
                    if (blocklistArray.Count > 0)
                    {
                        using var blockKey = rootKey.CreateSubKey("URLBlocklist", true);
                        if (blockKey != null)
                        {
                            for (int i = 0; i < blocklistArray.Count; i++)
                            {
                                blockKey.SetValue((i + 1).ToString(), blocklistArray[i], RegistryValueKind.String);
                            }
                        }
                    }

                    // URLAllowlist
                    try { rootKey.DeleteSubKeyTree("URLAllowlist", false); } catch { }
                    if (allowlist.Count > 0)
                    {
                        using var allowKey = rootKey.CreateSubKey("URLAllowlist", true);
                        if (allowKey != null)
                        {
                            for (int i = 0; i < allowlist.Count; i++)
                            {
                                allowKey.SetValue((i + 1).ToString(), allowlist[i], RegistryValueKind.String);
                            }
                        }
                    }

                    anySucceeded = true;
                }
                catch (Exception ex)
                {
                    _logger.LogDebug(ex, "Failed to write registry policy at {Hive}\\{Path}", hive.Name, basePath);
                }
            }
        }

        return anySucceeded;
    }

    private bool ApplyHostsFileRestrictions(List<string> blockedWebsites)
    {
        try
        {
            if (!File.Exists(HostsFilePath)) return false;

            var lines = File.ReadAllLines(HostsFilePath).ToList();

            // Find and remove existing managed block
            var startIndex = lines.FindIndex(l => l.Trim().Equals(HostsBeginMarker, StringComparison.OrdinalIgnoreCase));
            var endIndex = lines.FindIndex(l => l.Trim().Equals(HostsEndMarker, StringComparison.OrdinalIgnoreCase));

            if (startIndex >= 0 && endIndex >= startIndex)
            {
                lines.RemoveRange(startIndex, (endIndex - startIndex) + 1);
            }

            // Clean trailing whitespace
            while (lines.Count > 0 && string.IsNullOrWhiteSpace(lines[^1]))
            {
                lines.RemoveAt(lines.Count - 1);
            }

            // Insert new managed block if rules exist
            if (blockedWebsites != null && blockedWebsites.Count > 0)
            {
                lines.Add(string.Empty);
                lines.Add(HostsBeginMarker);

                var domains = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var site in blockedWebsites)
                {
                    var domain = site.Trim();
                    if (domain.StartsWith("*.")) domain = domain[2..];
                    if (string.IsNullOrWhiteSpace(domain) ||
                        domain.Equals("localhost", StringComparison.OrdinalIgnoreCase) ||
                        domain.Equals("127.0.0.1", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    domains.Add(domain);
                    if (!domain.StartsWith("www.", StringComparison.OrdinalIgnoreCase))
                    {
                        domains.Add("www." + domain);
                    }
                }

                foreach (var domain in domains)
                {
                    lines.Add($"127.0.0.1 {domain}");
                    lines.Add($"::1 {domain}");
                }

                lines.Add(HostsEndMarker);
            }

            File.WriteAllLines(HostsFilePath, lines);
            FlushDnsCache();
            _logger.LogInformation("Updated Windows hosts file with {Count} blocked domains", blockedWebsites?.Count ?? 0);
            return true;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to update Windows hosts file");
            return false;
        }
    }

    private void FlushDnsCache()
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo
            {
                FileName = "ipconfig",
                Arguments = "/flushdns",
                CreateNoWindow = true,
                UseShellExecute = false
            });
            process?.WaitForExit(3000);
        }
        catch
        {
            // Ignore DNS flush errors
        }
    }

    private List<string> BuildEffectiveAllowlist(List<string> policyAllowlist)
    {
        var list = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "localhost",
            "127.0.0.1",
            "[*.]localhost"
        };

        var serverUrl = _configuration["ServerSettings:BaseUrl"] ?? "http://localhost:5000";
        if (Uri.TryCreate(serverUrl, UriKind.Absolute, out var uri))
        {
            if (!string.IsNullOrEmpty(uri.Host))
            {
                list.Add(uri.Host);
                list.Add($"*://{uri.Host}:*");
            }
        }

        if (policyAllowlist != null)
        {
            foreach (var item in policyAllowlist)
            {
                if (!string.IsNullOrWhiteSpace(item))
                {
                    list.Add(item.Trim());
                }
            }
        }

        return list.ToList();
    }

    private void OnWatchdogTimerElapsed()
    {
        if (_isCheckingProcesses) return;
        List<string> hashes;
        lock (_watchdogLock)
        {
            if (_activeBlockedHashes.Count == 0)
            {
                _processWatchdogTimer.Stop();
                return;
            }
            hashes = _activeBlockedHashes.ToList();
        }

        try
        {
            _isCheckingProcesses = true;
            CheckAndTerminateProhibitedProcesses(hashes);
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Watchdog timer check error");
        }
        finally
        {
            _isCheckingProcesses = false;
        }
    }

    private void CheckAndTerminateProhibitedProcesses(List<string> blockedApplications)
    {
        if (blockedApplications == null || blockedApplications.Count == 0) return;

        var blockedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var blockedHashes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var item in blockedApplications)
        {
            if (string.IsNullOrWhiteSpace(item)) continue;
            var trimmed = item.Trim();
            if (trimmed.Length == 64 && trimmed.All(Uri.IsHexDigit))
            {
                blockedHashes.Add(trimmed);
            }
            else
            {
                var name = trimmed.ToLowerInvariant();
                blockedNames.Add(name);
                if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                {
                    blockedNames.Add(name[..^4]);
                }
                else
                {
                    blockedNames.Add(name + ".exe");
                }
            }
        }

        try
        {
            var currentPid = Environment.ProcessId;
            var processes = Process.GetProcesses();

            foreach (var process in processes)
            {
                try
                {
                    if (process.Id == currentPid || process.Id <= 4) continue;

                    string? mainModuleFileName = null;
                    try
                    {
                        mainModuleFileName = process.MainModule?.FileName;
                    }
                    catch
                    {
                        // Some elevated or system processes throw on MainModule, but ProcessName is available
                    }

                    var processName = process.ProcessName.ToLowerInvariant();
                    var fileName = !string.IsNullOrEmpty(mainModuleFileName)
                        ? Path.GetFileName(mainModuleFileName).ToLowerInvariant()
                        : processName + ".exe";

                    if (fileName is "explorer.exe" or "svchost.exe" or "cafemanagement.client.exe" or "cafemanagement.server.exe" or "pms.exe" or "pms.watchdog.exe" or "cafemanagement.watchdog.exe") continue;

                    bool shouldKill = false;
                    string matchedReason = "";

                    // 1. Check match by executable name or process name
                    if (blockedNames.Contains(fileName) || blockedNames.Contains(processName))
                    {
                        shouldKill = true;
                        matchedReason = $"nama executable '{fileName}'";
                    }
                    // 2. Check match by SHA-256 hash
                    else if (blockedHashes.Count > 0 && !string.IsNullOrEmpty(mainModuleFileName) && File.Exists(mainModuleFileName))
                    {
                        var hash = GetOrComputeSha256(mainModuleFileName);
                        if (hash != null && blockedHashes.Contains(hash))
                        {
                            shouldKill = true;
                            matchedReason = $"SHA-256 hash '{hash}'";
                        }
                    }

                    if (shouldKill)
                    {
                        _logger.LogWarning("Terminating prohibited process {Name} (PID {Pid}) matching {Reason}",
                            fileName, process.Id, matchedReason);
                        process.Kill();
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogDebug("Could not evaluate process {Pid}: {Message}", process.Id, ex.Message);
                }
                finally
                {
                    process.Dispose();
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error while checking running processes against restriction policy");
        }
    }

    private static string? GetOrComputeSha256(string filePath)
    {
        try
        {
            var fileInfo = new FileInfo(filePath);
            if (!fileInfo.Exists) return null;

            if (_hashCache.TryGetValue(filePath, out var cached) && cached.LastWriteUtc == fileInfo.LastWriteTimeUtc)
            {
                return cached.Hash;
            }

            var hash = ComputeSha256(filePath);
            _hashCache[filePath] = (fileInfo.LastWriteTimeUtc, hash);
            return hash;
        }
        catch
        {
            return null;
        }
    }

    private static string ComputeSha256(string filePath)
    {
        using var sha256 = SHA256.Create();
        using var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        var bytes = sha256.ComputeHash(stream);
        return Convert.ToHexString(bytes);
    }

    private static string GetWindowsEdition()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
            if (key != null)
            {
                var productName = key.GetValue("ProductName")?.ToString() ?? "";
                var displayVersion = key.GetValue("DisplayVersion")?.ToString() ?? "";
                var result = $"{productName} {displayVersion}".Trim();
                if (!string.IsNullOrEmpty(result)) return result;
            }
        }
        catch
        {
            // Ignore registry read errors
        }

        return Environment.OSVersion.ToString();
    }

    private async Task SavePolicyCacheAsync(RestrictionPolicySnapshotDto policy)
    {
        try
        {
            var json = JsonSerializer.Serialize(policy, new JsonSerializerOptions { WriteIndented = true });
            await File.WriteAllTextAsync(_cacheFilePath, json);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to save local restriction policy cache");
        }
    }

    public void Dispose()
    {
        try
        {
            _processWatchdogTimer?.Stop();
            _processWatchdogTimer?.Dispose();
        }
        catch { }
    }
}
