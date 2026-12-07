using System.Threading;
using System.Threading.Tasks;

namespace CafeManagement.Client.Services.Interfaces;

public interface IServerDiscoveryService
{
    /// <summary>
    /// Attempts to discover or verify the PC Management Server in the local network.
    /// Probes the current/configured URL first (to re-confirm if the same IP came back online),
    /// and if unreachable, scans active IPv4 subnet(s) for the /health endpoint.
    /// </summary>
    /// <param name="currentUrl">Currently configured server URL (optional).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The confirmed or newly discovered server base URL (e.g. http://192.168.1.100:5000), or null if not found.</returns>
    Task<string?> DiscoverServerAsync(string? currentUrl = null, CancellationToken cancellationToken = default);
}

