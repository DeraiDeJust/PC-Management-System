using CafeManagement.Core.Enums;

namespace CafeManagement.Application.DTOs;

public sealed class RestrictionRuleDto
{
    public int Id { get; set; }
    public RestrictionRuleType Type { get; set; }
    public string Value { get; set; } = string.Empty;
    public int? ClientId { get; set; }
    public string? ClientName { get; set; }
    public bool IsEnabled { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

public sealed class SaveRestrictionRuleRequest
{
    public RestrictionRuleType Type { get; set; }
    public string Value { get; set; } = string.Empty;
    public int? ClientId { get; set; }
    public bool IsEnabled { get; set; } = true;
}

public sealed class RestrictionClientDto
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public bool IsOnline { get; set; }
}

public sealed class RestrictionPolicySnapshotDto
{
    public int Version { get; set; }
    public List<string> BlockedWebsites { get; set; } = new();
    public List<string> AllowedWebsites { get; set; } = new();
    public List<string> BlockedApplications { get; set; } = new();
    public DateTime GeneratedAt { get; set; } = DateTime.UtcNow;
}

public sealed class RestrictionStatusReportDto
{
    public int ClientId { get; set; }
    public int PolicyVersion { get; set; }
    public bool IsSuccess { get; set; }
    public int AppliedWebsitesCount { get; set; }
    public int AppliedAppsCount { get; set; }
    public string WindowsEdition { get; set; } = string.Empty;
    public string BrowserEnforcement { get; set; } = string.Empty;
    public string AppEnforcement { get; set; } = string.Empty;
    public string? Message { get; set; }
    public DateTime AppliedAt { get; set; } = DateTime.UtcNow;
}

public sealed class ClientRestrictionStatusDto
{
    public int ClientId { get; set; }
    public string ClientName { get; set; } = string.Empty;
    public bool IsOnline { get; set; }
    public int PolicyVersion { get; set; }
    public int AppliedWebsitesCount { get; set; }
    public int AppliedAppsCount { get; set; }
    public string WindowsEdition { get; set; } = string.Empty;
    public string BrowserEnforcement { get; set; } = string.Empty;
    public string AppEnforcement { get; set; } = string.Empty;
    public string Status { get; set; } = "Belum diterapkan";
    public string? Message { get; set; }
    public DateTime? LastReportedAt { get; set; }
}