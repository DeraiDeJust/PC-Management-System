using CafeManagement.Application.DTOs;

namespace CafeManagement.Client.Services.Interfaces;

public interface IRestrictionService
{
    Task<RestrictionStatusReportDto> ApplyPolicyAsync(RestrictionPolicySnapshotDto policy, int clientId);
    Task InitializeAsync();
}

