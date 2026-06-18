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
public class AllowancesController : BaseController<AllowancesController>
{
    private readonly DataBaseConnection _db;
    private readonly IHubContext<AllowancesHub> _hubContext;
    private readonly IHashIdService _hashId;

    public AllowancesController(DataBaseConnection db, ILogger<AllowancesController> logger, IHubContext<AllowancesHub> hubContext, IHashIdService hashId)
        : base(logger)
    {
        _db = db;
        _hubContext = hubContext;
        _hashId = hashId;
    }

    [HttpPost("SaveAllowance")]
    public async Task<IActionResult> SaveAllowance([FromQuery] string? orgId, [FromBody] Allowances allowances)
    {
        try
        {
            int finalOrgId = CurrentOrgId;
            if (!string.IsNullOrEmpty(orgId))
                finalOrgId = _hashId.Decode(orgId);
                
            using var conn = _db.CreateConnection();
            await conn.ExecuteAsync("sp_SaveAllowance", new
            {
                OrganizationID = finalOrgId,
                allowances.FullName,
                allowances.ShortName
            }, commandType: CommandType.StoredProcedure);

            var orgHash = _hashId.Encode(finalOrgId);
            await _hubContext.Clients.Group($"Org_{orgHash}").SendAsync("ReceiveAllowanceUpdate", "Added");

            return Ok(new { message = "Allowance saved successfully." });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error saving Allowance");
            return StatusCode(500, ex.Message);
        }
    }

    [HttpPut("UpdateAllowance")]
    public async Task<IActionResult> UpdateAllowance([FromQuery] string? orgId, [FromBody] Allowances allowances)
    {
        try
        {
            int finalOrgId = CurrentOrgId;
            if (!string.IsNullOrEmpty(orgId))
                finalOrgId = _hashId.Decode(orgId);
                
            using var conn = _db.CreateConnection();
            await conn.ExecuteAsync("sp_UpdateAllowance", new
            {
                allowances.AllowencesId,
                OrganizationID = finalOrgId,
                allowances.FullName,
                allowances.ShortName
            }, commandType: CommandType.StoredProcedure);

            var orgHash = _hashId.Encode(finalOrgId);
            await _hubContext.Clients.Group($"Org_{orgHash}").SendAsync("ReceiveAllowanceUpdate", "Updated");

            return Ok(new { message = "Allowance updated successfully." });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error updating Allowance");
            return StatusCode(500, ex.Message);
        }
    }

    [HttpGet("GetAllowanceByOrgId")]
    public async Task<IActionResult> GetAllowanceByOrgId([FromQuery] string orgId)
    {
        try
        {
            int finalOrgId = _hashId.Decode(orgId);
            using var conn = _db.CreateConnection();
            var allowances = await conn.QueryAsync<Allowances>("sp_GetAllowanceByOrgId", new { OrganizationID = finalOrgId }, commandType: CommandType.StoredProcedure);
            return Ok(allowances);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error fetching Allowance by OrgId");
            return StatusCode(500, ex.Message);
        }
    }

    [HttpGet("GetAllowanceById")]
    public async Task<IActionResult> GetAllowanceById(int allowanceId)
    {
        try
        {
            using var conn = _db.CreateConnection();
            var allowances = await conn.QueryFirstOrDefaultAsync<Allowances>("sp_GetAllowanceById", new { AllowencesId = allowanceId }, commandType: CommandType.StoredProcedure);
            return Ok(allowances);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error fetching Allowance by Id");
            return StatusCode(500, ex.Message);
        }
    }

    [HttpDelete("DeleteAllowance")]
    public async Task<IActionResult> DeleteAllowance(int allowanceId, [FromQuery] string orgId)
    {
        try
        {
            int finalOrgId = _hashId.Decode(orgId);
            using var conn = _db.CreateConnection();
            await conn.ExecuteAsync("sp_DeleteAllowance", new { AllowencesId = allowanceId }, commandType: CommandType.StoredProcedure);

            await _hubContext.Clients.Group($"Org_{orgId}").SendAsync("ReceiveAllowanceUpdate", "Deleted");

            return Ok(new { message = "Allowance deleted successfully." });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error deleting Allowance");
            return StatusCode(500, ex.Message);
        }
    }
}

// ── STAFF ALLOWANCE CONTROLLER ──────────────────────────────────────────────

[Authorize]
[ApiController]
[Route("api/[controller]")]
public class StaffAllowanceController : BaseController<StaffAllowanceController>
{
    private readonly DataBaseConnection _db;
    private readonly IHubContext<StaffAllowanceHub> _hubContext;
    private readonly IHashIdService _hashId;

    public StaffAllowanceController(DataBaseConnection db, ILogger<StaffAllowanceController> logger, IHubContext<StaffAllowanceHub> hubContext, IHashIdService hashId)
        : base(logger)
    {
        _db = db;
        _hubContext = hubContext;
        _hashId = hashId;
    }

