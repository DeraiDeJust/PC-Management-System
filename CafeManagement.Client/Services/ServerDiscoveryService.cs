using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using CafeManagement.Client.Services.Interfaces;

namespace CafeManagement.Client.Services;

public class ServerDiscoveryService : IServerDiscoveryService
{
    private readonly ILogger<ServerDiscoveryService> _logger;
    private readonly HttpClient _httpClient;
    private const int DEFAULT_DISCOVERY_PORT = 5002;
    private const int DEFAULT_HTTP_PORT = 5000;

    public ServerDiscoveryService(ILogger<ServerDiscoveryService> logger)
    {
        _logger = logger;
        _httpClient = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };
    }

    public async Task<string?> DiscoverServerAsync(string? currentUrl = null, CancellationToken cancellationToken = default)
    {
        int targetPort = DEFAULT_HTTP_PORT;
        if (!string.IsNullOrWhiteSpace(currentUrl) && Uri.TryCreate(currentUrl, UriKind.Absolute, out var uri))
        {
            if (uri.Port > 0)
            {
                targetPort = uri.Port;
            }
        }

        // =====================================================================
        // STEP 1: Fast Probe Current Configured URL
        // =====================================================================
        if (!string.IsNullOrWhiteSpace(currentUrl) &&
            !currentUrl.Contains("localhost", StringComparison.OrdinalIgnoreCase) &&
            !currentUrl.Contains("127.0.0.1"))
        {
            var cleanCurrent = currentUrl.TrimEnd('/');
            _logger.LogInformation($"[Discovery] Step 1: Probing current configured server URL: {cleanCurrent}");
            if (await ProbeEndpointAsync(cleanCurrent, cancellationToken, timeoutMs: 900))
            {
                _logger.LogInformation($"[Discovery] Server verified at current configured URL: {cleanCurrent}");
                return cleanCurrent;
            }
        }

        // =====================================================================
        // STEP 2: Fast Probe Localhost (if client happens to run on server machine)
        // =====================================================================
        if (currentUrl == null || currentUrl.Contains("localhost", StringComparison.OrdinalIgnoreCase) || currentUrl.Contains("127.0.0.1"))
        {
            if (await ProbeEndpointAsync($"http://127.0.0.1:{targetPort}", cancellationToken, timeoutMs: 400))
            {
                _logger.LogInformation($"[Discovery] Server found on localhost: http://127.0.0.1:{targetPort}");
                return $"http://127.0.0.1:{targetPort}";
            }
        }

        if (cancellationToken.IsCancellationRequested)
            return null;

        // =====================================================================
        // STEP 3: High-Speed UDP Broadcast Discovery (Standard LAN Protocol)
        // Finds the server across any subnet (/24, /16, /8) in 10-50 milliseconds!
        // =====================================================================
        _logger.LogInformation($"[Discovery] Step 2: Probing network via UDP Broadcast (port {DEFAULT_DISCOVERY_PORT})...");
        var udpDiscoveredUrl = await ProbeViaUdpBroadcastAsync(targetPort, cancellationToken);
        if (!string.IsNullOrEmpty(udpDiscoveredUrl))
        {
            _logger.LogInformation($"[Discovery] Server successfully discovered via UDP Broadcast: {udpDiscoveredUrl}");
            return udpDiscoveredUrl;
        }

        if (cancellationToken.IsCancellationRequested)
            return null;

        // =====================================================================
        // STEP 4: Smart LAN HTTP Subnet Scan Fallback
        // (Used if router has AP isolation or blocks UDP broadcasts)
        // =====================================================================
        var candidateIps = GetSmartCandidateIps();
        if (candidateIps.Count == 0)
        {
            _logger.LogWarning("[Discovery] No active physical IPv4 network interfaces found for LAN scan.");
            return null;
        }

        _logger.LogInformation($"[Discovery] Step 3: UDP was unacknowledged. Running smart fallback scan on {candidateIps.Count} prioritized LAN IPs...");

        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        string? foundServerUrl = null;

        var parallelOptions = new ParallelOptions
        {
            MaxDegreeOfParallelism = 50,
            CancellationToken = linkedCts.Token
        };

        try
        {
            await Parallel.ForEachAsync(candidateIps, parallelOptions, async (ip, ct) =>
            {
                if (foundServerUrl != null || ct.IsCancellationRequested) return;

                var candidateUrl = $"http://{ip}:{targetPort}";
                if (await ProbeEndpointAsync(candidateUrl, ct, timeoutMs: 650))
                {
                    foundServerUrl = candidateUrl;
                    _logger.LogInformation($"[Discovery] Server successfully found via LAN scan at: {candidateUrl}");
                    try { linkedCts.Cancel(); } catch { }
                }
            });
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "[Discovery] Exception during fallback LAN subnet scan");
        }

        return foundServerUrl;
    }

    private async Task<string?> ProbeViaUdpBroadcastAsync(int defaultHttpPort, CancellationToken ct)
    {
        try
        {
            using var udpClient = new UdpClient();
            udpClient.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            udpClient.Client.Bind(new IPEndPoint(IPAddress.Any, 0)); // Ephemeral port
            udpClient.EnableBroadcast = true;

            var probeMessage = Encoding.UTF8.GetBytes("DISCOVER_PMS_SERVER");

            // Send to global broadcast 255.255.255.255
            var broadcastTargets = GetUdpBroadcastTargets(DEFAULT_DISCOVERY_PORT);
            foreach (var target in broadcastTargets)
            {
                try
                {
                    await udpClient.SendAsync(probeMessage, probeMessage.Length, target);
                }
                catch { }
            }

            // Wait up to 1500ms for response from server
            using var udpTimeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            udpTimeoutCts.CancelAfter(TimeSpan.FromMilliseconds(1500));

            while (!udpTimeoutCts.IsCancellationRequested)
            {
                try
                {
                    var receiveResult = await udpClient.ReceiveAsync(udpTimeoutCts.Token);
                    var response = Encoding.UTF8.GetString(receiveResult.Buffer);

                    // Expected response: "PMS_SERVER|<httpPort>|<machineName>" or "PMS_BEACON|<httpPort>|<machineName>"
                    if (response.StartsWith("PMS_SERVER", StringComparison.OrdinalIgnoreCase) ||
                        response.StartsWith("PMS_BEACON", StringComparison.OrdinalIgnoreCase))
                    {
                        var parts = response.Split('|');
                        int serverHttpPort = defaultHttpPort;
                        if (parts.Length > 1 && int.TryParse(parts[1], out var parsedPort) && parsedPort > 0)
                        {
                            serverHttpPort = parsedPort;
                        }

                        // The remote IP that answered our UDP datagram is the server IP!
                        var serverIp = receiveResult.RemoteEndPoint.Address.ToString();
                        
                        // If loopback received, handle gracefully
                        if (serverIp == "127.0.0.1" || serverIp == "::1")
                        {
                            serverIp = "127.0.0.1";
                        }

                        var candidateUrl = $"http://{serverIp}:{serverHttpPort}";
                        _logger.LogInformation($"[UDP Discovery] Received reply from {candidateUrl}. Verifying via HTTP health check...");

                        if (await ProbeEndpointAsync(candidateUrl, ct, timeoutMs: 1200))
                        {
                            return candidateUrl;
                        }
                    }
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (Exception ex)
                {
                    _logger.LogDebug(ex, "[UDP Discovery] Error receiving UDP packet");
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "[UDP Discovery] Failed to execute UDP broadcast discovery");
        }

        return null;
    }

    private IEnumerable<IPEndPoint> GetUdpBroadcastTargets(int port)
    {
        var targets = new List<IPEndPoint>
        {
            new IPEndPoint(IPAddress.Broadcast, port)
        };

        try
        {
            var interfaces = NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up &&
                            n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
                .ToList();

            foreach (var ni in interfaces)
            {
                var desc = (ni.Description + " " + ni.Name).ToLowerInvariant();
                if (desc.Contains("virtual") || desc.Contains("pseudo") || desc.Contains("wsl") ||
                    desc.Contains("hyper-v") || desc.Contains("vmware") || desc.Contains("bluetooth"))
                {
                    continue;
                }

                foreach (var u in ni.GetIPProperties().UnicastAddresses)
                {
                    if (u.Address.AddressFamily == AddressFamily.InterNetwork && u.IPv4Mask != null)
                    {
                        var ipBytes = u.Address.GetAddressBytes();
                        var maskBytes = u.IPv4Mask.GetAddressBytes();
                        if (ipBytes.Length == 4 && maskBytes.Length == 4 && ipBytes[0] != 169)
                        {
                            var broadcastBytes = new byte[4];
                            for (int i = 0; i < 4; i++)
                            {
                                broadcastBytes[i] = (byte)(ipBytes[i] | ~maskBytes[i]);
                            }
                            targets.Add(new IPEndPoint(new IPAddress(broadcastBytes), port));
                        }
                    }
                }
            }
        }
        catch { }

        return targets.DistinctBy(t => t.ToString());
    }

    private async Task<bool> ProbeEndpointAsync(string baseUrl, CancellationToken ct, int timeoutMs = 700)
    {
        try
        {
            using var probeCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            probeCts.CancelAfter(TimeSpan.FromMilliseconds(timeoutMs));

            var requestUri = $"{baseUrl.TrimEnd('/')}/health";
            var response = await _httpClient.GetAsync(requestUri, probeCts.Token);
            if (response.IsSuccessStatusCode)
            {
                var content = await response.Content.ReadAsStringAsync(probeCts.Token);
                if (content.Contains("Healthy", StringComparison.OrdinalIgnoreCase) ||
                    content.Contains("PC Management", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
        }
        catch
        {
            // Probe failed or timed out
        }
        return false;
    }

    private List<string> GetSmartCandidateIps()
    {
        var ips = new List<string>();
        try
        {
            var interfaces = NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up &&
                            n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
                .ToList();

            // Filter out known virtual / dummy adapters
            var physicalAdapters = interfaces.Where(ni =>
            {
                var desc = (ni.Description + " " + ni.Name).ToLowerInvariant();
                return !desc.Contains("virtual") &&
                       !desc.Contains("pseudo") &&
                       !desc.Contains("wsl") &&
                       !desc.Contains("hyper-v") &&
                       !desc.Contains("vmware") &&
                       !desc.Contains("bluetooth") &&
                       !desc.Contains("radmin") &&
                       !desc.Contains("hamachi") &&
                       !desc.Contains("tap-windows");
            }).ToList();

            // Prioritize adapters that have a default gateway (the one actually connected to LAN/Internet)
            var sortedAdapters = physicalAdapters
                .OrderByDescending(a => a.GetIPProperties().GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork))
                .ToList();

            foreach (var adapter in sortedAdapters)
            {
                var ipProps = adapter.GetIPProperties();

                // 1. Prioritize Default Gateway IP itself (often servers are hosted on gateway/router IP or near it)
                foreach (var gw in ipProps.GatewayAddresses)
                {
                    if (gw.Address.AddressFamily == AddressFamily.InterNetwork)
                    {
                        var gwIp = gw.Address.ToString();
                        if (!ips.Contains(gwIp))
                        {
                            ips.Add(gwIp);
                        }
                    }
                }

                // 2. Add IPs on the local subnet
                foreach (var uni in ipProps.UnicastAddresses)
                {
                    if (uni.Address.AddressFamily == AddressFamily.InterNetwork)
                    {
                        var bytes = uni.Address.GetAddressBytes();
                        // Ignore APIPA (169.254.x.x)
                        if (bytes[0] == 169 && bytes[1] == 254)
                            continue;

                        string prefix = $"{bytes[0]}.{bytes[1]}.{bytes[2]}.";

                        // Prioritize common static server IPs (.1, .100, .200, .2, .254, .10, .50, .150, .250, .3, .5, .20)
                        var priorityLastOctets = new[] { 1, 100, 200, 2, 254, 10, 50, 150, 250, 3, 5, 20 };
                        foreach (var last in priorityLastOctets)
                        {
                            if (last != bytes[3])
                            {
                                var ip = $"{prefix}{last}";
                                if (!ips.Contains(ip)) ips.Add(ip);
                            }
                        }

                        // Then remaining 1..254
                        for (int i = 1; i <= 254; i++)
                        {
                            if (i != bytes[3] && !priorityLastOctets.Contains(i))
                            {
                                var ip = $"{prefix}{i}";
                                if (!ips.Contains(ip)) ips.Add(ip);
                            }
                        }
                    }
                }
            }
        }
        catch { }

        return ips.Distinct().ToList();
    }
}
