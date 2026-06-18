using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.Authorization;
using Dapper;
using System.Data;
using System.Linq;
using System.Collections.Generic;
using backend.Models;
using backend.Data;
using backend.Hubs;

namespace backend.Controllers;

// Forced restart to apply migrations v2
[Authorize]
[ApiController]
[Route("api/[controller]")]
public class ShiftAssignmentsController : BaseController<ShiftAssignmentsController>
{
    private readonly DataBaseConnection _dataBaseConnection;
    private readonly IHubContext<EmployeesHub> _hubContext;

    public ShiftAssignmentsController(DataBaseConnection dataBaseConnection, IHubContext<EmployeesHub> hubContext, ILogger<ShiftAssignmentsController> logger)
        : base(logger)
    {
        _dataBaseConnection = dataBaseConnection;
        _hubContext = hubContext;
    }



    [HttpGet("templates")]
    public async Task<IActionResult> GetShiftTemplates()
    {
        var resolvedOrgId = CurrentOrgId;
        try
        {
            using var conn = _dataBaseConnection.CreateConnection();
            var templates = await conn.QueryAsync<ShiftTemplate>(
                "sp_GetShiftTemplates",
                new { OrganizationId = resolvedOrgId },
                commandType: CommandType.StoredProcedure
            );
            return Ok(templates);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error fetching shift templates");
            return StatusCode(500, ex.Message);
        }
    }

    [HttpPost("templates")]
    public async Task<IActionResult> CreateShiftTemplate([FromBody] ShiftTemplate template)
    {
        if (UserRole == "User") return Forbid("Standard users cannot create shift templates.");
        var resolvedOrgId = CurrentOrgId;
        try
        {
            using var conn = _dataBaseConnection.CreateConnection();
            var parameters = new
            {
                Id = 0,
                OrganizationId = resolvedOrgId,
                template.ShiftName,
                template.ShiftType,
                template.StartTime,
                template.EndTime,
                template.UnpaidBreak,
                template.TotalShiftHours,
                template.EarliestPunchIn,
                template.LatestPunchOut,
                template.LateGracePeriod,
                template.EarlyGracePeriod,
                CreatedBy = CurrentUserId,
                LastUpdatedBy = CurrentUserId
            };

            var id = await conn.ExecuteScalarAsync<int>(
                "sp_UpsertShiftTemplate", 
                parameters, 
                commandType: CommandType.StoredProcedure
            );
            template.Id = id;
            template.OrganizationId = resolvedOrgId;

            // SignalR Notification
            await _hubContext.Clients.Group($"Org_{resolvedOrgId}").SendAsync("ShiftTemplateUpdated", new { Action = "Create", Data = template });
            
            return Ok(template);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error creating shift template");
            return StatusCode(500, ex.Message);
        }
    }

    [HttpPut("templates/{id}")]
    public async Task<IActionResult> UpdateShiftTemplate(int id, [FromBody] ShiftTemplate template)
    {
        if (UserRole == "User") return Forbid("Standard users cannot update shift templates.");
        var resolvedOrgId = CurrentOrgId;
        try
        {
            using var conn = _dataBaseConnection.CreateConnection();
            var parameters = new
            {
                Id = id,
                OrganizationId = resolvedOrgId,
                template.ShiftName,
                template.ShiftType,
                template.StartTime,
                template.EndTime,
                template.UnpaidBreak,
                template.TotalShiftHours,
                template.EarliestPunchIn,
                template.LatestPunchOut,
                template.LateGracePeriod,
                template.EarlyGracePeriod,
                LastUpdatedBy = CurrentUserId
            };

            await conn.ExecuteAsync(
                "sp_UpsertShiftTemplate", 
                parameters, 
                commandType: CommandType.StoredProcedure
            );
            template.Id = id;
            template.OrganizationId = resolvedOrgId;

            // SignalR Notification
            await _hubContext.Clients.Group($"Org_{resolvedOrgId}").SendAsync("ShiftTemplateUpdated", new { Action = "Update", Data = template });

            return Ok(template);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error updating shift template");
            return StatusCode(500, ex.Message);
        }
    }

