using Microsoft.EntityFrameworkCore;
using CafeManagement.Core.Entities;

namespace CafeManagement.Core.Interfaces;

public interface IApplicationDbContext
{
    DbSet<User> Users { get; }
    DbSet<Client> Clients { get; }
    DbSet<Session> Sessions { get; }
    DbSet<UsageLog> UsageLogs { get; }
    DbSet<BillingSettings> BillingSettings { get; }
    DbSet<ClientDeployment> ClientDeployments { get; }
    DbSet<DeploymentLog> DeploymentLogs { get; }
    DbSet<DailyTimePolicy> DailyTimePolicies { get; }
    DbSet<TimeAdjustmentLog> TimeAdjustmentLogs { get; }
    DbSet<RestrictionRule> RestrictionRules { get; }
    DbSet<Quote> Quotes { get; }
    DbSet<QuoteSettings> QuoteSettings { get; }

    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
}