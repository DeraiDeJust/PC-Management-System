using CafeManagement.Core.Entities;

namespace CafeManagement.Application.Services;

public interface ITimeAllowancePolicyService
{
    Task<DailyTimePolicy> GetAsync(CancellationToken cancellationToken = default);
    Task<DailyTimePolicy> UpdateDailyLimitAsync(int dailyLimitMinutes, CancellationToken cancellationToken = default);
}