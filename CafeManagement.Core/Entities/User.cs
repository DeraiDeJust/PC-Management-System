using CafeManagement.Core.Enums;

namespace CafeManagement.Core.Entities;

public class User : BaseEntity
{
    public string Username { get; set; } = string.Empty;
    public string PasswordHash { get; set; } = string.Empty;
    public string? PlainPassword { get; set; }
    public string Email { get; set; } = string.Empty;
    public string? PhoneNumber { get; set; }
    public string? Profession { get; set; }
    public string? Education { get; set; }
    public string? Gender { get; set; }
    public UserRole Role { get; set; }
    public decimal Balance { get; set; } = 0.00m;
    public int AvailableMinutes { get; set; } = 0;
    public DateTime? LastDailyResetDate { get; set; }
    public DateTime? LastLoginTime { get; set; }
    public bool IsActive { get; set; } = true;

    public virtual ICollection<Session> Sessions { get; set; } = new List<Session>();
    public virtual ICollection<UsageLog> UsageLogs { get; set; } = new List<UsageLog>();
}