    [HttpDelete("templates/{id}")]
    public async Task<IActionResult> DeleteShiftTemplate(int id)
    {
        if (UserRole == "User") return Forbid("Standard users cannot delete shift templates.");
        var resolvedOrgId = CurrentOrgId;
        try
        {
            using var conn = _dataBaseConnection.CreateConnection();
            await conn.ExecuteAsync(
                "sp_DeleteShiftTemplate",
                new { Id = id, OrganizationId = resolvedOrgId },
                commandType: CommandType.StoredProcedure
            );

            // SignalR Notification
            await _hubContext.Clients.Group($"Org_{resolvedOrgId}").SendAsync("ShiftTemplateUpdated", new { Action = "Delete", Id = id });

            return Ok(new { Message = "Template deleted" });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error deleting shift template");
            return StatusCode(500, ex.Message);
        }
    }

    // --- Shift Assignments ---

    [HttpGet]
    public async Task<IActionResult> GetShiftAssignments()
    {
        var resolvedOrgId = CurrentOrgId;
        try
        {
            using var conn = _dataBaseConnection.CreateConnection();
            var assignments = await conn.QueryAsync<ShiftAssignment>(
                "sp_GetShiftAssignments", 
                new { OrganizationId = resolvedOrgId },
                commandType: CommandType.StoredProcedure
            );

            if (UserRole == "User")
            {
                var currentUserId = CurrentUserId;
                var currentEmpId = await conn.ExecuteScalarAsync<int>("sp_GetEmployeeIdByUserId", new { UserId = currentUserId, OrganizationId = resolvedOrgId }, commandType: CommandType.StoredProcedure);
                assignments = assignments.Where(a => a.EmployeeId == currentEmpId).ToList();
            }

            return Ok(assignments);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error fetching shift assignments");
            return StatusCode(500, ex.Message);
        }
    }

    [HttpPost]
    public async Task<IActionResult> UpsertShiftAssignment([FromBody] ShiftAssignment assignment)
    {
        if (UserRole == "User") return Forbid("Standard users cannot assign shifts.");
        var resolvedOrgId = CurrentOrgId;
        try
        {
            using var conn = _dataBaseConnection.CreateConnection();
            var parameters = new
            {
                organization_id = resolvedOrgId,
                employee_id = assignment.EmployeeId,
                template_id = assignment.TemplateId,
                shift_name = assignment.ShiftName,
                shift_type = assignment.ShiftType,
                start_time = assignment.StartTime,
                end_time = assignment.EndTime,
                unpaid_break = assignment.UnpaidBreak,
                total_shift_hours = assignment.TotalShiftHours,
                earliest_punch_in = assignment.EarliestPunchIn,
                latest_punch_out = assignment.LatestPunchOut,
                late_grace_period = assignment.LateGracePeriod,
                early_grace_period = assignment.EarlyGracePeriod,
                work_days = assignment.WorkDays,
                start_date = assignment.StartDate,
                end_date = assignment.EndDate,
                assignment_type = assignment.AssignmentType,
                specific_dates = assignment.SpecificDates,
                remarks = assignment.Remarks,
                created_by = CurrentUserId,
                last_updated_by = CurrentUserId
            };

            await conn.ExecuteAsync(
                "sp_UpsertShiftAssignment", 
                parameters, 
                commandType: CommandType.StoredProcedure
            );

            // Fetch the assignment ID for linking
            var assignmentId = await conn.QueryFirstOrDefaultAsync<int>(
                "SELECT TOP 1 id FROM ShiftAssignments WHERE employee_id = @EmployeeId AND organization_id = @OrganizationId",
                new { assignment.EmployeeId, OrganizationId = resolvedOrgId }
            );
            assignment.Id = assignmentId;

            // The stored procedure sp_UpsertShiftAssignment now handles 
            // the real-time sync of schedules using sp_SyncEmployeeSchedules.

            // SignalR Notification
            await _hubContext.Clients.Group($"Org_{resolvedOrgId}").SendAsync("ShiftAssignmentUpdated", new { Action = "Assign", EmployeeId = assignment.EmployeeId });

            return Ok(new { Message = "Shift assigned successfully" });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error assigning shift");
            return StatusCode(500, ex.Message);
        }
    }

    [HttpGet("roster")]
    public async Task<IActionResult> GetMonthlyRosterFixed([FromQuery] string start, [FromQuery] string end)
    {
        var resolvedOrgId = CurrentOrgId;
        try
        {
            using var conn = _dataBaseConnection.CreateConnection();
            var roster = await conn.QueryAsync<EmployeeSchedule>(
                "sp_GetEmployeeSchedules",
                new { OrganizationId = resolvedOrgId, StartDate = start, EndDate = end },
                commandType: CommandType.StoredProcedure
            );

            if (UserRole == "User")
            {
                var currentUserId = CurrentUserId;
                var currentEmpId = await conn.ExecuteScalarAsync<int>("sp_GetEmployeeIdByUserId", new { UserId = currentUserId, OrganizationId = resolvedOrgId }, commandType: CommandType.StoredProcedure);
                roster = roster.Where(r => r.EmployeeId == currentEmpId).ToList();
            }

            return Ok(roster);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error fetching roster");
            return StatusCode(500, ex.Message);
        }
    }

