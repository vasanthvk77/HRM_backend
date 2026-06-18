using Dapper;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Data;
using backend.Models;
using backend.Data;

namespace backend.Controllers;

[Authorize(Roles = "SuperAdmin,Admin")]
[ApiController]
[Route("api/payroll-settings")]
public class PayrollSettingsController : BaseController<PayrollSettingsController>
{
    private readonly DataBaseConnection _db;

    public PayrollSettingsController(DataBaseConnection db, ILogger<PayrollSettingsController> logger)
        : base(logger)
    {
        _db = db;
    }

    [HttpGet]
    public async Task<IActionResult> GetSettings()
    {
        try
        {
            using var conn = _db.CreateConnection();
            var rows = await conn.QueryAsync<dynamic>(
                "sp_GetStatutorySettingsByOrgId",
                new { OrganizationId = CurrentOrgId },
                commandType: CommandType.StoredProcedure
            );

            var pf = rows.FirstOrDefault(r => r.ShortCode == "PF");
            var esi = rows.FirstOrDefault(r => r.ShortCode == "ESI");

            var pfMaster = await conn.QueryFirstOrDefaultAsync<string>(
                "SELECT Fields FROM PFMaster WHERE OrganizationId = @OrgId",
                new { OrgId = CurrentOrgId }
            );

            var esiMaster = await conn.QueryFirstOrDefaultAsync<string>(
                "SELECT Fields FROM ESIMaster WHERE OrganizationId = @OrgId",
                new { OrgId = CurrentOrgId }
            );

            var settings = new OrganizationPayrollSettings
            {
                OrganizationId = CurrentOrgId,
                IsPFActive = pf?.IsActive ?? false,
                IsESIActive = esi?.IsActive ?? false,
                PFPercentage = pf?.Percentage ?? 12.00m,
                PFCapAmount = pf?.CapAmount ?? 15000.00m,
                ESIPercentage = esi?.Percentage ?? 0.75m,
                PFMasterFields = pfMaster != null ? System.Text.Json.JsonSerializer.Deserialize<List<string>>(pfMaster) ?? new List<string> { "Basic Pay" } : new List<string> { "Basic Pay" },
                ESIMasterFields = esiMaster != null ? System.Text.Json.JsonSerializer.Deserialize<List<string>>(esiMaster) ?? new List<string>() : new List<string>()
            };

            return Ok(settings);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error fetching payroll settings");
            return StatusCode(500, new { message = "Error fetching payroll settings", details = ex.Message });
        }
    }

    [HttpPost]
    public async Task<IActionResult> UpsertSettings([FromBody] UpsertPayrollSettingsRequest req)
    {
        try
        {
            using var conn = _db.CreateConnection();

            decimal? finalPFPercent = req.PFPercentage;
            decimal? finalPFCap = req.PFCapAmount;
            decimal? finalESIPercent = req.ESIPercentage;

            await conn.ExecuteAsync(
                "sp_UpsertStatutorySettings",
                new
                {
                    OrganizationId = CurrentOrgId,
                    PFActive = req.IsPFActive,
                    PFPercentage = finalPFPercent,
                    PFCapAmount = finalPFCap,
                    ESIActive = req.IsESIActive,
                    ESIPercentage = finalESIPercent,
                    ModifiedBy = CurrentUserId
                },
                commandType: CommandType.StoredProcedure
            );

            if (req.PFMasterFields != null)
            {
                var fieldsJson = System.Text.Json.JsonSerializer.Serialize(req.PFMasterFields);
                await conn.ExecuteAsync(@"
                    IF EXISTS (SELECT 1 FROM PFMaster WHERE OrganizationId = @OrgId)
                        UPDATE PFMaster SET Fields = @Fields, ModifiedBy = @UserId, ModifiedAt = GETDATE() WHERE OrganizationId = @OrgId
                    ELSE
                        INSERT INTO PFMaster (OrganizationId, Fields, ModifiedBy) VALUES (@OrgId, @Fields, @UserId)",
                    new { OrgId = CurrentOrgId, Fields = fieldsJson, UserId = CurrentUserId }
                );
            }

            if (req.ESIMasterFields != null)
            {
                var fieldsJsonESI = System.Text.Json.JsonSerializer.Serialize(req.ESIMasterFields);
                await conn.ExecuteAsync(@"
                    IF EXISTS (SELECT 1 FROM ESIMaster WHERE OrganizationId = @OrgId)
                        UPDATE ESIMaster SET Fields = @Fields, ModifiedBy = @UserId, ModifiedAt = GETDATE() WHERE OrganizationId = @OrgId
                    ELSE
                        INSERT INTO ESIMaster (OrganizationId, Fields, ModifiedBy) VALUES (@OrgId, @Fields, @UserId)",
                    new { OrgId = CurrentOrgId, Fields = fieldsJsonESI, UserId = CurrentUserId }
                );
            }

            return Ok(new { message = "Statutory settings updated successfully" });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error updating payroll settings");
            return StatusCode(500, new { message = "Error updating payroll settings", details = ex.Message });
        }
    }
}
