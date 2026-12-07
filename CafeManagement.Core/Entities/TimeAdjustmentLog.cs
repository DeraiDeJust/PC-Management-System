namespace CafeManagement.Core.Entities;

public class TimeAdjustmentLog
{
    public int Id { get; set; }
    public int? UserId { get; set; }
    public string Username { get; set; } = string.Empty;
    public int PreviousMinutes { get; set; }
    public int AdjustmentMinutes { get; set; }
    public int NewMinutes { get; set; }
    public string Source { get; set; } = "Admin dashboard";
    public DateTime Timestamp { get; set; } = DateTime.UtcNow;
}