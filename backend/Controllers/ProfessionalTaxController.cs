using Dapper;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Data;
using backend.Models;
using backend.Data;
using backend.Hubs;
using Microsoft.AspNetCore.SignalR;

namespace backend.Controllers;

[Authorize(Roles = "SuperAdmin,Admin")]
[ApiController]
[Route("api/[controller]")]
public class ProfessionalTaxController : BaseController<ProfessionalTaxController>
{
    private readonly DataBaseConnection _db;
    private readonly IHubContext<ProfessionalTaxHub> _hubContext;

    public ProfessionalTaxController(DataBaseConnection db, ILogger<ProfessionalTaxController> logger, IHubContext<ProfessionalTaxHub> hubContext)
        : base(logger)
    {
        _db = db;
        _hubContext = hubContext;
    }

    [HttpPost("SaveProfessionalTax")]
    public async Task<IActionResult> SaveProfessionalTax([FromBody] ProfessionalTax pt)
    {
        try
        {
            using var conn = _db.CreateConnection();
            await conn.ExecuteAsync("sp_CreateProfessionalTax", new
            {
                pt.TaxName,
                pt.FromAmount,
                pt.TaxAmount,
                pt.OrganizationId,
                pt.IsActive,
                CreatedBy = CurrentUserId
            }, commandType: CommandType.StoredProcedure);

            await _hubContext.Clients.Group($"Org_{pt.OrganizationId}").SendAsync("ProfessionalTaxChanged", new { action = "Create" });

            return Ok(new { message = "Professional Tax saved successfully." });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error saving Professional Tax");
            return StatusCode(500, ex.Message);
        }
    }

    [HttpPut("UpdateProfessionalTax")]
    public async Task<IActionResult> UpdateProfessionalTax([FromBody] ProfessionalTax pt)
    {
        try
        {
            using var conn = _db.CreateConnection();
            await conn.ExecuteAsync("sp_UpdateProfessionalTax", new
            {
                pt.PTId,
                pt.TaxName,
                pt.FromAmount,
                pt.TaxAmount,
                pt.OrganizationId,
                pt.IsActive,
                CreatedBy = CurrentUserId
            }, commandType: CommandType.StoredProcedure);

            await _hubContext.Clients.Group($"Org_{pt.OrganizationId}").SendAsync("ProfessionalTaxChanged", new { action = "Update" });

            return Ok(new { message = "Professional Tax updated successfully." });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error updating Professional Tax");
            return StatusCode(500, ex.Message);
        }
    }

    [HttpGet("GetProfessionalTax")]
    public async Task<IActionResult> GetProfessionalTax()
    {
        try
        {
            using var conn = _db.CreateConnection();
            var result = await conn.QueryAsync<ProfessionalTax>("sp_GetProfessionalTaxByOrgId", new { OrganizationId = CurrentOrgId }, commandType: CommandType.StoredProcedure);
            return Ok(result);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error fetching Professional Tax");
            return StatusCode(500, ex.Message);
        }
    }

    [HttpDelete("DeleteProfessionalTax")]
    public async Task<IActionResult> DeleteProfessionalTax(int ptId)
    {
        try
        {
            using var conn = _db.CreateConnection();
            await conn.ExecuteAsync("sp_DeleteProfessionalTax", new { PTId = ptId }, commandType: CommandType.StoredProcedure);
            await _hubContext.Clients.Group($"Org_{CurrentOrgId}").SendAsync("ProfessionalTaxChanged", new { action = "Delete" });
            return Ok(new { message = "Professional Tax deleted successfully." });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error deleting Professional Tax");
            return StatusCode(500, ex.Message);
        }
    }

    // ── GLOBAL PT MASTER MANAGEMENT ──

    [HttpGet("GetPTMaster/{orgId}")]
    public async Task<IActionResult> GetPTMaster(int orgId)
    {
        try
        {
            using var conn = _db.CreateConnection();
            var result = await conn.QueryFirstOrDefaultAsync<PTMaster>("sp_GetPTMasterByOrgId", new { OrganizationId = orgId }, commandType: CommandType.StoredProcedure);
            return Ok(result ?? new PTMaster { OrganizationId = orgId, DebitCycle = "Monthly" });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error fetching PT Master");
            return StatusCode(500, ex.Message);
        }
    }

    [HttpPost("UpsertPTMaster")]
    public async Task<IActionResult> UpsertPTMaster([FromBody] PTMaster pm)
    {
        try
        {
            using var conn = _db.CreateConnection();
            await conn.ExecuteAsync("sp_UpsertPTMaster", new
            {
                pm.OrganizationId,
                pm.DebitCycle,
                pm.DebitMonth,
                ModifiedBy = CurrentUserId
            }, commandType: CommandType.StoredProcedure);

            await _hubContext.Clients.Group($"Org_{pm.OrganizationId}").SendAsync("ProfessionalTaxChanged", new { action = "MasterUpdate" });

            return Ok(new { message = "Professional Tax Master updated successfully." });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error saving PT Master");
            return StatusCode(500, ex.Message);
        }
    }
}
