using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Authorization;
using Dapper;
using System.Data;
using System.Linq;
using System.Collections.Generic;
using Microsoft.AspNetCore.SignalR;
using backend.Models;
using backend.Data;
using backend.Hubs;
using System.Text;

namespace backend.Controllers;

[Authorize]
[ApiController]
[Route("api/[controller]")]
public class AttendanceMasterController : BaseController<AttendanceMasterController>
{
    private readonly DataBaseConnection _db;
    private readonly IHubContext<AttendanceHub> _hubContext;
    private readonly IHubContext<StaffSalaryHub> _hubContextSalary;
    private readonly backend.Services.IHashIdService _hashId;

    public AttendanceMasterController(DataBaseConnection db, IHubContext<AttendanceHub> hubContext, IHubContext<StaffSalaryHub> hubContextSalary, ILogger<AttendanceMasterController> logger, backend.Services.IHashIdService hashId)
        : base(logger)
    {
        _db = db;
        _hubContext = hubContext;
        _hubContextSalary = hubContextSalary;
        _hashId = hashId;
    }

    [HttpGet]
    public async Task<IActionResult> GetAttendance([FromQuery] string date, [FromQuery] string? orgId)
    {
        int finalOrgId = CurrentOrgId;
        if (!string.IsNullOrEmpty(orgId))
        {
            finalOrgId = _hashId.Decode(orgId);
        }
        if (!DateTime.TryParse(date, out var parsedDate))
            return BadRequest(new { message = "Invalid date format. Use YYYY-MM-DD." });

        try
        {
            using var conn = _db.CreateConnection();
            var attendanceList = await conn.QueryAsync<EmpAttendanceRecord>(
                "sp_GetStaffAttendance", 
                new { OrganizationId = finalOrgId, Date = parsedDate.Date },
                commandType: CommandType.StoredProcedure
            );

            if (UserRole == "User")
            {
                var currentUserId = CurrentUserId;
                var currentEmpId = await conn.ExecuteScalarAsync<int>("sp_GetEmployeeIdByUserId", new { UserId = currentUserId, OrganizationId = finalOrgId }, commandType: CommandType.StoredProcedure);
                attendanceList = attendanceList.Where(a => a.EmployeeId == currentEmpId).ToList();
            }

            return Ok(attendanceList);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error fetching attendance");
            return StatusCode(500, new { message = "Failed to fetch attendance.", details = ex.Message });
        }
    }

    [HttpPost]
    public async Task<IActionResult> SaveAttendanceRecord([FromQuery] string? orgId, [FromBody] UpsertEmpAttendanceRequest request)
    {
        int finalOrgId = CurrentOrgId;
        if (!string.IsNullOrEmpty(orgId))
        {
            finalOrgId = _hashId.Decode(orgId);
        }
        
        if (UserRole == "User")
            return Forbid("Standard users cannot modify attendance records.");

        var userId = CurrentUserId;
        try
        {
            using var conn = _db.CreateConnection();
            _logger.LogInformation("[AttendanceMaster] Saving single record for EmployeeId={EmpId}, Date={Date}, FN={FN}, AN={AN}", request.EmployeeId, request.AttendanceDate.Date, request.FN, request.AN);
            await conn.ExecuteAsync(
                "sp_UpsertStaffAttendance",
                new
                {
                    OrganizationId = finalOrgId,
                    Date = request.AttendanceDate.Date,
                    EmployeeId = request.EmployeeId,
                    FH = request.FN,
                    SH = request.AN,
                    UserId = userId
                },
                commandType: CommandType.StoredProcedure
            );
            // Notify Salary Hub for real-time calculation refresh
            var orgHashId = _hashId.Encode(finalOrgId);
            await _hubContextSalary.Clients.Group($"Org_{orgHashId}").SendAsync("ReceiveAttendanceUpdate");

            _logger.LogInformation("[AttendanceMaster] Successfully updated attendance for EmployeeId={EmpId}", request.EmployeeId);
            return Ok(new { message = "Attendance record updated." });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error saving attendance record");
            return StatusCode(500, new { message = "Failed to save attendance.", details = ex.Message });
        }
    }