    [Authorize(Roles = "Admin, SuperAdmin")]
    [HttpPost("SaveStaffAllowance")]
    public async Task<IActionResult> SaveStaffAllowance([FromQuery] string? orgId, [FromBody] StaffAllowance staffAllowance)
    {
        try
        {
            int finalOrgId = CurrentOrgId;
            if (!string.IsNullOrEmpty(orgId))
                finalOrgId = _hashId.Decode(orgId);
                
            using var conn = _db.CreateConnection();
            await conn.ExecuteAsync("sp_SaveStaffAllowance", new
            {
                staffAllowance.AllowenceId,
                staffAllowance.EmployeeID,
                staffAllowance.CalType,
                staffAllowance.Amount,
                CreatedBy = CurrentUserId
            }, commandType: CommandType.StoredProcedure);

            var orgHash = _hashId.Encode(finalOrgId);
            await _hubContext.Clients.Group($"Org_{orgHash}").SendAsync("ReceiveStaffAllowanceUpdate", "Added");

            return Ok(new { message = "Staff Allowance saved successfully." });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error saving Staff Allowance");
            return StatusCode(500, ex.Message);
        }
    }

    [Authorize(Roles = "Admin, SuperAdmin")]
    [HttpPut("UpdateStaffAllowance")]
    public async Task<IActionResult> UpdateStaffAllowance([FromQuery] string? orgId, [FromBody] StaffAllowance staffAllowance)
    {
        try
        {
            int finalOrgId = CurrentOrgId;
            if (!string.IsNullOrEmpty(orgId))
                finalOrgId = _hashId.Decode(orgId);
                
            using var conn = _db.CreateConnection();
            await conn.ExecuteAsync("sp_UpdateStaffAllowance", new
            {
                staffAllowance.StaffAllowanceId,
                staffAllowance.AllowenceId,
                staffAllowance.EmployeeID,
                staffAllowance.CalType,
                staffAllowance.Amount
            }, commandType: CommandType.StoredProcedure);

            var orgHash = _hashId.Encode(finalOrgId);
            await _hubContext.Clients.Group($"Org_{orgHash}").SendAsync("ReceiveStaffAllowanceUpdate", "Updated");

            return Ok(new { message = "Staff Allowance updated successfully." });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error updating Staff Allowance");
            return StatusCode(500, ex.Message);
        }
    }

    [HttpGet("GetStaffAllowanceByOrgId")]
    public async Task<IActionResult> GetStaffAllowanceByOrgId([FromQuery] string orgId)
    {
        try
        {
            int finalOrgId = _hashId.Decode(orgId);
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
                    return Ok(new List<StaffAllowance>());
                }

                var staffAllowances = await conn.QueryAsync<StaffAllowance>("sp_GetAllowancesByEmployeeId", new { EmployeeId = employeeId.Value }, commandType: CommandType.StoredProcedure);
                return Ok(staffAllowances);
            }
            else
            {
                var staffAllowances = await conn.QueryAsync<StaffAllowance>("sp_GetStaffAllowanceByOrgId", new { OrganizationID = finalOrgId }, commandType: CommandType.StoredProcedure);
                return Ok(staffAllowances);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error fetching Staff Allowance by OrgId");
            return StatusCode(500, ex.Message);
        }
    }

    [HttpGet("GetStaffAllowanceById")]
    public async Task<IActionResult> GetStaffAllowanceById(int staffAllowanceId)
    {
        try
        {
            using var conn = _db.CreateConnection();
            var staffAllowance = await conn.QueryFirstOrDefaultAsync<StaffAllowance>("sp_GetStaffAllowanceById", new { StaffAllowanceId = staffAllowanceId }, commandType: CommandType.StoredProcedure);
            return Ok(staffAllowance);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error fetching Staff Allowance by Id");
            return StatusCode(500, ex.Message);
        }
    }

    [Authorize(Roles = "Admin, SuperAdmin")]
    [HttpDelete("DeleteStaffAllowance")]
    public async Task<IActionResult> DeleteStaffAllowance(int staffAllowanceId, [FromQuery] string orgId)
    {
        try
        {
            int finalOrgId = _hashId.Decode(orgId);
            using var conn = _db.CreateConnection();
            await conn.ExecuteAsync("sp_DeleteStaffAllowance", new { StaffAllowanceId = staffAllowanceId }, commandType: CommandType.StoredProcedure);

            await _hubContext.Clients.Group($"Org_{orgId}").SendAsync("ReceiveStaffAllowanceUpdate", "Deleted");

            return Ok(new { message = "Staff Allowance deleted successfully." });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error deleting Staff Allowance");
            return StatusCode(500, ex.Message);
        }
    }
}
