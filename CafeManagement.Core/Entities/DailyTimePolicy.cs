namespace CafeManagement.Core.Entities;

public class DailyTimePolicy
{
    public int Id { get; set; }
    public int DailyLimitMinutes { get; set; } = 120;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}