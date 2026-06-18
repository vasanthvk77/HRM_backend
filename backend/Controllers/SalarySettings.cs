using Dapper;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Data;
using backend.Models;
using backend.Data;
using backend.Hubs;
using backend.Services;
using Microsoft.AspNetCore.SignalR;

namespace backend.Controllers;

[Authorize]
[ApiController]
[Route("api/[controller]")]
public class SalarySettingsController : BaseController<SalarySettingsController>
{
    private readonly DataBaseConnection _db;
    private readonly IHubContext<SalarySettingsHub> _hubContext;
    private readonly IHubContext<StaffSalaryHub> _hubContextSalary;
    private readonly IHashIdService _hashId;

    public SalarySettingsController(DataBaseConnection db, ILogger<SalarySettingsController> logger, IHubContext<SalarySettingsHub> hubContext, IHubContext<StaffSalaryHub> hubContextSalary, IHashIdService hashId)
        : base(logger)
    {
        _db = db;
        _hubContext = hubContext;
        _hubContextSalary = hubContextSalary;
        _hashId = hashId;
    }

    private async Task<bool> ValidateEmployeeOrganization(IDbConnection conn, int employeeId, int orgId)
    {
        return await conn.ExecuteScalarAsync<bool>(
            "SELECT 1 FROM employees WHERE id = @Id AND organization_id = @OrgId",
            new { Id = employeeId, OrgId = orgId }
        );
    }

    private async Task<bool> ValidateSalaryYearOrganization(IDbConnection conn, int salaryYearId, int orgId)
    {
        return await conn.ExecuteScalarAsync<bool>(
            "SELECT 1 FROM SalaryYear WHERE SalaryYearId = @Id AND OrganizationID = @OrgId",
            new { Id = salaryYearId, OrgId = orgId }
        );
    }

    [Authorize(Roles = "Admin, SuperAdmin")]
    [HttpPost("SaveSalarySettings")]
    public async Task<IActionResult> SaveSalarySettings([FromQuery] string? orgId, [FromBody] SalarySettings settings)
    {
        try
        {
            int finalOrgId = CurrentOrgId;
            if (IsSuperAdmin && !string.IsNullOrEmpty(orgId))
                finalOrgId = _hashId.Decode(orgId);

            using var conn = _db.CreateConnection();
            
            // Security: Ensure employee belongs to the organization
            if (!await ValidateEmployeeOrganization(conn, settings.EmployeeId, finalOrgId))
                return BadRequest("The specified employee does not belong to your organization.");

            // Security: Ensure salary year belongs to the organization
            if (!await ValidateSalaryYearOrganization(conn, settings.SalaryYearId, finalOrgId))
                return BadRequest("The specified salary year is invalid for your organization.");

            await conn.ExecuteAsync("sp_InsertSalarySettings", new
            {
                OrganizationId = finalOrgId,
                settings.SalaryYearId,
                settings.EmployeeId,
                settings.BasicPay,
                CreatedBy = CurrentUserId,
                CreatedDateTime = DateTime.Now
            }, commandType: CommandType.StoredProcedure);

            var orgHash = _hashId.Encode(finalOrgId);
            await _hubContext.Clients.Group($"Org_{orgHash}").SendAsync("ReceiveSalarySettingsUpdate", "Added");
            
            // Notify Salary Hub
            await _hubContextSalary.Clients.Group($"Org_{orgHash}").SendAsync("ReceiveAttendanceUpdate");

            return Ok(new { message = "Salary settings saved successfully." });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error saving Salary Settings");
            return StatusCode(500, ex.Message);
        }
    }

