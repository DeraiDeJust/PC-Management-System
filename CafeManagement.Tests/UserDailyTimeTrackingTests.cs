using CafeManagement.Application.Services;
using CafeManagement.Core.Entities;
using Xunit;

namespace CafeManagement.Tests;

public class UserDailyTimeTrackingTests
{
    [Fact]
    public void ConvertUtcToWib_UsesWibMidnightAsDailyBoundary()
    {
        var beforeMidnightWib = UserTimeTrackingService.ConvertUtcToWib(
            new DateTime(2026, 1, 5, 16, 59, 0, DateTimeKind.Utc));
        var midnightWib = UserTimeTrackingService.ConvertUtcToWib(
            new DateTime(2026, 1, 5, 17, 0, 0, DateTimeKind.Utc));

        Assert.Equal(new DateTime(2026, 1, 5, 23, 59, 0), beforeMidnightWib);
        Assert.Equal(new DateTime(2026, 1, 6, 0, 0, 0), midnightWib);
    }

    [Fact]
    public void ConvertWibToUtc_ConvertsMidnightToPreviousUtcDay()
    {
        var utc = UserTimeTrackingService.ConvertWibToUtc(
            new DateTime(2026, 1, 6, 0, 0, 0));

        Assert.Equal(new DateTime(2026, 1, 5, 17, 0, 0, DateTimeKind.Utc), utc);
    }

    [Fact]
    public void EnsureDailyAllowance_ResetsToDailyLimit_WhenDateChanges()
    {
        var user = new User
        {
            Id = 1,
            Username = "alice",
            AvailableMinutes = 80,
            LastDailyResetDate = new DateTime(2026, 1, 5, 0, 0, 0, DateTimeKind.Local)
        };

        var today = new DateTime(2026, 1, 6, 9, 0, 0, DateTimeKind.Local);

        UserTimeTrackingService.EnsureDailyAllowance(user, today);

        Assert.Equal(120, user.AvailableMinutes);
        Assert.Equal(today.Date, user.LastDailyResetDate!.Value.Date);
    }

    [Fact]
    public void EnsureDailyAllowance_UsesConfiguredLimit_WhenDateChanges()
    {
        var user = new User
        {
            Id = 1,
            Username = "alice",
            AvailableMinutes = 12,
            LastDailyResetDate = new DateTime(2026, 1, 5)
        };
        var today = new DateTime(2026, 1, 6, 9, 0, 0);

        UserTimeTrackingService.EnsureDailyAllowance(user, today, 90);

        Assert.Equal(90, user.AvailableMinutes);
        Assert.Equal(today.Date, user.LastDailyResetDate!.Value.Date);
    }

    [Fact]
    public void CountMissedResetDays_ReturnsTotalMissedWibDays()
    {
        var lastReset = new DateTime(2026, 1, 3, 0, 0, 0, DateTimeKind.Unspecified);
        var today = new DateTime(2026, 1, 6, 9, 0, 0, DateTimeKind.Unspecified);

        var missedDays = UserTimeTrackingService.CountMissedResetDays(lastReset, today);

        Assert.Equal(3, missedDays);
    }

    [Fact]
    public void ApplySessionUsage_ConsumesElapsedTime_AndPreservesRemainingDailyBalance()
    {
        var user = new User
        {
            Id = 1,
            Username = "alice",
            AvailableMinutes = 110,
            LastDailyResetDate = UserTimeTrackingService.GetWibNow().Date
        };

        var now = DateTime.UtcNow;
        var startTime = now.AddMinutes(-10);

        UserTimeTrackingService.ApplySessionUsage(user, startTime, now);

        Assert.Equal(100, user.AvailableMinutes);
    }

    [Fact]
    public void ApplySessionUsage_AllowsSameDayReuse_AfterEarlyLogout()
    {
        var nowWib = new DateTime(2026, 1, 5, 14, 0, 0);
        var now = UserTimeTrackingService.ConvertWibToUtc(nowWib);
        var user = new User
        {
            Id = 1,
            Username = "alice",
            AvailableMinutes = 120,
            LastDailyResetDate = nowWib.Date
        };

        var startTime = now.AddMinutes(-10);

        UserTimeTrackingService.ApplySessionUsage(user, startTime, now);

        Assert.Equal(110, user.AvailableMinutes);

        var secondStart = now.AddMinutes(-30);
        UserTimeTrackingService.ApplySessionUsage(user, secondStart, now);

        Assert.Equal(80, user.AvailableMinutes);
    }

    [Fact]
    public void ApplySessionUsage_AfterMidnightChargesOnlyCurrentWibDay()
    {
        var user = new User
        {
            Id = 1,
            Username = "alice",
            AvailableMinutes = 40,
            LastDailyResetDate = new DateTime(2026, 1, 5)
        };
        var sessionStartUtc = new DateTime(2026, 1, 5, 16, 50, 0, DateTimeKind.Utc);
        var endTimeUtc = new DateTime(2026, 1, 5, 17, 10, 0, DateTimeKind.Utc);

        UserTimeTrackingService.ApplySessionUsage(user, sessionStartUtc, endTimeUtc);

        Assert.Equal(110, user.AvailableMinutes);
        Assert.Equal(new DateTime(2026, 1, 6), user.LastDailyResetDate);
    }
}