    [HttpPost("bulk")]
    public async Task<IActionResult> BulkSaveAttendance([FromQuery] string? orgId, [FromBody] BulkUpsertEmpAttendanceRequest request)
    {
        int finalOrgId = CurrentOrgId;
        if (!string.IsNullOrEmpty(orgId))
        {
            finalOrgId = _hashId.Decode(orgId);
        }
        
        if (UserRole == "User")
            return Forbid("Standard users cannot bulk modify attendance records.");

        var userId = CurrentUserId;
        
        if (request.Records == null || !request.Records.Any())
            return BadRequest(new { message = "No records to save." });

        try
        {
            _logger.LogInformation("[AttendanceMaster] Bulk saving {Count} records for Date={Date}", request.Records.Count, request.AttendanceDate.Date);
            using var conn = _db.CreateConnection();
            foreach (var record in request.Records)
            {
                await conn.ExecuteAsync(
                    "sp_UpsertStaffAttendance",
                    new
                    {
                        OrganizationId = finalOrgId,
                        Date = request.AttendanceDate.Date,
                        EmployeeId = record.EmployeeId,
                        FH = record.FN,
                        SH = record.AN,
                        UserId = userId
                    },
                    commandType: CommandType.StoredProcedure
                );
            }
            
            // Broadcast real-time update (group name uses hash string to match frontend)
            var orgHashId = _hashId.Encode(finalOrgId);
            await _hubContext.Clients.Group($"Org_{orgHashId}").SendAsync("AttendanceChanged", new { 
                action = "BulkUpdate",
                date = request.AttendanceDate.Date
            });

            // Notify Salary Hub
            await _hubContextSalary.Clients.Group($"Org_{orgHashId}").SendAsync("ReceiveAttendanceUpdate");

            _logger.LogInformation("[AttendanceMaster] Bulk attendance saved successfully for {Count} employees.", request.Records.Count);
            return Ok(new { message = $"Bulk attendance saved successfully for {request.Records.Count} employees." });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error saving bulk attendance");
            return StatusCode(500, new { message = "Failed to save bulk attendance.", details = ex.Message });
        }
    }

    [HttpGet("status")]
    public async Task<IActionResult> GetAttendanceStatus([FromQuery] int employeeId)
    {
        var orgId = CurrentOrgId;
        try
        {
            using var conn = _db.CreateConnection();
            var status = await conn.QueryFirstOrDefaultAsync<dynamic>(
                @"SELECT sa.* FROM StaffAttendance sa 
                  JOIN AttendanceMaster am ON sa.AttendanceSettingId = am.AttendanceSettingId
                  WHERE sa.EmployeeId = @EmployeeId AND am.Date = @Today AND am.OrganizationId = @OrgId",
                new { EmployeeId = employeeId, Today = DateTime.Today, OrgId = orgId }
            );

            if (status == null)
                return Ok(new { isScheduled = true, status = "ReadyToPunchIn" });
            
            if (status.FH > 0 && status.SH > 0)
                return Ok(new { isScheduled = true, status = "ShiftCompleted" });
            
            if (status.FH > 0)
                return Ok(new { isScheduled = true, status = "ReadyToPunchOut" });

            return Ok(new { isScheduled = true, status = "ReadyToPunchIn" });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error fetching attendance status");
            return StatusCode(500, new { message = "Failed to fetch status." });
        }
    }

    [HttpGet("lock-status")]
    public async Task<IActionResult> GetMonthlyLockStatus([FromQuery] string? orgId, [FromQuery] byte month, [FromQuery] int year)
    {
        int finalOrgId = CurrentOrgId;
        if (!string.IsNullOrEmpty(orgId))
        {
            finalOrgId = _hashId.Decode(orgId);
        }

        try
        {
            using var conn = _db.CreateConnection();
            var status = await conn.QueryFirstOrDefaultAsync<MonthlyAttendanceMaster>(
                "sp_GetMonthlyAttendanceStatus",
                new { OrganizationId = finalOrgId, Month = month, Year = year },
                commandType: CommandType.StoredProcedure
            );
            return Ok(status ?? new MonthlyAttendanceMaster { IsFinalized = false });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error fetching lock status");
            return StatusCode(500, new { message = "Failed to fetch lock status." });
        }
    }

