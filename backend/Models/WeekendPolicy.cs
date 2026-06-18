using System;

namespace backend.Models;

public class WeekendPattern
{
    public int PatternId { get; set; }
    public string PatternName { get; set; } = string.Empty;
    public int SatWeekMask { get; set; }
    public int SunWeekMask { get; set; }
    public bool IsSatHalfDay { get; set; }
    public bool IsSunHalfDay { get; set; }
}

public class OrganizationWeekendPolicy
{
    public int Id { get; set; }
    public int OrganizationId { get; set; }
    public int PatternId { get; set; }
    public string PatternName { get; set; } = string.Empty;
    public int SatWeekMask { get; set; }
    public int SunWeekMask { get; set; }
    public bool IsSatHalfDay { get; set; }
    public DateTime EffectiveFrom { get; set; }
}

public class UpsertWeekendPolicyRequest
{
    public int OrganizationId { get; set; }
    public int PatternId { get; set; }
}
