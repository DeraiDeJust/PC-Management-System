using CafeManagement.Core.Entities;

namespace CafeManagement.Application.Services;

public static class UserTimeTrackingService
{
    public const int DailyLimitMinutes = 120;
    private static readonly TimeZoneInfo WibTimeZone = TimeZoneInfo.FindSystemTimeZoneById(
        OperatingSystem.IsWindows() ? "SE Asia Standard Time" : "Asia/Jakarta");

    public static DateTime GetWibNow()
    {
        return ConvertUtcToWib(DateTime.UtcNow);
    }

    public static DateTime ConvertUtcToWib(DateTime utcDateTime)
    {
        var utc = DateTime.SpecifyKind(utcDateTime, DateTimeKind.Utc);
        return TimeZoneInfo.ConvertTimeFromUtc(utc, WibTimeZone);
    }

    public static DateTime ConvertWibToUtc(DateTime wibDateTime)
    {
        var wib = DateTime.SpecifyKind(wibDateTime, DateTimeKind.Unspecified);
        return TimeZoneInfo.ConvertTimeToUtc(wib, WibTimeZone);
    }

    public static void EnsureDailyAllowance(User user, DateTime now, int dailyLimitMinutes = DailyLimitMinutes)
    {
        if (user == null)
            throw new ArgumentNullException(nameof(user));
        if (dailyLimitMinutes is < 1 or > 1440)
            throw new ArgumentOutOfRangeException(nameof(dailyLimitMinutes));

        var currentDay = now.Date;
        if (user.LastDailyResetDate == null || user.LastDailyResetDate.Value.Date != currentDay)
        {
            user.AvailableMinutes = dailyLimitMinutes;
            user.LastDailyResetDate = currentDay;
            user.UpdatedAt = now;
        }
    }

    public static int CountMissedResetDays(DateTime? lastDailyResetDate, DateTime currentWibDate)
    {
        if (!lastDailyResetDate.HasValue)
            return 1;

        var lastResetDate = lastDailyResetDate.Value.Date;
        var currentDate = currentWibDate.Date;

        if (lastResetDate == currentDate)
            return 0;

        if (lastResetDate > currentDate)
            return 1;

        return Math.Max(1, (currentDate - lastResetDate).Days);
    }

    public static int CalculateElapsedMinutes(DateTime sessionStartUtc, DateTime nowUtc)
    {
        if (sessionStartUtc > nowUtc)
            return 0;

        return (int)Math.Ceiling((nowUtc - sessionStartUtc).TotalMinutes);
    }

    public static void ApplySessionUsage(User user, DateTime sessionStartUtc, DateTime nowUtc, int dailyLimitMinutes = DailyLimitMinutes, int? sessionDurationMinutes = null)
    {
        var nowWib = ConvertUtcToWib(nowUtc);
        EnsureDailyAllowance(user, nowWib, dailyLimitMinutes);

        var effectiveEndUtc = nowUtc;
        if (sessionDurationMinutes.HasValue && sessionDurationMinutes.Value > 0)
        {
            var scheduledEndUtc = sessionStartUtc.AddMinutes(sessionDurationMinutes.Value);
            if (scheduledEndUtc < effectiveEndUtc)
            {
                effectiveEndUtc = scheduledEndUtc;
            }
        }

        var currentDayStartUtc = ConvertWibToUtc(nowWib.Date);

        // If the session ended before today started (WIB), 0 minutes of today's allowance are consumed
        if (effectiveEndUtc <= currentDayStartUtc)
        {
            user.UpdatedAt = nowUtc;
            return;
        }

        var chargeStartUtc = sessionStartUtc > currentDayStartUtc ? sessionStartUtc : currentDayStartUtc;
        var elapsedMinutes = CalculateElapsedMinutes(chargeStartUtc, effectiveEndUtc);
        user.AvailableMinutes = Math.Max(0, user.AvailableMinutes - elapsedMinutes);
        user.UpdatedAt = nowUtc;
    }
}
