namespace CafeManagement.Application.DTOs;

public class UpdateDailyTimePolicyRequest
{
    public int DailyLimitMinutes { get; set; }
}

public class TimeSessionDto
{
    public int SessionId { get; set; }
    public int? UserId { get; set; }
    public string Username { get; set; } = "Tamu";
    public int ClientId { get; set; }
    public string ClientName { get; set; } = "Tidak diketahui";
    public DateTime StartTime { get; set; }
    public DateTime? EndTime { get; set; }
    public int DurationMinutes { get; set; }
    public string Status { get; set; } = string.Empty;
}

public class TimeAdjustmentLogDto
{
    public int Id { get; set; }
    public int? UserId { get; set; }
    public string Username { get; set; } = string.Empty;
    public int PreviousMinutes { get; set; }
    public int AdjustmentMinutes { get; set; }
    public int NewMinutes { get; set; }
    public string Source { get; set; } = string.Empty;
    public DateTime Timestamp { get; set; }
}

public class PagedResultDto<T>
{
    public List<T> Items { get; set; } = new();
    public int Page { get; set; }
    public int PageSize { get; set; }
    public int TotalCount { get; set; }
}