using System;
using System.Collections.Generic;

namespace backend.Models;

public enum PeriodType : byte
{
    FullDay = 1,
    FirstHalf = 2,  // Forenoon (FH)
    SecondHalf = 3  // Afternoon (SH)
}

public class LeaveRequest
{
    public int LeaveRequestId { get; set; }
    public int EmployeeId { get; set; }
    public byte LeaveTypeId { get; set; }
    public DateTime RequestDate { get; set; }
    
    public DateTime StartDate { get; set; }
    public PeriodType StartPeriod { get; set; }
    public DateTime EndDate { get; set; }
    public PeriodType EndPeriod { get; set; }
    
    public bool IsHourly { get; set; }
    public TimeSpan? FromTime { get; set; }
    public TimeSpan? ToTime { get; set; }
    
    public decimal TotalDays { get; set; }
    public string Status { get; set; } = "Pending";
    public int? ApprovedByEmployeeId { get; set; }
    public DateTime? ApprovalDateTime { get; set; }
    public string? Reason { get; set; }
    public string? ManagerRemarks { get; set; }
    
    public int CreatedBy { get; set; }
    public DateTime CreatedAt { get; set; }
}

public class EmployeeLeaveBalance
{
    public int BalanceId { get; set; }
    public byte LeaveTypeId { get; set; }
    public string LeaveTypeName { get; set; } = string.Empty;
    public decimal AllocatedCredits { get; set; }
    public decimal UsedCredits { get; set; }
    public decimal AvailableCredits { get; set; }
}

public class UserNotification
{
    public long NotificationId { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
    public string? ActionUrl { get; set; }
    public DateTime CreatedAt { get; set; }
}

public class MyLeaveRequestDto
{
    public int LeaveRequestId { get; set; }
    public byte LeaveTypeId { get; set; }
    public string LeaveTypeName { get; set; } = string.Empty;
    public DateTime RequestDate { get; set; }
    public DateTime StartDate { get; set; }
    public byte StartPeriod { get; set; }
    public DateTime EndDate { get; set; }
    public byte EndPeriod { get; set; }
    public bool IsHourly { get; set; }
    public TimeSpan? FromTime { get; set; }
    public TimeSpan? ToTime { get; set; }
    public decimal TotalDays { get; set; }
    public string Status { get; set; } = string.Empty;
    public string? Reason { get; set; }
    public string? ManagerRemarks { get; set; }
}

// --- DTOs for API Requests ---

public class ApplyLeaveDto
{
    public byte LeaveTypeId { get; set; }
    public DateTime StartDate { get; set; }
    public PeriodType StartPeriod { get; set; }
    public DateTime EndDate { get; set; }
    public PeriodType EndPeriod { get; set; }
    public bool IsHourly { get; set; }
    public string? FromTime { get; set; } // "HH:mm" format
    public string? ToTime { get; set; }   // "HH:mm" format
    public string Reason { get; set; } = string.Empty;
}

public class UpdateLeaveStatusDto
{
    public int LeaveRequestId { get; set; }
    public string Status { get; set; } = "Approved"; // "Approved" or "Rejected"
    public string? ManagerRemarks { get; set; }
}

public class MarkNotificationReadDto
{
    public long NotificationId { get; set; }
}

public class UpdateBalanceDto
{
    public int EmployeeId { get; set; }
    public byte LeaveTypeId { get; set; }
    public int Year { get; set; }
    public decimal AllocatedCredits { get; set; }
}

public class PendingApprovalDto
{
    public int LeaveRequestId { get; set; }
    public int EmployeeId { get; set; }
    public string EmployeeName { get; set; } = string.Empty;
    public string? EmployeeCode { get; set; }
    public string? ProfilePictureUrl { get; set; }
    public byte LeaveTypeId { get; set; }
    public string LeaveTypeName { get; set; } = string.Empty;
    public DateTime StartDate { get; set; }
    public byte StartPeriod { get; set; }
    public DateTime EndDate { get; set; }
    public byte EndPeriod { get; set; }
    public bool IsHourly { get; set; }
    public TimeSpan? FromTime { get; set; }
    public TimeSpan? ToTime { get; set; }
    public decimal TotalDays { get; set; }
    public string? Reason { get; set; }
    public string Status { get; set; } = "Pending";
    public DateTime RequestDate { get; set; }
}

