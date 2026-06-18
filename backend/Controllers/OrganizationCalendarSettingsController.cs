using Dapper;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Data;
using backend.Models;
using backend.Data;
using System.Security.Claims;

namespace backend.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize(Roles = "Admin,SuperAdmin")]
public class OrganizationCalendarSettingsController : BaseController<OrganizationCalendarSettingsController>
{
    private readonly DataBaseConnection _db;
    private readonly backend.Services.IHashIdService _hashId;

    public OrganizationCalendarSettingsController(DataBaseConnection db, ILogger<OrganizationCalendarSettingsController> logger, backend.Services.IHashIdService hashId)
        : base(logger)
    {
        _db = db;
        _hashId = hashId;
    }



    [HttpGet]
    public async Task<IActionResult> GetSettings([FromQuery] string? organizationId)
    {
        var orgId = CurrentOrgId;
        if (!string.IsNullOrEmpty(organizationId))
        {
            orgId = _hashId.Decode(organizationId);
        }
        
        var userId = CurrentUserId;
        _logger.LogInformation("[CalendarSettings] GET requested for Org={OrgId} by User={UserId}", orgId, userId);

        using var conn = _db.CreateConnection();
        var settings = await conn.QueryFirstOrDefaultAsync<OrganizationCalendarSettings>(
            "sp_GetOrganizationCalendarSettings",
            new { OrganizationID = orgId },
            commandType: CommandType.StoredProcedure);

        return Ok(settings);
    }

    [HttpPost]
    public async Task<IActionResult> SaveSettings([FromQuery] string? organizationId, [FromBody] UpsertCalendarSettingsRequest request)
    {
        var orgId = CurrentOrgId;
        if (!string.IsNullOrEmpty(organizationId))
        {
            orgId = _hashId.Decode(organizationId);
        }
        else if (request.OrganizationId > 0)
        {
            orgId = request.OrganizationId;
        }

        var userId = CurrentUserId;
        var userName = User.FindFirst(System.Security.Claims.ClaimTypes.Name)?.Value;

        _logger.LogInformation("[CalendarSettings] SAVE requested for Org={OrgId} by User={UserId}", orgId, userId);

        try
        {
            using var conn = _db.CreateConnection();
            await conn.ExecuteAsync("sp_UpsertOrganizationCalendarSettings",
                new { 
                    OrganizationID = orgId,
                    AcademicStartMonth = request.AcademicStartMonth,
                    AcademicStartDay = request.AcademicStartDay,
                    AcademicEndMonth = request.AcademicEndMonth,
                    AcademicEndDay = request.AcademicEndDay,
                    SalaryStartDay = request.SalaryStartDay,
                    SalaryEndDay = request.SalaryEndDay,
                    DefaultLeaveQuotaCycle = request.DefaultLeaveQuotaCycle,
                    DefaultLeaveDays = request.DefaultLeaveDays,
                    LeaveEffectRule = request.LeaveEffectRule,
                    MaxLeaveDaysPerMonth = request.MaxLeaveDaysPerMonth,
                    UserID = userId,
                    UserName = userName ?? "Unknown"
                },
                commandType: CommandType.StoredProcedure);

            return Ok(new { message = "Calendar settings saved successfully" });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "[CalendarSettings] SAVE failed | Org={OrgId}", orgId);
            return StatusCode(500, "Failed to save calendar settings");
        }
    }
}