    [Authorize(Roles = "Admin, SuperAdmin")]
    [HttpPut("UpdateSalarySettings")]
    public async Task<IActionResult> UpdateSalarySettings([FromQuery] string? orgId, [FromBody] SalarySettings settings)
    {
        try
        {
            int finalOrgId = CurrentOrgId;
            if (IsSuperAdmin && !string.IsNullOrEmpty(orgId))
                finalOrgId = _hashId.Decode(orgId);

            using var conn = _db.CreateConnection();
            
            // Security: Ensure employee belongs to the organization
            if (!await ValidateEmployeeOrganization(conn, settings.EmployeeId, finalOrgId))
                return BadRequest("The specified employee does not belong to your organization.");

            // Security: Ensure salary year belongs to the organization
            if (!await ValidateSalaryYearOrganization(conn, settings.SalaryYearId, finalOrgId))
                return BadRequest("The specified salary year is invalid for your organization.");

            await conn.ExecuteAsync("sp_UpdateSalarySettings", new
            {
                settings.SSId,
                OrganizationId = finalOrgId,
                settings.SalaryYearId,
                settings.EmployeeId,
                settings.BasicPay,
                UpdatedBy = CurrentUserId,
                UpdatedDateTime = DateTime.Now
            }, commandType: CommandType.StoredProcedure);

            var orgHash = _hashId.Encode(finalOrgId);
            await _hubContext.Clients.Group($"Org_{orgHash}").SendAsync("ReceiveSalarySettingsUpdate", "Updated");
            
            // Notify Salary Hub
            await _hubContextSalary.Clients.Group($"Org_{orgHash}").SendAsync("ReceiveAttendanceUpdate");

            return Ok(new { message = "Salary settings updated successfully." });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error updating Salary Settings");
            return StatusCode(500, ex.Message);
        }
    }

    [HttpGet("GetSalarySettings")]
    public async Task<IActionResult> GetSalarySettings([FromQuery] string orgId, [FromQuery] string salaryYearId)
    {
        try
        {
            int finalOrgId = _hashId.Decode(orgId);
            int finalSalaryYearId = _hashId.Decode(salaryYearId);

            // Security check for non-SuperAdmin users trying to access other organization data
            if (!IsSuperAdmin && finalOrgId != CurrentOrgId)
                return Forbid("You do not have permission to view salary settings for another organization.");

            using var conn = _db.CreateConnection();
            
            if (UserRole == "User")
            {
                var employeeId = await conn.ExecuteScalarAsync<int?>(
                    "sp_GetEmployeeIdByUserId",
                    new { UserId = CurrentUserId, OrganizationId = finalOrgId },
                    commandType: CommandType.StoredProcedure
                );
                
                if (!employeeId.HasValue || employeeId.Value == 0)
                {
                    return Ok(new List<SalarySettings>());
                }

                var results = await conn.QueryAsync<SalarySettings>("sp_GetSalarySettingsByEmpId", new 
                { 
                    OrganizationId = finalOrgId, 
                    SalaryYearId = finalSalaryYearId,
                    EmployeeId = employeeId.Value
                }, commandType: CommandType.StoredProcedure);

                return Ok(results);
            }
            else
            {
                var results = await conn.QueryAsync<SalarySettings>("sp_GetSalarySettings", new 
                { 
                    OrganizationId = finalOrgId, 
                    SalaryYearId = finalSalaryYearId 
                }, commandType: CommandType.StoredProcedure);

                return Ok(results);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error fetching Salary Settings");
            return StatusCode(500, ex.Message);
        }
    }

    [Authorize(Roles = "Admin, SuperAdmin")]
    [HttpDelete("DeleteSalarySettings")]
    public async Task<IActionResult> DeleteSalarySettings([FromQuery] string ssid, [FromQuery] string orgId)
    {
        try
        {
            int finalSSId = _hashId.Decode(ssid);
            int finalOrgId = _hashId.Decode(orgId);

            // Security check for non-SuperAdmin users trying to delete from other organizations
            if (!IsSuperAdmin && finalOrgId != CurrentOrgId)
                return Forbid("You do not have permission to delete salary settings for another organization.");

            using var conn = _db.CreateConnection();
            
            // Additionally verify the record belongs to the organization BEFORE deleting
            var recordExists = await conn.ExecuteScalarAsync<bool>(
                "SELECT 1 FROM SalarySettings WHERE SSId = @SSId AND OrganizationId = @OrgId",
                new { SSId = finalSSId, OrgId = finalOrgId });

            if (!recordExists)
                return BadRequest("The salary record either does not exist or does not belong to the specified organization.");

            await conn.ExecuteAsync("sp_DeleteSalarySettings", new { SSId = finalSSId }, commandType: CommandType.StoredProcedure);

            var orgHash = _hashId.Encode(finalOrgId);
            await _hubContext.Clients.Group($"Org_{orgHash}").SendAsync("ReceiveSalarySettingsUpdate", "Deleted");
            
            // Notify Salary Hub
            await _hubContextSalary.Clients.Group($"Org_{orgHash}").SendAsync("ReceiveAttendanceUpdate");

            return Ok(new { message = "Salary settings deleted successfully." });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error deleting Salary Settings");
            return StatusCode(500, ex.Message);
        }
    }
}
