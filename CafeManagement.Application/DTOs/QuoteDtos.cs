namespace CafeManagement.Application.DTOs;

public class QuoteDto
{
    public int Id { get; set; }
    public string Text { get; set; } = string.Empty;
    public string? Author { get; set; }
    public string? Category { get; set; }
    public bool IsActive { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

public class SaveQuoteRequest
{
    public string Text { get; set; } = string.Empty;
    public string? Author { get; set; }
    public string? Category { get; set; }
    public bool IsActive { get; set; } = true;
}

public class QuoteSettingsDto
{
    public bool IsEnabled { get; set; } = true;
    public int IntervalMinutes { get; set; } = 5;
    public int DisplayDurationSeconds { get; set; } = 15;
    public string DisplayMode { get; set; } = "Random";
    public DateTime UpdatedAt { get; set; }
}

public class SaveQuoteSettingsRequest
{
    public bool IsEnabled { get; set; } = true;
    public int IntervalMinutes { get; set; } = 5;
    public int DisplayDurationSeconds { get; set; } = 15;
    public string DisplayMode { get; set; } = "Random";
}

public class BroadcastQuoteRequest
{
    public int? QuoteId { get; set; }
    public string? CustomText { get; set; }
    public string? CustomAuthor { get; set; }
    public int? DisplayDurationSeconds { get; set; }
}

