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
[Authorize]
public class OrganizationsController : BaseController<OrganizationsController>
{
    private readonly DataBaseConnection _db;

    public OrganizationsController(DataBaseConnection db, ILogger<OrganizationsController> logger)
        : base(logger)
    {
        _db = db;
    }

    // GET /api/organizations - List organizations
    [HttpGet]
    public async Task<IActionResult> GetOrganizations()
    {
        var role = UserRole;
        var userId = CurrentUserId;
        
        _logger.LogInformation("[Orgs] GET all requested | Role={Role} | UserId={UserId}", role, userId);

        using var conn = _db.CreateConnection();
        if (role == "SuperAdmin")
        {
            var allOrgs = await conn.QueryAsync<Organization>(
                "sp_GetAllOrganizations",
                commandType: CommandType.StoredProcedure);
            return Ok(allOrgs);
        }
        else
        {
            // For Admin/User, return only organizations they have active access to.
            // sp_GetUserOrganizations does not return columns that map 1:1 to the
            // Organization model, so we project manually.
            var rows = await conn.QueryAsync(
                "sp_GetUserOrganizations",
                new { UserID = userId },
                commandType: CommandType.StoredProcedure);

            var myOrgs = rows.Select(r => new Organization
            {
                Id    = (int)r.OrganizationID,
                Name  = (string)r.OrganizationName,
                Email = (string?)r.OrganizationEmail,
                Phone = (string?)r.OrganizationPhone,
                Address = (string?)r.OrganizationAddress,
                LogoUrl = (string?)r.OrganizationLogo,
                Latitude = (decimal?)r.Latitude,
                Longitude = (decimal?)r.Longitude,
                AllowedRadius = (decimal?)r.AllowedRadius
            });

            return Ok(myOrgs);
        }
    }

    // GET /api/organizations/{id} - Get specific organization
    [HttpGet("{id}")]
    public async Task<IActionResult> GetOrganization(int id)
    {
        _logger.LogInformation("[Orgs] GET by ID={Id}", id);
        using var conn = _db.CreateConnection();
        var org = await conn.QueryFirstOrDefaultAsync<Organization>("sp_GetOrganizationById", 
            new { Id = id }, 
            commandType: CommandType.StoredProcedure);

        if (org == null) return NotFound(new { message = "Organization not found" });

        return Ok(org);
    }

