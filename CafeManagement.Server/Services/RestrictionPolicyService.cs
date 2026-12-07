using CafeManagement.Application.DTOs;
using CafeManagement.Core.Entities;
using CafeManagement.Core.Enums;
using CafeManagement.Core.Interfaces;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace CafeManagement.Server.Services;

public interface IRestrictionPolicyService
{
    Task<RestrictionPolicySnapshotDto> BuildSnapshotForClientAsync(int clientId, CancellationToken cancellationToken = default);
    Task<RestrictionPolicySnapshotDto> BuildGlobalSnapshotAsync(CancellationToken cancellationToken = default);
    Task<RestrictionPolicySnapshotDto> BuildEmptySnapshotAsync();
}

public sealed class RestrictionPolicyService : IRestrictionPolicyService
{
    private readonly IApplicationDbContext _context;
    private readonly IConfiguration _configuration;

    public RestrictionPolicyService(IApplicationDbContext context, IConfiguration configuration)
    {
        _context = context;
        _configuration = configuration;
    }

    public async Task<RestrictionPolicySnapshotDto> BuildSnapshotForClientAsync(int clientId, CancellationToken cancellationToken = default)
    {
        var rules = await _context.RestrictionRules.AsNoTracking()
            .Where(r => r.IsEnabled && (r.ClientId == null || r.ClientId == clientId))
            .ToListAsync(cancellationToken);

        return BuildSnapshot(rules);
    }

    public async Task<RestrictionPolicySnapshotDto> BuildGlobalSnapshotAsync(CancellationToken cancellationToken = default)
    {
        var rules = await _context.RestrictionRules.AsNoTracking()
            .Where(r => r.IsEnabled)
            .ToListAsync(cancellationToken);

        return BuildSnapshot(rules);
    }

    public Task<RestrictionPolicySnapshotDto> BuildEmptySnapshotAsync()
    {
        var snapshot = new RestrictionPolicySnapshotDto
        {
            Version = (int)DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            BlockedWebsites = new List<string>(),
            BlockedApplications = new List<string>(),
            AllowedWebsites = GetDefaultAllowedWebsites(),
            GeneratedAt = DateTime.UtcNow
        };
        return Task.FromResult(snapshot);
    }

    private RestrictionPolicySnapshotDto BuildSnapshot(List<RestrictionRule> rules)
    {
        var blockedWebsites = rules
            .Where(r => r.Type == RestrictionRuleType.WebsiteDomain)
            .Select(r => r.Value)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var blockedApps = rules
            .Where(r => r.Type == RestrictionRuleType.ApplicationSha256)
            .Select(r => r.Value)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        int version = 1;
        if (rules.Count > 0)
        {
            var maxUpdated = rules.Max(r => r.UpdatedAt);
            version = Math.Max(1, (int)new DateTimeOffset(maxUpdated).ToUnixTimeSeconds());
        }

        return new RestrictionPolicySnapshotDto
        {
            Version = version,
            BlockedWebsites = blockedWebsites,
            BlockedApplications = blockedApps,
            AllowedWebsites = GetDefaultAllowedWebsites(),
            GeneratedAt = DateTime.UtcNow
        };
    }

    private List<string> GetDefaultAllowedWebsites()
    {
        var allowed = new List<string>
        {
            "localhost",
            "127.0.0.1",
            "[*.]localhost"
        };

        var serverUrl = _configuration["ServerSettings:BaseUrl"] ?? _configuration["Urls"] ?? "http://localhost:5000";
        if (Uri.TryCreate(serverUrl, UriKind.Absolute, out var uri))
        {
            if (!string.IsNullOrEmpty(uri.Host) && !allowed.Contains(uri.Host, StringComparer.OrdinalIgnoreCase))
            {
                allowed.Add(uri.Host);
            }
        }

        return allowed;
    }
}