    [HttpPost("finalize")]
    public async Task<IActionResult> FinalizeMonthlyAttendance([FromQuery] string? orgId, [FromBody] FinalizeAttendanceRequest req)
    {
        int finalOrgId = CurrentOrgId;
        if (!string.IsNullOrEmpty(orgId))
        {
            finalOrgId = _hashId.Decode(orgId);
        }

        var userId = CurrentUserId;
        try
        {
            using var conn = _db.CreateConnection();
            await conn.ExecuteAsync(
                "sp_FinalizeMonthlyAttendance",
                new
                {
                    OrganizationId = finalOrgId,
                    SalaryYearId = req.SalaryYearId,
                    Month = req.Month,
                    Year = req.Year,
                    IsFinalized = req.IsFinalized,
                    UpdatedBy = userId
                },
                commandType: CommandType.StoredProcedure
            );

            // Notify Frontend via SignalR
            var orgHashId = _hashId.Encode(finalOrgId);
            await _hubContext.Clients.Group($"Org_{orgHashId}").SendAsync("AttendanceLockChanged", new {
                month = req.Month,
                year = req.Year,
                isFinalized = req.IsFinalized
            });

            return Ok(new { message = req.IsFinalized ? "Attendance locked successfully." : "Attendance unlocked successfully." });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error finalizing attendance");
            return StatusCode(500, new { message = "Failed to finalize attendance.", details = ex.Message });
        }
    }

    [HttpGet("unentered-days-check")]
    public async Task<IActionResult> CheckUnenteredDays([FromQuery] string? orgId, [FromQuery] byte month, [FromQuery] int year)
    {
        int finalOrgId = CurrentOrgId;
        if (!string.IsNullOrEmpty(orgId)) finalOrgId = _hashId.Decode(orgId);

        try
        {
            using var conn = _db.CreateConnection();
            var daysWithRecords = await conn.ExecuteScalarAsync<int>(
                "SELECT COUNT(DISTINCT Date) FROM AttendanceMaster WHERE OrganizationId = @OrgId AND MONTH(Date) = @Month AND YEAR(Date) = @Year",
                new { OrgId = finalOrgId, Month = month, Year = year }
            );

            // Calculate max eligible days based on employee joining/exit dates
            var maxEligibleDays = await conn.ExecuteScalarAsync<int>(
                @"DECLARE @MonthStart DATE = DATEFROMPARTS(@Year, @Month, 1);
                  DECLARE @MonthEnd DATE = EOMONTH(@MonthStart);
                  SELECT ISNULL(MAX(DATEDIFF(DAY, 
                      CASE WHEN joining_date > @MonthStart THEN joining_date ELSE @MonthStart END, 
                      CASE WHEN date_of_exit IS NOT NULL AND date_of_exit < @MonthEnd THEN date_of_exit ELSE @MonthEnd END
                  ) + 1), DAY(EOMONTH(@MonthStart))) 
                  FROM employees 
                  WHERE organization_id = @OrgId 
                    AND (status = 'Active' OR (date_of_exit IS NOT NULL AND date_of_exit >= @MonthStart))
                    AND (joining_date IS NULL OR joining_date <= @MonthEnd)",
                new { OrgId = finalOrgId, Month = month, Year = year }
            );

            int daysInMonth = DateTime.DaysInMonth(year, month);
            if (maxEligibleDays == 0) maxEligibleDays = daysInMonth; // fallback
            
            bool hasUnenteredDays = daysWithRecords < maxEligibleDays;

            return Ok(new { hasUnenteredDays = hasUnenteredDays, daysWithRecords = daysWithRecords, totalDays = maxEligibleDays });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error checking unentered days");
            return StatusCode(500, new { message = "Failed to check unentered days." });
        }
    }

    // Leave Types removed from this controller as per cleaning request
}
