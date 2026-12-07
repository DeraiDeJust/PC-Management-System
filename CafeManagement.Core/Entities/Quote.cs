namespace CafeManagement.Core.Entities;

public class Quote : BaseEntity
{
    public string Text { get; set; } = string.Empty;
    public string? Author { get; set; }
    public string? Category { get; set; }
    public bool IsActive { get; set; } = true;
}

