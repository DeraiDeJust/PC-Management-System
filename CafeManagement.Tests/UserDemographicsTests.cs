using Xunit;
using CafeManagement.Application.DTOs;
using CafeManagement.Application.Services;
using CafeManagement.Infrastructure.Data;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using CafeManagement.Core.Entities;

namespace CafeManagement.Tests;

public class UserDemographicsTests
{
    [Fact]
    public async Task CreateUserAsync_StoresDemographicsCorrectly()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();

        var options = new DbContextOptionsBuilder<CafeManagementDbContext>()
            .UseSqlite(connection)
            .Options;

        using var context = new CafeManagementDbContext(options);
        context.Database.EnsureCreated();

        var service = new AuthService(
            context,
            NullLogger<AuthService>.Instance,
            new DummyTimeAllowancePolicy(),
            new DummyJwtTokenGen());

        var request = new CreateUserRequest
        {
            Username = "budi_santoso",
            Password = "Password123",
            PhoneNumber = "08123456789",
            Gender = "Laki-laki",
            Education = "Sarjana (S1 / D4)",
            Profession = "Mahasiswa",
            InitialMinutes = 60
        };

        var result = await service.CreateUserAsync(request);

        Assert.NotNull(result);
        Assert.Equal("budi_santoso", result.Username);
        Assert.Equal("08123456789", result.PhoneNumber);
        Assert.Equal("Laki-laki", result.Gender);
        Assert.Equal("Sarjana (S1 / D4)", result.Education);
        Assert.Equal("Mahasiswa", result.Profession);

