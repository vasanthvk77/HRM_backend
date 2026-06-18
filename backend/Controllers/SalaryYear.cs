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
public class SalaryYearController : BaseController<SalaryYearController>
{
    private readonly DataBaseConnection _db;
    private readonly IHubContext<SalaryYearHub> _hubContext;
    private readonly IHubContext<StaffSalaryHub> _staffSalaryHub;
    private readonly IHashIdService _hashId;

    public SalaryYearController(DataBaseConnection db, ILogger<SalaryYearController> logger, IHubContext<SalaryYearHub> hubContext, IHubContext<StaffSalaryHub> staffSalaryHub, IHashIdService hashId)
        : base(logger)
    {
        _db = db;
        _hubContext = hubContext;
        _staffSalaryHub = staffSalaryHub;
        _hashId = hashId;
    }

    [HttpPost("SaveSalaryYear")]
    public async Task<IActionResult> SaveSalaryYear([FromQuery] string? orgId, [FromBody] SalaryYear salaryYear)
    {
        try
        {
            int finalOrgId = CurrentOrgId;
            if (!string.IsNullOrEmpty(orgId))
                finalOrgId = _hashId.Decode(orgId);
                
            using var conn = _db.CreateConnection();
            await conn.ExecuteAsync("sp_AddSalaryYear", new
            {
                OrganizationID = finalOrgId,
                salaryYear.FromYear,
                salaryYear.ToYear,
                salaryYear.DateFrom,
                salaryYear.DateTo,
                CreatedBy = CurrentUserId
            }, commandType: CommandType.StoredProcedure);

            var orgHash = _hashId.Encode(finalOrgId);
            await _hubContext.Clients.Group($"Org_{orgHash}").SendAsync("ReceiveSalaryYearUpdate", "Added");
            await _staffSalaryHub.Clients.Group($"Org_{orgHash}").SendAsync("ReceiveSalaryYearUpdate", "Added");

            return Ok(new { message = "Salary year saved successfully." });
        }
        catch (Microsoft.Data.SqlClient.SqlException ex)
        {
            if (ex.Number == 2627 || ex.Number == 2601)
            {
                return BadRequest(new { message = $"A salary year for {salaryYear.FromYear} already exists for this organization." });
            }
            _logger.LogError(ex, "Database error saving Salary Year");
            return StatusCode(500, new { message = "A database error occurred." });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error saving Salary Year");
            return StatusCode(500, new { message = ex.Message });
        }
    }

    [HttpPut("UpdateSalaryYear")]
    public async Task<IActionResult> UpdateSalaryYear([FromQuery] string? orgId, [FromBody] SalaryYear salaryYear)
    {
        try
        {
            int finalOrgId = CurrentOrgId;
            if (!string.IsNullOrEmpty(orgId))
                finalOrgId = _hashId.Decode(orgId);
                
            using var conn = _db.CreateConnection();
            await conn.ExecuteAsync("sp_UpdateSalaryYear", new
            {
                salaryYear.SalaryYearId,
                OrganizationID = finalOrgId,
                salaryYear.FromYear,
                salaryYear.ToYear,
                salaryYear.DateFrom,
                salaryYear.DateTo,
                CreatedBy = CurrentUserId
            }, commandType: CommandType.StoredProcedure);

            var orgHash = _hashId.Encode(finalOrgId);
            await _hubContext.Clients.Group($"Org_{orgHash}").SendAsync("ReceiveSalaryYearUpdate", "Updated");
            await _staffSalaryHub.Clients.Group($"Org_{orgHash}").SendAsync("ReceiveSalaryYearUpdate", "Updated");

            return Ok(new { message = "Salary year updated successfully." });
        }
        catch (Microsoft.Data.SqlClient.SqlException ex)
        {
            if (ex.Number == 2627 || ex.Number == 2601)
            {
                return BadRequest(new { message = $"A salary year for {salaryYear.FromYear} already exists for this organization." });
            }
            _logger.LogError(ex, "Database error updating Salary Year");
            return StatusCode(500, new { message = "A database error occurred." });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error updating Salary Year");
            return StatusCode(500, new { message = ex.Message });
        }
    }

    [HttpGet("GetSalaryYearsByOrgId")]
    public async Task<IActionResult> GetSalaryYearsByOrgId([FromQuery] string orgId)
    {
        try
        {
            int finalOrgId = _hashId.Decode(orgId);
            using var conn = _db.CreateConnection();
            var results = await conn.QueryAsync<SalaryYear>("sp_GetSalaryYearByOrganizationID", new { OrganizationID = finalOrgId }, commandType: CommandType.StoredProcedure);
            return Ok(results);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error fetching Salary Years by OrgId");
            return StatusCode(500, ex.Message);
        }
    }

    [HttpGet("GetSalaryYearById")]
    public async Task<IActionResult> GetSalaryYearById(int salaryYearId)
    {
        try
        {
            using var conn = _db.CreateConnection();
            var result = await conn.QueryFirstOrDefaultAsync<SalaryYear>("sp_GetSalaryYearById", new { SalaryYearId = salaryYearId }, commandType: CommandType.StoredProcedure);
            return Ok(result);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error fetching Salary Year by Id");
            return StatusCode(500, ex.Message);
        }
    }

    [HttpDelete("DeleteSalaryYear")]
    public async Task<IActionResult> DeleteSalaryYear(int salaryYearId, [FromQuery] string orgId)
    {
        try
        {
            int finalOrgId = _hashId.Decode(orgId);
            using var conn = _db.CreateConnection();
            await conn.ExecuteAsync("sp_DeleteSalaryYear", new { SalaryYearId = salaryYearId }, commandType: CommandType.StoredProcedure);

            await _hubContext.Clients.Group($"Org_{orgId}").SendAsync("ReceiveSalaryYearUpdate", "Deleted");

            return Ok(new { message = "Salary year deleted successfully." });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error deleting Salary Year");
            return StatusCode(500, ex.Message);
        }
    }
}
