using System;

namespace backend.Models;

public class OrganizationCalendarSettings
{
    public int Id { get; set; }
    public int OrganizationId { get; set; }

    public byte? AcademicStartMonth { get; set; }
    public byte? AcademicStartDay { get; set; }
    public byte? AcademicEndMonth { get; set; }
    public byte? AcademicEndDay { get; set; }

    public byte? SalaryStartDay { get; set; }
    public byte? SalaryEndDay { get; set; }

    public string? DefaultLeaveQuotaCycle { get; set; }
    public decimal? DefaultLeaveDays { get; set; }
    public string? LeaveEffectRule { get; set; }
    public int? MaxLeaveDaysPerMonth { get; set; }

    public int? CreatedById { get; set; }
    public string? CreatedByName { get; set; }
    public DateTime? CreatedAt { get; set; }

    public int? UpdatedById { get; set; }
    public string? UpdatedByName { get; set; }
    public DateTime? UpdatedAt { get; set; }
}

public class UpsertCalendarSettingsRequest
{
    public int OrganizationId { get; set; }
    public byte AcademicStartMonth { get; set; }
    public byte AcademicStartDay { get; set; }
    public byte AcademicEndMonth { get; set; }
    public byte AcademicEndDay { get; set; }
    public byte SalaryStartDay { get; set; }
    public byte SalaryEndDay { get; set; }
    
    public string DefaultLeaveQuotaCycle { get; set; } = "Monthly";
    public decimal DefaultLeaveDays { get; set; } = 12.00m;
    public string LeaveEffectRule { get; set; } = "OnRequestedDate";
    public int? MaxLeaveDaysPerMonth { get; set; }
}
