using System;
using System.Threading;
using System.Threading.Tasks;
using CafeManagement.Application.Services;
using CafeManagement.Core.Entities;
using CafeManagement.Core.Enums;
using CafeManagement.Core.Interfaces;
using CafeManagement.Infrastructure;
using CafeManagement.Infrastructure.Data;
using CafeManagement.Infrastructure.Services;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace CafeManagement.Tests;

public class SessionTerminationTests
{
    private class TestTimeAllowancePolicyService : ITimeAllowancePolicyService
    {
        public Task<DailyTimePolicy> GetAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new DailyTimePolicy { DailyLimitMinutes = 120 });

        public Task<DailyTimePolicy> UpdateDailyLimitAsync(int dailyLimitMinutes, CancellationToken cancellationToken = default) =>
            Task.FromResult(new DailyTimePolicy { DailyLimitMinutes = dailyLimitMinutes });
    }

    [Fact]
    public async Task EndSessionAsync_MarksSessionCompleted_AndUpdatesClientAndUser()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();

        var options = new DbContextOptionsBuilder<CafeManagementDbContext>()
            .UseSqlite(connection)
            .Options;

        int clientId;
        int userId;
        int sessionId;

        using (var context = new CafeManagementDbContext(options))
        {
            context.Database.EnsureCreated();

            var client = new CafeManagement.Core.Entities.Client
            {
                Name = "PC-01",
                IPAddress = "192.168.1.10",
                MACAddress = "AA:BB:CC:DD:EE:01",
                Status = ClientStatus.InSession
            };
            var user = new User
            {
                Username = "budi",
                Role = UserRole.Customer,
                AvailableMinutes = 120,
                LastDailyResetDate = UserTimeTrackingService.GetWibNow().Date,
                PasswordHash = "hash"
            };

            context.Clients.Add(client);
            context.Users.Add(user);
            await context.SaveChangesAsync();

            clientId = client.Id;
            userId = user.Id;

            var session = new Session
            {
                ClientId = clientId,
                UserId = userId,
                StartTime = DateTime.UtcNow.AddMinutes(-30),
                DurationMinutes = 120,
                Status = SessionStatus.Active
            };
            context.Sessions.Add(session);
            await context.SaveChangesAsync();

            sessionId = session.Id;
            client.CurrentSessionId = session.Id;
            await context.SaveChangesAsync();
        }

        using (var context = new CafeManagementDbContext(options))
        {
            var unitOfWork = new UnitOfWork(context);
            var sessionService = new SessionService(unitOfWork, new TestTimeAllowancePolicyService());

            var endedSession = await sessionService.EndSessionAsync(sessionId);

            Assert.Equal(SessionStatus.Completed, endedSession.Status);
            Assert.NotNull(endedSession.EndTime);

            var dbClient = await context.Clients.FindAsync(clientId);
            Assert.NotNull(dbClient);
            Assert.Equal(ClientStatus.Online, dbClient.Status);
            Assert.Null(dbClient.CurrentSessionId);

            var dbUser = await context.Users.FindAsync(userId);
            Assert.NotNull(dbUser);
            Assert.True(dbUser.AvailableMinutes <= 91 && dbUser.AvailableMinutes >= 89);
        }
    }

    [Fact]
    public async Task EndSessionAsync_ThrowsInvalidOperationException_WhenSessionAlreadyCompleted()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();

        var options = new DbContextOptionsBuilder<CafeManagementDbContext>()
            .UseSqlite(connection)
            .Options;

        int testSessionId;

        using (var context = new CafeManagementDbContext(options))
        {
            context.Database.EnsureCreated();

            var client = new CafeManagement.Core.Entities.Client
            {
                Name = "PC-01",
                IPAddress = "192.168.1.10",
                MACAddress = "AA:BB:CC:DD:EE:01",
                Status = ClientStatus.Online
            };
            context.Clients.Add(client);
            await context.SaveChangesAsync();

            var session = new Session
            {
                ClientId = client.Id,
                StartTime = DateTime.UtcNow.AddMinutes(-30),
                EndTime = DateTime.UtcNow,
                DurationMinutes = 30,
                Status = SessionStatus.Completed
            };
            context.Sessions.Add(session);
            await context.SaveChangesAsync();

            testSessionId = session.Id;
        }

        using (var context = new CafeManagementDbContext(options))
        {
            var unitOfWork = new UnitOfWork(context);
            var sessionService = new SessionService(unitOfWork, new TestTimeAllowancePolicyService());

            await Assert.ThrowsAsync<InvalidOperationException>(() => sessionService.EndSessionAsync(testSessionId));
        }
    }
}
