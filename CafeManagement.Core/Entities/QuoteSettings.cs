namespace CafeManagement.Core.Entities;

public class QuoteSettings : BaseEntity
{
    public bool IsEnabled { get; set; } = true;
    public int IntervalMinutes { get; set; } = 5;
    public int DisplayDurationSeconds { get; set; } = 15;
    public string DisplayMode { get; set; } = "Random"; // Random or Sequential
}

