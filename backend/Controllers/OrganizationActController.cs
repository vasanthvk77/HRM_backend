using Dapper;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Data;
using backend.Models;
using backend.Data;
using backend.Hubs;
using Microsoft.AspNetCore.SignalR;

namespace backend.Controllers;

[Authorize(Roles = "Admin,SuperAdmin")]
[ApiController]
[Route("api/[controller]")]
public class OrganizationActController : BaseController<OrganizationActController>
{
    private readonly DataBaseConnection _db;
    private readonly IHubContext<OrganizationActHub> _hubContext;

    public OrganizationActController(DataBaseConnection db, ILogger<OrganizationActController> logger, IHubContext<OrganizationActHub> hubContext)
        : base(logger)
    {
        _db = db;
        _hubContext = hubContext;
    }



    [HttpGet("acts")]
    public async Task<IActionResult> GetActs()
    {
        using var conn = _db.CreateConnection();
        var acts = await conn.QueryAsync("SELECT * FROM OrganizationActs");
        return Ok(acts);
    }

    [HttpGet("fields")]
    public async Task<IActionResult> GetFields([FromQuery] int actId)
    {
        var targetOrgId = CurrentOrgId;
        using var conn = _db.CreateConnection();
        var fields = await conn.QueryAsync<dynamic>("sp_GetOrganizationFormFields", 
            new { OrgId = targetOrgId, ActId = actId }, 
            commandType: CommandType.StoredProcedure);
        return Ok(fields);
    }

    [HttpGet("detail")]
    public async Task<IActionResult> GetActDetail([FromQuery] int actId)
    {
        var targetOrgId = CurrentOrgId;
        using var conn = _db.CreateConnection();
        var detail = await conn.QueryFirstOrDefaultAsync<dynamic>("sp_GetOrganizationActDetail", 
            new { OrgId = targetOrgId, ActId = actId }, 
            commandType: CommandType.StoredProcedure);
        return Ok(detail);
    }

    [HttpPost("save")]
    public async Task<IActionResult> SaveActData([FromBody] SaveOrganizationActRequest request)
    {
        var targetOrgId = request.OrganizationId ?? CurrentOrgId;
        using var conn = _db.CreateConnection();
        await conn.ExecuteAsync("sp_SaveOrganizationActData", new
        {
            OrgId = targetOrgId,
            ActId = request.ActId,
            CustomFieldsJson = request.CustomFieldsJson,
            LastUpdatedBy = CurrentUserId,
            request.Name,
            request.Email,
            request.Phone,
            request.Address,
            request.LogoUrl
        }, commandType: CommandType.StoredProcedure);

        await _hubContext.Clients.Group($"OrgAct_{targetOrgId}").SendAsync("OrgDataChanged", new { action = "Update", actId = request.ActId });
        return Ok(new { message = "Data saved successfully." });
    }

    [HttpPost("toggle-field")]
    public async Task<IActionResult> UpdateFieldSetting([FromBody] UpdateOrgFieldSettingRequest request)
    {
        using var conn = _db.CreateConnection();
        await conn.ExecuteAsync("sp_UpdateOrgFieldSetting", new
        {
            OrgId = CurrentOrgId,
            request.FieldId,
            request.IsVisible,
            request.IsMandatory,
            UpdatedBy = CurrentUserId
        }, commandType: CommandType.StoredProcedure);
        return Ok(new { message = "Setting updated." });
    }

    [HttpPost("add-field")]
    public async Task<IActionResult> AddCustomField([FromBody] AddCustomFieldRequest request)
    {
        using var conn = _db.CreateConnection();
        await conn.ExecuteAsync("sp_AddCustomOrganizationField", new
        {
            OrgId = CurrentOrgId,
            request.ActId,
            request.FieldKey,
            request.DisplayLabel,
            request.ComponentType,
            SectionName = request.SectionName ?? "Custom Fields"
        }, commandType: CommandType.StoredProcedure);
        return Ok(new { message = "Custom field added." });
    }

    [HttpDelete("delete-field/{id}")]
    public async Task<IActionResult> DeleteField(int id)
    {
        var targetOrgId = CurrentOrgId;
        var isSuperAdmin = UserRole == "SuperAdmin";

        using var conn = _db.CreateConnection();
        try {
            await conn.ExecuteAsync("sp_DeleteOrganizationField", new
            {
                FieldId = id,
                OrgId = targetOrgId,
                IsSuperAdmin = isSuperAdmin
            }, commandType: CommandType.StoredProcedure);
            return Ok(new { message = "Field deleted successfully." });
        } catch (Exception ex) {
            return BadRequest(new { message = ex.Message });
        }
    }

    [HttpPost("update-field")]
    public async Task<IActionResult> EditField([FromBody] UpdateOrgFieldRequest request)
    {
        var targetOrgId = request.OrganizationId ?? CurrentOrgId;

        using var conn = _db.CreateConnection();
        try {
            await conn.ExecuteAsync("sp_UpdateOrganizationField", new
            {
                FieldId = request.FieldId,
                OrgId = targetOrgId,
                DisplayLabel = request.DisplayLabel,
                ComponentType = request.ComponentType,
                SectionName = request.SectionName ?? "General"
            }, commandType: CommandType.StoredProcedure);
            return Ok(new { message = "Field updated successfully." });
        } catch (Exception ex) {
            return BadRequest(new { message = ex.Message });
        }
    }
}

public class SaveOrganizationActRequest
{
    public int? OrganizationId { get; set; }
    public int ActId { get; set; }
    public string CustomFieldsJson { get; set; } = "{}";
    public string? Name { get; set; }
    public string? Email { get; set; }
    public string? Phone { get; set; }
    public string? Address { get; set; }
    public string? LogoUrl { get; set; }
}

public class UpdateOrgFieldSettingRequest
{
    public int FieldId { get; set; }
    public bool IsVisible { get; set; }
    public bool IsMandatory { get; set; }
}

public class AddCustomFieldRequest
{
    public int ActId { get; set; }
    public string FieldKey { get; set; } = string.Empty;
    public string DisplayLabel { get; set; } = string.Empty;
    public string ComponentType { get; set; } = "text";
    public string? SectionName { get; set; }
}

public class UpdateOrgFieldRequest
{
    public int FieldId { get; set; }
    public int? OrganizationId { get; set; }
    public string DisplayLabel { get; set; } = string.Empty;
    public string ComponentType { get; set; } = "text";
    public string? SectionName { get; set; }
}
