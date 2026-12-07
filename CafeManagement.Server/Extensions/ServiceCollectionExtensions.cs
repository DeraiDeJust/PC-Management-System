using CafeManagement.Core.Interfaces;
using CafeManagement.Server.Services;
using CafeManagement.Infrastructure.Services;
using CafeManagement.Application.Services;
using Microsoft.AspNetCore.SignalR;
using CafeManagement.Server.Hubs;

namespace CafeManagement.Server.Extensions;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddCafeManagementServices(this IServiceCollection services)
    {
        services.AddSignalR(options => options.MaximumReceiveMessageSize = 10 * 1024 * 1024);
        services.AddSingleton<ClientSystemInfoRequestStore>();
        services.AddSingleton<ClientRestrictionStatusStore>();
        services.AddScoped<IRestrictionPolicyService, RestrictionPolicyService>();
        services.AddSingleton<INotificationService, NotificationService>();

        // Register authentication service
        services.AddScoped<IAuthService, AuthService>();

        // Register reporting service
        services.AddScoped<IReportService, ReportService>();

        // No need to re-register ISessionService and IClientService
        // since they're already registered by AddInfrastructure()

        return services;
    }
}