using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Configuration;
using CafeManagement.Core.Interfaces;
using CafeManagement.Infrastructure.Data;
using CafeManagement.Infrastructure.Services;
using CafeManagement.Application.Services;
using Microsoft.EntityFrameworkCore;

namespace CafeManagement.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("DefaultConnection");
        if (!string.IsNullOrEmpty(connectionString))
        {
            var csBuilder = new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder(connectionString);
            if (!string.IsNullOrEmpty(csBuilder.DataSource) && !Path.IsPathRooted(csBuilder.DataSource))
            {
                csBuilder.DataSource = Path.Combine(AppContext.BaseDirectory, csBuilder.DataSource);
                connectionString = csBuilder.ConnectionString;
            }
        }

        services.AddDbContext<CafeManagementDbContext>(options =>
            options.UseSqlite(connectionString)
                   .ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.RelationalEventId.PendingModelChangesWarning)));

        services.AddScoped<IApplicationDbContext>(provider => provider.GetRequiredService<CafeManagementDbContext>());
        services.AddScoped<IUnitOfWork, UnitOfWork>();
        services.AddScoped<ISessionService, SessionService>();
        services.AddScoped<ITimeAllowancePolicyService, TimeAllowancePolicyService>();
        services.AddScoped<IClientService, ClientService>();
        services.AddScoped<IPasswordHasher<Core.Entities.User>, PasswordHasher<Core.Entities.User>>();
        services.AddScoped<IJwtTokenGenerator, JwtTokenGenerator>();
        services.AddScoped<IDeploymentService, DeploymentService>();

        return services;
    }
}