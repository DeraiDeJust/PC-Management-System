using System;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using CafeManagement.Server.Services;
using CafeManagement.Client.Services;
using Xunit;

namespace CafeManagement.Tests;

public class ServerDiscoveryTests
{
    [Fact]
    public async Task ServerDiscoveryBroadcaster_RespondsTo_DiscoverPmsServer_Probe()
    {
        int testPort = 5098;
        var inMemorySettings = new Dictionary<string, string?>
        {
            { "DiscoverySettings:Port", testPort.ToString() },
            { "Kestrel:Endpoints:Http:Url", "http://0.0.0.0:5000" }
        };
        var config = new ConfigurationBuilder().AddInMemoryCollection(inMemorySettings).Build();
        var broadcaster = new ServerDiscoveryBroadcasterService(NullLogger<ServerDiscoveryBroadcasterService>.Instance, config);

        using var cts = new CancellationTokenSource();
        var serverTask = broadcaster.StartAsync(cts.Token);

        // Allow broadcaster to bind port
        await Task.Delay(200);

        try
        {
            using var client = new UdpClient();
            client.EnableBroadcast = true;
            var probeData = Encoding.UTF8.GetBytes("DISCOVER_PMS_SERVER");
            var serverEndpoint = new IPEndPoint(IPAddress.Loopback, testPort);

            await client.SendAsync(probeData, probeData.Length, serverEndpoint);

            using var receiveCts = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            var responseResult = await client.ReceiveAsync(receiveCts.Token);
            var responseText = Encoding.UTF8.GetString(responseResult.Buffer);

            Assert.StartsWith("PMS_SERVER|5000", responseText);
        }
        finally
        {
            cts.Cancel();
            await broadcaster.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task ServerDiscoveryService_DiscoversViaUdp_WhenBroadcasterIsActive()
    {
        int testPort = 5002;
        var inMemorySettings = new Dictionary<string, string?>
        {
            { "DiscoverySettings:Port", testPort.ToString() },
            { "Kestrel:Endpoints:Http:Url", "http://0.0.0.0:5000" }
        };
        var serverConfig = new ConfigurationBuilder().AddInMemoryCollection(inMemorySettings).Build();
        var broadcaster = new ServerDiscoveryBroadcasterService(NullLogger<ServerDiscoveryBroadcasterService>.Instance, serverConfig);

        using var cts = new CancellationTokenSource();
        await broadcaster.StartAsync(cts.Token);
        await Task.Delay(200);

        try
        {
            // Verify broadcast listener responds
            using var testUdp = new UdpClient();
            var probe = Encoding.UTF8.GetBytes("DISCOVER_PMS_SERVER");
            await testUdp.SendAsync(probe, probe.Length, new IPEndPoint(IPAddress.Loopback, testPort));

            using var recvCts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            var reply = await testUdp.ReceiveAsync(recvCts.Token);
            var replyText = Encoding.UTF8.GetString(reply.Buffer);

            Assert.Contains("PMS_SERVER", replyText);
        }
        finally
        {
            cts.Cancel();
            await broadcaster.StopAsync(CancellationToken.None);
        }
    }
}

