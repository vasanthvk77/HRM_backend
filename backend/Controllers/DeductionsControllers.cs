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
public class DeductionsController : BaseController<DeductionsController>
{
    private readonly DataBaseConnection _db;
    private readonly IHubContext<DeductionsHub> _hubContext;
    private readonly IHashIdService _hashId;

    public DeductionsController(DataBaseConnection db, ILogger<DeductionsController> logger, IHubContext<DeductionsHub> hubContext, IHashIdService hashId)
        : base(logger)
    {
        _db = db;
        _hubContext = hubContext;
        _hashId = hashId;
    }

    [HttpPost("SaveDeduction")]
    public async Task<IActionResult> SaveDeduction([FromQuery] string? orgId, [FromBody] Deductions deductions)
    {
        try
        {
            int finalOrgId = CurrentOrgId;
            if (!string.IsNullOrEmpty(orgId))
                finalOrgId = _hashId.Decode(orgId);
                
            using var conn = _db.CreateConnection();
            await conn.ExecuteAsync("sp_SaveDeduction", new
            {
                OrganizationID = finalOrgId,
                deductions.FullName,
                deductions.ShortName
            }, commandType: CommandType.StoredProcedure);

            var orgHash = _hashId.Encode(finalOrgId);
            await _hubContext.Clients.Group($"Org_{orgHash}").SendAsync("ReceiveDeductionUpdate", "Added");

            return Ok(new { message = "Deduction saved successfully." });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error saving Deduction");
            return StatusCode(500, ex.Message);
        }
    }

    [HttpPut("UpdateDeduction")]
    public async Task<IActionResult> UpdateDeduction([FromQuery] string? orgId, [FromBody] Deductions deductions)
    {
        try
        {
            int finalOrgId = CurrentOrgId;
            if (!string.IsNullOrEmpty(orgId))
                finalOrgId = _hashId.Decode(orgId);
                
            using var conn = _db.CreateConnection();
            await conn.ExecuteAsync("sp_UpdateDeduction", new
            {
                deductions.DeductionsId,
                OrganizationID = finalOrgId,
                deductions.FullName,
                deductions.ShortName
            }, commandType: CommandType.StoredProcedure);

            var orgHash = _hashId.Encode(finalOrgId);
            await _hubContext.Clients.Group($"Org_{orgHash}").SendAsync("ReceiveDeductionUpdate", "Updated");

            return Ok(new { message = "Deduction updated successfully." });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error updating Deduction");
            return StatusCode(500, ex.Message);
        }
    }

    [HttpGet("GetDeductionsByOrgId")]
    public async Task<IActionResult> GetDeductionsByOrgId([FromQuery] string orgId)
    {
        try
        {
            int finalOrgId = _hashId.Decode(orgId);
            using var conn = _db.CreateConnection();
            var deductions = await conn.QueryAsync<Deductions>("sp_GetDeductionsByOrgId", new { OrganizationID = finalOrgId }, commandType: CommandType.StoredProcedure);
            return Ok(deductions);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error fetching Deductions by OrgId");
            return StatusCode(500, ex.Message);
        }
    }

    [HttpGet("GetDeductionById")]
    public async Task<IActionResult> GetDeductionById(int deductionId)
    {
        try
        {
            using var conn = _db.CreateConnection();
            var deduction = await conn.QueryFirstOrDefaultAsync<Deductions>("sp_GetDeductionById", new { DeductionsId = deductionId }, commandType: CommandType.StoredProcedure);
            return Ok(deduction);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error fetching Deduction by Id");
            return StatusCode(500, ex.Message);
        }
    }

    [HttpDelete("DeleteDeduction")]
    public async Task<IActionResult> DeleteDeduction(int deductionId, [FromQuery] string orgId)
    {
        try
        {
            int finalOrgId = _hashId.Decode(orgId);
            using var conn = _db.CreateConnection();
            await conn.ExecuteAsync("sp_DeleteDeduction", new { DeductionsId = deductionId }, commandType: CommandType.StoredProcedure);

            await _hubContext.Clients.Group($"Org_{orgId}").SendAsync("ReceiveDeductionUpdate", "Deleted");

            return Ok(new { message = "Deduction deleted successfully." });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error deleting Deduction");
            return StatusCode(500, ex.Message);
        }
    }
}

// ── STAFF DEDUCTION CONTROLLER ──────────────────────────────────────────────

[Authorize]
[ApiController]
[Route("api/[controller]")]
public class StaffDeductionController : BaseController<StaffDeductionController>
{
    private readonly DataBaseConnection _db;
    private readonly IHubContext<StaffDeductionHub> _hubContext;
    private readonly IHashIdService _hashId;

