using CafeManagement.Core.Enums;

namespace CafeManagement.Core.Entities;

public class RestrictionRule : BaseEntity
{
    public RestrictionRuleType Type { get; set; }
    public string Value { get; set; } = string.Empty;
    public int? ClientId { get; set; }
    public bool IsEnabled { get; set; } = true;
    public int? CreatedByUserId { get; set; }
}