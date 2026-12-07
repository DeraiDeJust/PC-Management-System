using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Configuration;

namespace CafeManagement.Server.Services;

public class ServerDiscoveryBroadcasterService : BackgroundService
{
    private readonly ILogger<ServerDiscoveryBroadcasterService> _logger;
    private readonly IConfiguration _configuration;
    private const int DEFAULT_DISCOVERY_PORT = 5002;
    private const int DEFAULT_HTTP_PORT = 5000;

    public ServerDiscoveryBroadcasterService(
        ILogger<ServerDiscoveryBroadcasterService> logger,
        IConfiguration configuration)
    {
        _logger = logger;
        _configuration = configuration;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        int discoveryPort = _configuration.GetValue<int>("DiscoverySettings:Port", DEFAULT_DISCOVERY_PORT);
        int httpPort = GetHttpPort();

        _logger.LogInformation($"[UDP Discovery] Starting Server Discovery Listener on UDP port {discoveryPort} (Advertising HTTP port {httpPort})...");

        UdpClient? udpListener = null;
        try
        {
            udpListener = new UdpClient();
            udpListener.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            udpListener.Client.Bind(new IPEndPoint(IPAddress.Any, discoveryPort));
            udpListener.EnableBroadcast = true;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, $"[UDP Discovery] Failed to bind UDP listener on port {discoveryPort}. Server auto-discovery may be limited.");
            return;
        }

        using (udpListener)
        {
            // Start periodic beacon in background to continuously announce presence on LAN
            _ = Task.Run(() => RunPeriodicBeaconAsync(udpListener, discoveryPort, httpPort, stoppingToken), stoppingToken);

            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    var receiveResult = await udpListener.ReceiveAsync(stoppingToken);
                    var requestText = Encoding.UTF8.GetString(receiveResult.Buffer);

                    if (requestText.Contains("DISCOVER_PMS_SERVER", StringComparison.OrdinalIgnoreCase))
                    {
                        _logger.LogInformation($"[UDP Discovery] Received discovery probe from {receiveResult.RemoteEndPoint}");

                        // Response payload: PMS_SERVER|HttpPort|MachineName
                        var responsePayload = $"PMS_SERVER|{httpPort}|{Environment.MachineName}";
                        var responseBytes = Encoding.UTF8.GetBytes(responsePayload);

                        await udpListener.SendAsync(responseBytes, responseBytes.Length, receiveResult.RemoteEndPoint);
                        _logger.LogInformation($"[UDP Discovery] Responded to {receiveResult.RemoteEndPoint}: {responsePayload}");
                    }
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (Exception ex)
                {
                    if (!stoppingToken.IsCancellationRequested)
                    {
                        _logger.LogWarning(ex, "[UDP Discovery] Error handling incoming UDP discovery request");
                    }
                }
            }
        }

        _logger.LogInformation("[UDP Discovery] Server Discovery Listener stopped.");
    }

    private async Task RunPeriodicBeaconAsync(UdpClient udpClient, int discoveryPort, int httpPort, CancellationToken ct)
    {
        var beaconPayload = $"PMS_BEACON|{httpPort}|{Environment.MachineName}";
        var beaconBytes = Encoding.UTF8.GetBytes(beaconPayload);

        while (!ct.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(3000, ct);

                var broadcastTargets = GetBroadcastAddresses(discoveryPort);
                foreach (var ep in broadcastTargets)
                {
                    try
                    {
                        await udpClient.SendAsync(beaconBytes, beaconBytes.Length, ep);
                    }
                    catch { }
                }
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "[UDP Discovery] Error sending periodic beacon");
            }
        }
    }

    private IEnumerable<IPEndPoint> GetBroadcastAddresses(int port)
    {
        var endpoints = new List<IPEndPoint>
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
                            endpoints.Add(new IPEndPoint(new IPAddress(broadcastBytes), port));
                        }
                    }
                }
            }
        }
        catch { }

        return endpoints.DistinctBy(e => e.ToString());
    }

    private int GetHttpPort()
    {
        try
        {
            var kestrelUrl = _configuration["Kestrel:Endpoints:Http:Url"];
            if (!string.IsNullOrWhiteSpace(kestrelUrl) && Uri.TryCreate(kestrelUrl, UriKind.Absolute, out var uri) && uri.Port > 0)
            {
                return uri.Port;
            }
        }
        catch { }

        return DEFAULT_HTTP_PORT;
    }
}

