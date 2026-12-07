using CafeManagement.Application.Services;
using CafeManagement.Core.Entities;
using CafeManagement.Core.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace CafeManagement.Infrastructure.Services;

public class TimeAllowancePolicyService : ITimeAllowancePolicyService
{
    private const int PolicyId = 1;
    private readonly IApplicationDbContext _context;

    public TimeAllowancePolicyService(IApplicationDbContext context)
    {
        _context = context;
    }

    public async Task<DailyTimePolicy> GetAsync(CancellationToken cancellationToken = default)
    {
        var policy = await _context.DailyTimePolicies.FirstOrDefaultAsync(item => item.Id == PolicyId, cancellationToken);
        if (policy != null)
            return policy;

        policy = new DailyTimePolicy { Id = PolicyId, DailyLimitMinutes = UserTimeTrackingService.DailyLimitMinutes };
        _context.DailyTimePolicies.Add(policy);
        await _context.SaveChangesAsync(cancellationToken);
        return policy;
    }

    public async Task<DailyTimePolicy> UpdateDailyLimitAsync(int dailyLimitMinutes, CancellationToken cancellationToken = default)
    {
        if (dailyLimitMinutes is < 1 or > 1440)
            throw new ArgumentOutOfRangeException(nameof(dailyLimitMinutes), "Batas harian harus antara 1 dan 1440 menit.");

        var policy = await GetAsync(cancellationToken);
        policy.DailyLimitMinutes = dailyLimitMinutes;
        policy.UpdatedAt = DateTime.UtcNow;
        await _context.SaveChangesAsync(cancellationToken);
        return policy;
    }
}