    // POST /api/organizations - Create new organization
    [HttpPost]
    [Authorize(Roles = "SuperAdmin")]
    [Consumes("multipart/form-data")]
    public async Task<IActionResult> CreateOrganization([FromForm] CreateOrganizationRequest request)
    {
        _logger.LogInformation("[Orgs] CREATE requested | Name={Name}", request.Name);
        try
        {
            using var conn = _db.CreateConnection();

            var exists = await conn.ExecuteScalarAsync<int>(
                "sp_CheckOrganizationExists", new { Name = request.Name }, commandType: CommandType.StoredProcedure);
            if (exists > 0)
                return Conflict(new { message = "An organization with this name already exists." });

            string? logoUrl = null;
            if (request.Logo != null && request.Logo.Length > 0)
            {
                logoUrl = await SaveLogo(request.Logo);
            }

            var newId = await conn.ExecuteScalarAsync<int>("sp_CreateOrganization",
                new { 
                    request.Name, 
                    request.Email, 
                    request.Phone, 
                    request.Address, 
                    LogoUrl = logoUrl, 
                    request.Latitude, 
                    request.Longitude, 
                    request.AllowedRadius,
                    CreatedBy = CurrentUserId 
                },
                commandType: CommandType.StoredProcedure);

            _logger.LogInformation("[Orgs] CREATE success | Id={Id} | Name={Name}", newId, request.Name);
            return Ok(new { id = newId, name = request.Name, logoUrl, message = "Organization created successfully" });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "[Orgs] CREATE failed | Name={Name}", request.Name);
            return StatusCode(500, new { message = ex.Message });
        }
    }

    // PUT /api/organizations/{id} - Update organization
    [HttpPut("{id}")]
    [Authorize(Roles = "SuperAdmin")]
    [Consumes("multipart/form-data")]
    public async Task<IActionResult> UpdateOrganization(int id, [FromForm] UpdateOrganizationRequest request)
    {
        _logger.LogInformation("[Orgs] UPDATE requested | Id={Id} | Name={Name}", id, request.Name);
        try
        {
            using var conn = _db.CreateConnection();

            var exists = await conn.QueryFirstOrDefaultAsync<Organization>("sp_GetOrganizationById", 
                new { Id = id }, 
                commandType: CommandType.StoredProcedure);
            if (exists == null) return NotFound(new { message = "Organization not found" });

            string? logoUrl = exists.LogoUrl; 
            string? oldLogoToCleanup = null;

            if (request.Logo != null && request.Logo.Length > 0)
            {
                oldLogoToCleanup = exists.LogoUrl;
                logoUrl = await SaveLogo(request.Logo);
            }

            await conn.ExecuteAsync("sp_UpdateOrganization",
                new { 
                    Id = id, 
                    Name = request.Name, 
                    request.Email, 
                    request.Phone, 
                    request.Address, 
                    LogoUrl = logoUrl,
                    request.Latitude,
                    request.Longitude,
                    request.AllowedRadius,
                    LastUpdatedBy = CurrentUserId
                },
                commandType: CommandType.StoredProcedure);

            if (!string.IsNullOrEmpty(oldLogoToCleanup))
            {
                DeleteLogoFile(oldLogoToCleanup);
            }

            _logger.LogInformation("[Orgs] UPDATE success | Id={Id}", id);
            return Ok(new { message = "Organization updated successfully" });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "[Orgs] UPDATE failed | Id={Id}", id);
            return StatusCode(500, new { message = ex.Message });
        }
    }

    // DELETE /api/organizations/{id} - Delete organization
    [HttpDelete("{id}")]
    [Authorize(Roles = "SuperAdmin")]
    public async Task<IActionResult> DeleteOrganization(int id)
    {
        _logger.LogInformation("[Orgs] DELETE requested | Id={Id}", id);
        try
        {
            using var conn = _db.CreateConnection();

            var exists = await conn.QueryFirstOrDefaultAsync<Organization>("sp_GetOrganizationById",
                new { Id = id },
                commandType: CommandType.StoredProcedure);
            if (exists == null) return NotFound(new { message = "Organization not found" });

            string? logoToDelete = exists.LogoUrl;

            // Ensure connection is open before starting a transaction (Dapper may have closed it)
            if (conn.State != System.Data.ConnectionState.Open)
                conn.Open();
            using var tx = conn.BeginTransaction();
            try
            {
                // Helper: delete only when table and column both exist.
                const string ifTableAndColumnExist = "IF OBJECT_ID(N'{0}', N'U') IS NOT NULL AND COL_LENGTH(N'{0}', N'{1}') IS NOT NULL DELETE FROM {0} WHERE {1} = @Id";

                // Shift module
                await conn.ExecuteAsync(string.Format(ifTableAndColumnExist, "EmployeeSchedules", "organization_id"), new { Id = id }, tx);
                await conn.ExecuteAsync(string.Format(ifTableAndColumnExist, "ShiftAssignments", "organization_id"), new { Id = id }, tx);
                await conn.ExecuteAsync(string.Format(ifTableAndColumnExist, "ShiftTemplates", "OrganizationId"), new { Id = id }, tx);

                // Salary module
                await conn.ExecuteAsync("IF OBJECT_ID(N'StaffSalary', N'U') IS NOT NULL AND OBJECT_ID(N'StaffSalaryMaster', N'U') IS NOT NULL DELETE s FROM StaffSalary s INNER JOIN StaffSalaryMaster m ON m.SalaryMasterId = s.SalaryMasterId WHERE m.OrganizationId = @Id", new { Id = id }, tx);
                await conn.ExecuteAsync(string.Format(ifTableAndColumnExist, "StaffSalaryMaster", "OrganizationId"), new { Id = id }, tx);
                await conn.ExecuteAsync(string.Format(ifTableAndColumnExist, "SalarySettings", "OrganizationId"), new { Id = id }, tx);
                await conn.ExecuteAsync(string.Format(ifTableAndColumnExist, "SalaryYear", "OrganizationID"), new { Id = id }, tx);

                // Attendance module
                await conn.ExecuteAsync("IF OBJECT_ID(N'StaffAttendanceLog', N'U') IS NOT NULL AND OBJECT_ID(N'StaffAttendance', N'U') IS NOT NULL AND OBJECT_ID(N'AttendanceMaster', N'U') IS NOT NULL DELETE sal FROM StaffAttendanceLog sal INNER JOIN StaffAttendance sa ON sa.StaffAttendanceId = sal.StaffAttendanceId INNER JOIN AttendanceMaster am ON am.AttendanceSettingId = sa.AttendanceSettingId WHERE am.OrganizationId = @Id", new { Id = id }, tx);
                await conn.ExecuteAsync(string.Format(ifTableAndColumnExist, "MonthlyAttendanceMaster", "OrganizationId"), new { Id = id }, tx);
                await conn.ExecuteAsync("IF OBJECT_ID(N'StaffAttendance', N'U') IS NOT NULL AND OBJECT_ID(N'AttendanceMaster', N'U') IS NOT NULL DELETE sa FROM StaffAttendance sa INNER JOIN AttendanceMaster am ON am.AttendanceSettingId = sa.AttendanceSettingId WHERE am.OrganizationId = @Id", new { Id = id }, tx);
                await conn.ExecuteAsync(string.Format(ifTableAndColumnExist, "AttendanceMaster", "OrganizationId"), new { Id = id }, tx);

                // Allowance / deduction module
                await conn.ExecuteAsync("IF OBJECT_ID(N'StaffAllowance', N'U') IS NOT NULL AND OBJECT_ID(N'employees', N'U') IS NOT NULL DELETE sa FROM StaffAllowance sa INNER JOIN employees e ON e.id = sa.EmployeeID WHERE e.organization_id = @Id", new { Id = id }, tx);
                await conn.ExecuteAsync("IF OBJECT_ID(N'StaffDeductions', N'U') IS NOT NULL AND OBJECT_ID(N'employees', N'U') IS NOT NULL DELETE sd FROM StaffDeductions sd INNER JOIN employees e ON e.id = sd.EmployeeID WHERE e.organization_id = @Id", new { Id = id }, tx);
                await conn.ExecuteAsync(string.Format(ifTableAndColumnExist, "Allowances", "OrganizationID"), new { Id = id }, tx);
                await conn.ExecuteAsync(string.Format(ifTableAndColumnExist, "Deductions", "OrganizationID"), new { Id = id }, tx);
                await conn.ExecuteAsync(string.Format(ifTableAndColumnExist, "OrganizationStatutorySettings", "OrganizationId"), new { Id = id }, tx);
                await conn.ExecuteAsync(string.Format(ifTableAndColumnExist, "PFMaster", "OrganizationId"), new { Id = id }, tx);
                await conn.ExecuteAsync(string.Format(ifTableAndColumnExist, "ESIMaster", "OrganizationId"), new { Id = id }, tx);

                // Organization-scoped data from migrations
                await conn.ExecuteAsync(string.Format(ifTableAndColumnExist, "ProfessionalTax", "OrganizationId"), new { Id = id }, tx);
                await conn.ExecuteAsync(string.Format(ifTableAndColumnExist, "PTMaster", "OrganizationId"), new { Id = id }, tx);
                await conn.ExecuteAsync(string.Format(ifTableAndColumnExist, "OrganizationCalendarSettings", "organization_id"), new { Id = id }, tx);
                await conn.ExecuteAsync(string.Format(ifTableAndColumnExist, "OrganizationWeekendPolicy", "OrganizationId"), new { Id = id }, tx);
                await conn.ExecuteAsync(string.Format(ifTableAndColumnExist, "OrganizationActData", "OrganizationId"), new { Id = id }, tx);
                await conn.ExecuteAsync(string.Format(ifTableAndColumnExist, "OrganizationModuleAccess", "OrganizationID"), new { Id = id }, tx);
                await conn.ExecuteAsync(string.Format(ifTableAndColumnExist, "Holidays", "OrganizationID"), new { Id = id }, tx);
                await conn.ExecuteAsync(string.Format(ifTableAndColumnExist, "Emp_Mustorroll", "organization_id"), new { Id = id }, tx);
                await conn.ExecuteAsync(string.Format(ifTableAndColumnExist, "Dangerous_Occurrences_Register", "org_id"), new { Id = id }, tx);

                // Core HR tables
                await conn.ExecuteAsync(string.Format(ifTableAndColumnExist, "employees", "organization_id"), new { Id = id }, tx);
                await conn.ExecuteAsync(string.Format(ifTableAndColumnExist, "Designations", "organization_id"), new { Id = id }, tx);
                await conn.ExecuteAsync(string.Format(ifTableAndColumnExist, "Departments", "organization_id"), new { Id = id }, tx);

                // Access control
                await conn.ExecuteAsync(string.Format(ifTableAndColumnExist, "UserOrganizationAccess", "OrganizationID"), new { Id = id }, tx);

                // Finally delete the organization itself
                await conn.ExecuteAsync("sp_DeleteOrganization", new { Id = id }, tx, commandType: CommandType.StoredProcedure);

                tx.Commit();
            }
            catch
            {
                tx.Rollback();
                throw;
            }

            // Cleanup logo file after successful commit
            if (!string.IsNullOrEmpty(logoToDelete))
            {
                DeleteLogoFile(logoToDelete);
            }

            _logger.LogInformation("[Orgs] DELETE success | Id={Id}", id);
            return Ok(new { message = "Organization deleted successfully" });
        }
        catch (Microsoft.Data.SqlClient.SqlException ex) when (ex.Number == 547)
        {
            // 547 = FK constraint violation — some table we haven't cleaned yet
            _logger.LogError(ex, "[Orgs] DELETE blocked by FK constraint | Id={Id}", id);
            return Conflict(new { message = $"Cannot delete: related data still exists. Constraint: {ex.Message}" });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "[Orgs] DELETE failed | Id={Id}", id);
            return StatusCode(500, new { message = ex.Message });
        }
    }

    private async Task<string> SaveLogo(IFormFile logo)
    {
        var allowed = new[] { "image/jpeg", "image/png", "image/webp", "image/gif" };
        if (!allowed.Contains(logo.ContentType.ToLower()))
            throw new Exception("Only JPEG, PNG, WebP, or GIF images are allowed.");

        if (logo.Length > 2 * 1024 * 1024)
            throw new Exception("Logo file size must be under 2 MB.");

        var ext = Path.GetExtension(logo.FileName).ToLower();
        var fileName = $"org-logo-{Guid.NewGuid():N}{ext}";
        var folder = Path.Combine(Directory.GetCurrentDirectory(), "wwwroot", "uploads", "org-logos");
        Directory.CreateDirectory(folder);

        var fullPath = Path.Combine(folder, fileName);
        using (var stream = new FileStream(fullPath, FileMode.Create))
            await logo.CopyToAsync(stream);

        return $"/uploads/org-logos/{fileName}";
    }

    private void DeleteLogoFile(string? logoUrl)
    {
        if (string.IsNullOrWhiteSpace(logoUrl)) return;
        try
        {
            // logoUrl is typically like "/uploads/org-logos/filename.ext"
            var relativePath = logoUrl.TrimStart('/');
            var fullPath = Path.Combine(Directory.GetCurrentDirectory(), "wwwroot", relativePath.Replace('/', Path.DirectorySeparatorChar));

            if (System.IO.File.Exists(fullPath))
            {
                System.IO.File.Delete(fullPath);
                _logger.LogInformation("[Orgs] Deleted logo file: {Path}", fullPath);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "[Orgs] Failed to delete logo file: {Url}. It might have been already deleted or path is invalid.", logoUrl);
        }
    }
}

public class UpdateOrganizationRequest
{
    public string Name { get; set; } = "";
    public string? Email { get; set; }
    public string? Phone { get; set; }
    public string? Address { get; set; }
    public IFormFile? Logo { get; set; }
    public decimal? Latitude { get; set; }
    public decimal? Longitude { get; set; }
    public decimal? AllowedRadius { get; set; }
}
