namespace backend.Models;

// ── Attendance Data Record (per-employee) ────────────────────────────────────────

public class EmpAttendanceRecord
{
    public long Id { get; set; }
    public int OrganizationId { get; set; }
    public DateTime Date { get; set; }
    public int EmployeeId { get; set; }
    public string? FN { get; set; }  // Forenoon: P, A, CL, SL, H, WF…
    public string? AN { get; set; }  // Afternoon
    public int? CreatedBy { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }

    // Navigation (returned by sp_GetAttendanceByDate)
    public string? EmployeeName { get; set; }
    public string? EmployeeCode { get; set; }
    public string? Designation { get; set; }
    public string? Department { get; set; }
    public string? ProfilePictureUrl { get; set; } // NEW: For profile image rendering
    public DateTime? JoiningDate { get; set; }
    public DateTime? DateOfExit { get; set; }
    public string? CalculatedStatus { get; set; }
}

// ── Request DTOs ───────────────────────────────────────────────────────────────

public class UpsertEmpAttendanceRequest
{
    public int EmployeeId { get; set; }
    public DateTime AttendanceDate { get; set; }
    public string? FN { get; set; }
    public string? AN { get; set; }
}

public class BulkUpsertEmpAttendanceRequest
{
    public DateTime AttendanceDate { get; set; }
    public List<UpsertEmpAttendanceRequest> Records { get; set; } = [];
}