    [HttpPost("schedule")]
    public async Task<IActionResult> UpsertDailySchedule([FromBody] EmployeeSchedule schedule)
    {
        if (UserRole == "User") return Forbid("Standard users cannot modify schedules.");
        var resolvedOrgId = CurrentOrgId;
        try
        {
            using var conn = _dataBaseConnection.CreateConnection();
            var parameters = new
            {
                OrganizationId = resolvedOrgId,
                schedule.EmployeeId,
                Date = schedule.Date.ToString("yyyy-MM-dd"),
                schedule.ShiftName,
                schedule.ShiftType,
                schedule.StartTime,
                schedule.EndTime,
                schedule.UnpaidBreak,
                schedule.TotalShiftHours,
                schedule.EarliestPunchIn,
                schedule.LatestPunchOut,
                schedule.LateGracePeriod,
                schedule.EarlyGracePeriod,
                IsOverride = true,
                SourceAssignmentId = schedule.SourceAssignmentId,
                CreatedBy = CurrentUserId,
                LastUpdatedBy = CurrentUserId
            };

            await conn.ExecuteAsync(
                "sp_UpsertEmployeeSchedule",
                parameters,
                commandType: CommandType.StoredProcedure
            );

            // SignalR Notification
            await _hubContext.Clients.Group($"Org_{resolvedOrgId}").SendAsync("ShiftAssignmentUpdated", new { Action = "ScheduleUpdate", EmployeeId = schedule.EmployeeId, Date = schedule.Date });

            return Ok(new { Message = "Daily schedule updated" });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error updating daily schedule");
            return StatusCode(500, ex.Message);
        }
    }


    [HttpDelete("schedule/{employeeId}")]
    public async Task<IActionResult> DeleteDailySchedule(int employeeId, [FromQuery] string date)
    {
        if (UserRole == "User") return Forbid("Standard users cannot delete schedules.");
        var resolvedOrgId = CurrentOrgId;
        try
        {
            if (!DateTime.TryParse(date, out var parsedDate))
            {
                return BadRequest("Invalid date format. Use yyyy-MM-dd");
            }

            using var conn = _dataBaseConnection.CreateConnection();
            
            // Delete the daily schedule for this specific date
            await conn.ExecuteAsync(
                "DELETE FROM EmployeeSchedules WHERE employee_id = @EmployeeId AND organization_id = @OrganizationId AND Date = @Date",
                new { EmployeeId = employeeId, OrganizationId = resolvedOrgId, Date = parsedDate.ToString("yyyy-MM-dd") }
            );

            // SignalR Notification
            await _hubContext.Clients.Group($"Org_{resolvedOrgId}").SendAsync("ShiftAssignmentUpdated", new { Action = "ScheduleDelete", EmployeeId = employeeId, Date = parsedDate });

            return Ok(new { Message = "Daily schedule removed" });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error deleting daily schedule");
            return StatusCode(500, ex.Message);
        }
    }

    [HttpDelete("employee/{employeeId}")]
    public async Task<IActionResult> RemoveShiftAssignment(int employeeId)
    {
        if (UserRole == "User") return Forbid("Standard users cannot remove assignments.");
        var resolvedOrgId = CurrentOrgId;
        try
        {
            using var conn = _dataBaseConnection.CreateConnection();
            
            // Delete daily schedules (except manual overrides)
            await conn.ExecuteAsync(
                "DELETE FROM EmployeeSchedules WHERE employee_id = @EmployeeId AND organization_id = @OrganizationId AND Date >= @Today AND is_override = 0",
                new { EmployeeId = employeeId, OrganizationId = resolvedOrgId, Today = DateTime.Today }
            );

            await conn.ExecuteAsync(
                "sp_DeleteShiftAssignment",
                new { employee_id = employeeId, organization_id = resolvedOrgId },
                commandType: CommandType.StoredProcedure
            );

            // SignalR Notification
            await _hubContext.Clients.Group($"Org_{resolvedOrgId}").SendAsync("ShiftAssignmentUpdated", new { Action = "Remove", EmployeeId = employeeId });

            return Ok(new { Message = "Assignment removed" });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error removing shift assignment");
            return StatusCode(500, ex.Message);
        }
    }
}