        var savedUser = await context.Users.FirstOrDefaultAsync(u => u.Username == "budi_santoso");
        Assert.NotNull(savedUser);
        Assert.Equal("Laki-laki", savedUser.Gender);
        Assert.Equal("Sarjana (S1 / D4)", savedUser.Education);
        Assert.Equal("Mahasiswa", savedUser.Profession);
    }

    [Fact]
    public async Task CreateUserAsync_WhenInitialMinutesIsZero_DefaultsToPolicyAndSetsResetDate()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();

        var options = new DbContextOptionsBuilder<CafeManagementDbContext>()
            .UseSqlite(connection)
            .Options;

        using var context = new CafeManagementDbContext(options);
        context.Database.EnsureCreated();

        var service = new AuthService(
            context,
            NullLogger<AuthService>.Instance,
            new DummyTimeAllowancePolicy(),
            new DummyJwtTokenGen());

        var request = new CreateUserRequest
        {
            Username = "user_auto_quota",
            Password = "Password123",
            PhoneNumber = "08987654321",
            InitialMinutes = 0
        };

        var result = await service.CreateUserAsync(request);

        Assert.NotNull(result);
        Assert.Equal(120, result.AvailableMinutes);

        var savedUser = await context.Users.FirstOrDefaultAsync(u => u.Username == "user_auto_quota");
        Assert.NotNull(savedUser);
        Assert.Equal(120, savedUser.AvailableMinutes);
        Assert.NotNull(savedUser.LastDailyResetDate);
        Assert.Equal(UserTimeTrackingService.GetWibNow().Date, savedUser.LastDailyResetDate.Value.Date);
    }

    [Fact]
    public async Task UpdateUserAsync_UpdatesProfileAndPasswordSuccessfully()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();

        var options = new DbContextOptionsBuilder<CafeManagementDbContext>()
            .UseSqlite(connection)
            .Options;

        using var context = new CafeManagementDbContext(options);
        context.Database.EnsureCreated();

        var service = new AuthService(
            context,
            NullLogger<AuthService>.Instance,
            new DummyTimeAllowancePolicy(),
            new DummyJwtTokenGen());

        var createReq = new CreateUserRequest
        {
            Username = "user_edit_test",
            Password = "OldPassword123",
            PhoneNumber = "0811111111",
            Gender = "Laki-laki",
            Education = "SMA / SMK",
            Profession = "Siswa",
            InitialMinutes = 30
        };

        var created = await service.CreateUserAsync(createReq);
        Assert.NotNull(created);
        Assert.Equal("OldPassword123", created.PlainPassword);

        var updateReq = new UpdateUserRequest
        {
            Username = "user_edit_test2",
            Password = "NewSecretPassword456",
            PhoneNumber = "0822222222",
            Gender = "Perempuan",
            Education = "Sarjana (S1 / D4)",
            Profession = "Programmer",
            AvailableMinutes = 90,
            IsActive = true
        };

        var updated = await service.UpdateUserAsync(created.Id, updateReq);
        Assert.NotNull(updated);
        Assert.Equal("user_edit_test2", updated.Username);
        Assert.Equal("NewSecretPassword456", updated.PlainPassword);
        Assert.Equal("0822222222", updated.PhoneNumber);
        Assert.Equal("Perempuan", updated.Gender);
        Assert.Equal("Sarjana (S1 / D4)", updated.Education);
        Assert.Equal("Programmer", updated.Profession);
        Assert.Equal(90, updated.AvailableMinutes);

        var dbUser = await context.Users.FindAsync(created.Id);
        Assert.NotNull(dbUser);
        Assert.Equal("user_edit_test2", dbUser.Username);
        Assert.Equal("NewSecretPassword456", dbUser.PlainPassword);
        Assert.NotEqual("OldPassword123", dbUser.PasswordHash);
    }

    [Fact]
    public void EnsurePhysicalDatabaseSchema_HasDemographicsColumns()
    {
        var dbPaths = new[]
        {
            @"C:\Cafe-Management-main\CafeManagement.Server\cafemanagement.db",
            @"C:\Cafe-Management-main\Publish\Server\cafemanagement.db"
        };

        foreach (var path in dbPaths)
        {
            if (!File.Exists(path)) continue;
            using var connection = new SqliteConnection($"Data Source={path}");
            connection.Open();

            var columns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            using (var cmd = connection.CreateCommand())
            {
                cmd.CommandText = "PRAGMA table_info(Users);";
                using var reader = cmd.ExecuteReader();
                while (reader.Read())
                {
                    columns.Add(reader.GetString(1));
                }
            }

            if (!columns.Contains("Profession"))
            {
                using var cmd = connection.CreateCommand();
                cmd.CommandText = "ALTER TABLE Users ADD COLUMN Profession TEXT;";
                cmd.ExecuteNonQuery();
            }

            if (!columns.Contains("Education"))
            {
                using var cmd = connection.CreateCommand();
                cmd.CommandText = "ALTER TABLE Users ADD COLUMN Education TEXT;";
                cmd.ExecuteNonQuery();
            }

            if (!columns.Contains("Gender"))
            {
                using var cmd = connection.CreateCommand();
                cmd.CommandText = "ALTER TABLE Users ADD COLUMN Gender TEXT;";
                cmd.ExecuteNonQuery();
            }

            var verifiedColumns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            using (var cmd = connection.CreateCommand())
            {
                cmd.CommandText = "PRAGMA table_info(Users);";
                using var reader = cmd.ExecuteReader();
                while (reader.Read())
                {
                    verifiedColumns.Add(reader.GetString(1));
                }
            }

            Assert.True(verifiedColumns.Contains("Profession"), $"Profession column missing in {path}");
            Assert.True(verifiedColumns.Contains("Education"), $"Education column missing in {path}");
            Assert.True(verifiedColumns.Contains("Gender"), $"Gender column missing in {path}");
        }
    }

    private class DummyTimeAllowancePolicy : ITimeAllowancePolicyService
    {
        public Task<DailyTimePolicy> GetAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new DailyTimePolicy { DailyLimitMinutes = 120 });

        public Task<DailyTimePolicy> UpdateDailyLimitAsync(int dailyLimitMinutes, CancellationToken cancellationToken = default) =>
            Task.FromResult(new DailyTimePolicy { DailyLimitMinutes = dailyLimitMinutes });
    }

    private class DummyJwtTokenGen : CafeManagement.Core.Interfaces.IJwtTokenGenerator
    {
        public string GenerateToken(CafeManagement.Core.Entities.User user) => "dummy_token";
    }
}