    public StaffDeductionController(DataBaseConnection db, ILogger<StaffDeductionController> logger, IHubContext<StaffDeductionHub> hubContext, IHashIdService hashId)
        : base(logger)
    {
        _db = db;
        _hubContext = hubContext;
        _hashId = hashId;
    }

    [Authorize(Roles = "Admin, SuperAdmin")]
    [HttpPost("SaveStaffDeduction")]
    public async Task<IActionResult> SaveStaffDeduction([FromQuery] string? orgId, [FromBody] StaffDeduction staffDeduction)
    {
        try
        {
            int finalOrgId = CurrentOrgId;
            if (!string.IsNullOrEmpty(orgId))
                finalOrgId = _hashId.Decode(orgId);
                
            using var conn = _db.CreateConnection();
            await conn.ExecuteAsync("sp_SaveStaffDeduction", new
            {
                staffDeduction.DeductionId,
                staffDeduction.EmployeeID,
                staffDeduction.CalType,
                staffDeduction.Amount,
                CreatedBy = CurrentUserId
            }, commandType: CommandType.StoredProcedure);

            var orgHash = _hashId.Encode(finalOrgId);
            await _hubContext.Clients.Group($"Org_{orgHash}").SendAsync("ReceiveStaffDeductionUpdate", "Added");

            return Ok(new { message = "Staff Deduction saved successfully." });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error saving Staff Deduction");
            return StatusCode(500, ex.Message);
        }
    }

    [Authorize(Roles = "Admin, SuperAdmin")]
    [HttpPut("UpdateStaffDeduction")]
    public async Task<IActionResult> UpdateStaffDeduction([FromQuery] string? orgId, [FromBody] StaffDeduction staffDeduction)
    {
        try
        {
            int finalOrgId = CurrentOrgId;
            if (!string.IsNullOrEmpty(orgId))
                finalOrgId = _hashId.Decode(orgId);
                
            using var conn = _db.CreateConnection();
            await conn.ExecuteAsync("sp_UpdateStaffDeduction", new
            {
                staffDeduction.StaffDeductionId,
                staffDeduction.DeductionId,
                staffDeduction.EmployeeID,
                staffDeduction.CalType,
                staffDeduction.Amount
            }, commandType: CommandType.StoredProcedure);

            var orgHash = _hashId.Encode(finalOrgId);
            await _hubContext.Clients.Group($"Org_{orgHash}").SendAsync("ReceiveStaffDeductionUpdate", "Updated");

            return Ok(new { message = "Staff Deduction updated successfully." });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error updating Staff Deduction");
            return StatusCode(500, ex.Message);
        }
    }

    [HttpGet("GetStaffDeductionsByOrgId")]
    public async Task<IActionResult> GetStaffDeductionsByOrgId([FromQuery] string orgId)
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
                    return Ok(new List<StaffDeduction>());
                }

                var staffDeductions = await conn.QueryAsync<StaffDeduction>("sp_GetDeductionsByEmployeeId", new { EmployeeId = employeeId.Value }, commandType: CommandType.StoredProcedure);
                return Ok(staffDeductions);
            }
            else
            {
                var staffDeductions = await conn.QueryAsync<StaffDeduction>("sp_GetStaffDeductionsByOrgId", new { OrganizationID = finalOrgId }, commandType: CommandType.StoredProcedure);
                return Ok(staffDeductions);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error fetching Staff Deduction by OrgId");
            return StatusCode(500, ex.Message);
        }
    }

    [HttpGet("GetStaffDeductionById")]
    public async Task<IActionResult> GetStaffDeductionById(int staffDeductionId)
    {
        try
        {
            using var conn = _db.CreateConnection();
            var staffDeduction = await conn.QueryFirstOrDefaultAsync<StaffDeduction>("sp_GetStaffDeductionById", new { StaffDeductionId = staffDeductionId }, commandType: CommandType.StoredProcedure);
            return Ok(staffDeduction);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error fetching Staff Deduction by Id");
            return StatusCode(500, ex.Message);
        }
    }

    [Authorize(Roles = "Admin, SuperAdmin")]
    [HttpDelete("DeleteStaffDeduction")]
    public async Task<IActionResult> DeleteStaffDeduction(int staffDeductionId, [FromQuery] string orgId)
    {
        try
        {
            int finalOrgId = _hashId.Decode(orgId);
            using var conn = _db.CreateConnection();
            await conn.ExecuteAsync("sp_DeleteStaffDeduction", new { StaffDeductionId = staffDeductionId }, commandType: CommandType.StoredProcedure);

            await _hubContext.Clients.Group($"Org_{orgId}").SendAsync("ReceiveStaffDeductionUpdate", "Deleted");

            return Ok(new { message = "Staff Deduction deleted successfully." });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error deleting Staff Deduction");
            return StatusCode(500, ex.Message);
        }
    }
}
