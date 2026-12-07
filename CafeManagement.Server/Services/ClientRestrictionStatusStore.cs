using System.Collections.Concurrent;
using CafeManagement.Application.DTOs;

namespace CafeManagement.Server.Services;

public sealed class ClientRestrictionStatusStore
{
    private readonly ConcurrentDictionary<int, RestrictionStatusReportDto> _statuses = new();

    public void UpdateStatus(RestrictionStatusReportDto report)
    {
        _statuses[report.ClientId] = report;
    }

    public RestrictionStatusReportDto? GetStatus(int clientId)
    {
        return _statuses.TryGetValue(clientId, out var report) ? report : null;
    }

    public IReadOnlyDictionary<int, RestrictionStatusReportDto> GetAllStatuses()
    {
        return _statuses;
    }
}

