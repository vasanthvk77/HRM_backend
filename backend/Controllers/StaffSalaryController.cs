using Dapper;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using System.Data;
using backend.Models;
using backend.Data;
using backend.Hubs;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;

namespace backend.Controllers
{
    public class BulkPaySlipRequest
    {
        public byte Month { get; set; }
        public int SalaryYearId { get; set; }
        public int Year { get; set; }
    }

    [Authorize]
    [ApiController]
    [Route("api/staff-salary")]
    public class StaffSalaryController : BaseController<StaffSalaryController>
    {
        private readonly DataBaseConnection _db;
        private readonly IHubContext<StaffSalaryHub> _hubContext;
        private readonly backend.Services.IHashIdService _hashId;

        public StaffSalaryController(DataBaseConnection db, IHubContext<StaffSalaryHub> hubContext, ILogger<StaffSalaryController> logger, backend.Services.IHashIdService hashId)
            : base(logger)
        {
            _db = db;
            _hubContext = hubContext;
            _hashId = hashId;
        }

        /// <summary>
        /// Live payroll calculation — called when admin clicks "Calculate".
        /// Pure SELECT, no data is inserted. Always reflects current attendance.
        /// </summary>
        [HttpGet("preview")]
        public async Task<IActionResult> GetPayrollPreview([FromQuery] int salaryYearId, [FromQuery] byte month, [FromQuery] int year)
        {
            var orgId = CurrentOrgId;
            try
            {
                using var conn = _db.CreateConnection();
                var parameters = new DynamicParameters();
                parameters.Add("@OrganizationId", orgId);
                parameters.Add("@SalaryYearId", salaryYearId);
                parameters.Add("@Month", month);
                parameters.Add("@Year", year);

                var preview = await conn.QueryAsync<PayrollPreviewModel>(
                    "sp_GetMonthlySalaryPreview", parameters, commandType: CommandType.StoredProcedure);

                var result = preview.ToList();

                if (UserRole == "User")
                {
                    var currentUserId = CurrentUserId;
                    var currentEmpId = await conn.ExecuteScalarAsync<int>("sp_GetEmployeeIdByUserId", new { UserId = currentUserId, OrganizationId = orgId }, commandType: CommandType.StoredProcedure);
                    result = result.Where(r => r.EmployeeId == currentEmpId).ToList();
                }

                return Ok(result);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error fetching payroll preview for OrgId: {OrgId}", orgId);
                return StatusCode(500, new { message = ex.Message });
            }
        }

        /// <summary>
        /// Saves or updates a salary record (Snapshot).
        /// </summary>
        [HttpPost]
        public async Task<IActionResult> UpsertSalary([FromBody] CreateStaffSalaryRequest req)
        {
            if (UserRole == "User")
                return Forbid("Standard users cannot save salary records.");

            var orgId = CurrentOrgId;
            var userIdStr = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
            int userId = int.TryParse(userIdStr, out var id) ? id : 1;

            try
            {
                using var conn = _db.CreateConnection();
                var parameters = new DynamicParameters();
                parameters.Add("@OrganizationId", orgId);
                parameters.Add("@SalaryYearId", req.SalaryYearId);
                parameters.Add("@Month", req.Month);
                parameters.Add("@EmployeeId", req.EmployeeId);
                parameters.Add("@BaseBasicPay", req.BaseBasicPay);
                parameters.Add("@PresentDays", req.PresentDays);
                parameters.Add("@TotalDaysInMonth", req.TotalDaysInMonth);
                parameters.Add("@AllowancesDetail", req.AllowancesDetail);
                parameters.Add("@DeductionsDetail", req.DeductionsDetail);
                parameters.Add("@NetSalary", req.NetSalary);
                parameters.Add("@TotalAllowance", req.TotalAllowance);
                parameters.Add("@TotalDeduction", req.TotalDeduction);
                parameters.Add("@FixedGross", req.FixedGross);
                parameters.Add("@EarnedGross", req.EarnedGross);
                parameters.Add("@CreatedBy", userId); // Use ID from token

                // Statutory Tracking
                parameters.Add("@PFWage", req.PFWage);
                parameters.Add("@ESIGross", req.ESIGross);
                parameters.Add("@EPSAmount", req.EPSAmount);
                parameters.Add("@PFERAmount", req.PFERAmount);
                parameters.Add("@EDLIAmount", req.EDLIAmount);
                parameters.Add("@PFAdminAmount", req.PFAdminAmount);
                parameters.Add("@ESIERAmount", req.ESIERAmount);
                parameters.Add("@EPFERShare", req.EPFERShare);
                parameters.Add("@PTAmount", req.PTAmount);

                await conn.ExecuteAsync("sp_UpsertStaffSalary", parameters, commandType: CommandType.StoredProcedure);
                return Ok(new { message = "Salary saved successfully" });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error upserting salary for EmployeeId: {EmployeeId}", req.EmployeeId);
                return StatusCode(500, new { message = ex.Message });
            }
        }

        /// <summary>
        /// Finalizes/Locks the salary records.
        /// </summary>
        [HttpPost("finalize")]
        public async Task<IActionResult> FinalizeSalary([FromBody] FinalizeSalaryRequest req)
        {
            if (UserRole == "User")
                return Forbid("Standard users cannot finalize salary records.");

            var orgId = CurrentOrgId;
            var userIdStr = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
            int userId = int.TryParse(userIdStr, out var id) ? id : 1;

            try
            {
                using var conn = _db.CreateConnection();
                var parameters = new DynamicParameters();
                parameters.Add("@OrganizationId", orgId);
                parameters.Add("@SalaryYearId", req.SalaryYearId);
                parameters.Add("@Month", req.Month);
                parameters.Add("@EmployeeId", req.EmployeeId);
                parameters.Add("@IsFinalized", req.IsFinalized);
                parameters.Add("@UpdatedBy", userId); // Use ID from token

                await conn.ExecuteAsync("sp_FinalizeStaffSalary", parameters, commandType: CommandType.StoredProcedure);
                return Ok(new { message = req.IsFinalized ? "Payroll finalized and locked" : "Payroll unlocked" });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error finalizing salary");
                return StatusCode(500, new { message = ex.Message });
            }
        }

        /// <summary>
        /// Gets all generated salary records for an organization for a specific month.
        /// Useful for showing previously SAVED data instead of a live preview.
        /// </summary>
        [HttpGet("org/{month}")]
        public async Task<IActionResult> GetMonthlySalaries([FromRoute] byte month, [FromQuery] int salaryYearId)
        {
            var orgId = CurrentOrgId;
            try
            {
                using var conn = _db.CreateConnection();
                var parameters = new DynamicParameters();
                parameters.Add("@OrganizationId", orgId);
                
                // Now we fetch from the view/join in sp_GetStaffSalariesByOrg
                var salaries = await conn.QueryAsync<StaffSalary>(
                    "sp_GetStaffSalariesByOrg", parameters, commandType: CommandType.StoredProcedure);
                
                // Filter by month and year
                var filteredList = salaries.Where(s => s.Month == month && s.SalaryYearId == salaryYearId).ToList();
                if (UserRole == "User")
                {
                    var currentUserId = CurrentUserId;
                    var currentEmpId = await conn.ExecuteScalarAsync<int>("sp_GetEmployeeIdByUserId", new { UserId = currentUserId, OrganizationId = orgId }, commandType: CommandType.StoredProcedure);
                    filteredList = filteredList.Where(s => s.EmployeeId == currentEmpId).ToList();
                }
                return Ok(filteredList);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error fetching organization salaries");
                return StatusCode(500, new { message = ex.Message });
            }
        }

        /// <summary>
        /// Returns salary history for a single employee across all months.
        /// </summary>
        [HttpGet("employee/{employeeId}")]
        public async Task<IActionResult> GetEmployeeSalaries(int employeeId)
        {
            try
            {
                var orgId = CurrentOrgId;
                using var conn = _db.CreateConnection();
                
                if (UserRole == "User")
                {
                    var currentEmpId = await conn.ExecuteScalarAsync<int>("sp_GetEmployeeIdByUserId", new { UserId = CurrentUserId, OrganizationId = orgId }, commandType: CommandType.StoredProcedure);
                    if (employeeId != currentEmpId) return Forbid("You can only view your own salary history.");
                }

                var parameters = new DynamicParameters();
                parameters.Add("@EmployeeId", employeeId);
                var salaries = await conn.QueryAsync<StaffSalary>(
                    "sp_GetStaffSalariesByEmployeeId", parameters, commandType: CommandType.StoredProcedure);
                return Ok(salaries);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error fetching salaries for EmployeeId: {EmployeeId}", employeeId);
                return StatusCode(500, new { message = ex.Message });
            }
        }
        [HttpGet("export")]
        public async Task<IActionResult> ExportStaffSalary([FromQuery] byte month, [FromQuery] int salaryYearId, [FromQuery] int year, [FromQuery] string type = "excel")
        {
            if (UserRole == "User") return Forbid("Standard users cannot export organization-wide salary registers.");
            var orgId = CurrentOrgId;
            try
            {
                using var conn = _db.CreateConnection();
                
                // 1. Fetch Organization Info
                var org = await conn.QueryFirstOrDefaultAsync<Organization>(
                    "sp_GetOrganizationById",
                    new { Id = orgId },
                    commandType: CommandType.StoredProcedure
                );
                if (org == null) return NotFound("Organization not found");

                // 2. Fetch Saved Salary Records
                var parameters = new DynamicParameters();
                parameters.Add("@OrganizationId", orgId);
                var salaries = await conn.QueryAsync<StaffSalary>(
                    "sp_GetStaffSalariesByOrg", parameters, commandType: CommandType.StoredProcedure);
                
                var filtered = salaries.Where(s => s.Month == month && s.SalaryYearId == salaryYearId).ToList();

                if (!filtered.Any()) return BadRequest("No saved salary records found for the selected month to export. Please calculate and save first.");

                string monthName = new DateTime(year, month, 1).ToString("MMM_yyyy");
                
                // 3. Generate File
                var exportService = HttpContext.RequestServices.GetRequiredService<backend.Services.ExportService>();
                
                if (type.ToLower() == "pdf")
                {
                    var fileData = exportService.GenerateStaffSalaryPdf(filtered, org, month, year);
                    return File(fileData, "application/pdf", $"Salary_Register_{monthName}.pdf");
                }
                else
                {
                    var fileData = exportService.GenerateStaffSalaryExcel(filtered, org, month, year);
                    return File(fileData, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", $"Salary_Register_{monthName}.xlsx");
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Export staff salary failed");
                return StatusCode(500, new { message = "Export failed", details = ex.Message });
            }
        }
        [HttpGet("payslip/{employeeId}")]
        public async Task<IActionResult> DownloadPaySlip(int employeeId, [FromQuery] byte month, [FromQuery] int salaryYearId, [FromQuery] int year)
        {
            var orgId = CurrentOrgId;
            try
            {
                using var conn = _db.CreateConnection();
                
                // 1. Fetch Organization Info
                var org = await conn.QueryFirstOrDefaultAsync<Organization>(
                    "sp_GetOrganizationById",
                    new { Id = orgId },
                    commandType: CommandType.StoredProcedure
                );
                if (org == null) return NotFound("Organization not found");

                // 2. Fetch Employee Info
                var employee = await conn.QueryFirstOrDefaultAsync<Employee>(
                    "sp_GetEmployeeById",
                    new { Id = employeeId, OrganizationId = orgId },
                    commandType: CommandType.StoredProcedure
                );
                if (employee == null) return NotFound("Employee not found");

                // 2b. Fetch Bank Details (if any)
                var bankDetails = await conn.QueryFirstOrDefaultAsync(
                    "sp_GetEmployeeAccountDetails",
                    new { EmployeeId = employeeId },
                    commandType: CommandType.StoredProcedure
                );
                if (bankDetails != null)
                {
                    // Map bank details to employee if your model has these properties or use a dynamic approach
                    // Based on my view of Employee.cs, it has these properties.
                    employee.AccountNumber = bankDetails.AccountNumber?.ToString();
                    employee.BankName = bankDetails.Branch; // Assuming branch name or adding bank name
                    employee.IfscCode = bankDetails.Ifsc;
                }

                // 3. Fetch Selected Month Salary Record
                var parameters = new DynamicParameters();
                parameters.Add("@OrganizationId", orgId);
                var salaries = await conn.QueryAsync<StaffSalary>(
                    "sp_GetStaffSalariesByOrg", parameters, commandType: CommandType.StoredProcedure);
                
                var salary = salaries.FirstOrDefault(s => s.EmployeeId == employeeId && s.Month == month && s.SalaryYearId == salaryYearId);

                if (salary == null) return BadRequest("Salary record not found for this employee and month. Please calculate and save first.");

                // 4. Generate PDF
                var exportService = HttpContext.RequestServices.GetRequiredService<backend.Services.ExportService>();
                var fileData = exportService.GenerateIndividualPaySlipPdf(salary, employee, org, month, year);

                string fileName = $"PaySlip_{employee.Name?.Replace(" ", "_") ?? employeeId.ToString()}_{new DateTime(year, month, 1):MMM_yyyy}.pdf";
                return File(fileData, "application/pdf", fileName);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Download pay slip failed");
                return StatusCode(500, new { message = "Failed to generate pay slip", details = ex.Message });
            }
        }

        [HttpPost("payslip/bulk")]
        public async Task<IActionResult> DownloadBulkPaySlips([FromBody] BulkPaySlipRequest req)
        {
            var orgId = CurrentOrgId;
            try
            {
                if (req.Month == 0 || req.SalaryYearId == 0)
                    return BadRequest("Invalid filter criteria provided.");

                using var conn = _db.CreateConnection();
                
                var org = await conn.QueryFirstOrDefaultAsync<Organization>(
                    "sp_GetOrganizationById", new { Id = orgId }, commandType: CommandType.StoredProcedure);
                if (org == null) return NotFound("Organization not found");

                var parameters = new DynamicParameters();
                parameters.Add("@OrganizationId", orgId);
                var allSalaries = await conn.QueryAsync<StaffSalary>(
                    "sp_GetStaffSalariesByOrg", parameters, commandType: CommandType.StoredProcedure);
                
                var targetSalaries = allSalaries.Where(s => s.Month == req.Month && s.SalaryYearId == req.SalaryYearId).ToList();
                
                if (UserRole == "User")
                {
                    var currentUserId = CurrentUserId;
                    var currentEmpId = await conn.ExecuteScalarAsync<int>("sp_GetEmployeeIdByUserId", new { UserId = currentUserId, OrganizationId = orgId }, commandType: CommandType.StoredProcedure);
                    targetSalaries = targetSalaries.Where(s => s.EmployeeId == currentEmpId).ToList();
                }
                
                if (!targetSalaries.Any()) return BadRequest("No salary records found for the selected month.");

                var exportService = HttpContext.RequestServices.GetRequiredService<backend.Services.ExportService>();

                using var ms = new MemoryStream();
                using (var archive = new System.IO.Compression.ZipArchive(ms, System.IO.Compression.ZipArchiveMode.Create, true))
                {
                    foreach (var salary in targetSalaries)
                    {
                        var employee = await conn.QueryFirstOrDefaultAsync<Employee>(
                            "sp_GetEmployeeById", new { Id = salary.EmployeeId, OrganizationId = orgId }, commandType: CommandType.StoredProcedure);
                        if (employee == null) continue;

                        var bankDetails = await conn.QueryFirstOrDefaultAsync(
                            "sp_GetEmployeeAccountDetails", new { EmployeeId = employee.Id }, commandType: CommandType.StoredProcedure);
                        if (bankDetails != null)
                        {
                            employee.AccountNumber = bankDetails.AccountNumber?.ToString();
                            employee.BankName = bankDetails.Branch;
                            employee.IfscCode = bankDetails.Ifsc;
                        }

                        var fileData = exportService.GenerateIndividualPaySlipPdf(salary, employee, org, req.Month, req.Year);
                        string cleanName = employee.Name?.Replace(" ", "_") ?? employee.Id.ToString();
                        string fileName = $"PaySlip_{cleanName}_{new DateTime(req.Year, req.Month, 1):MMM_yyyy}.pdf";
                        
                        var entry = archive.CreateEntry(fileName, System.IO.Compression.CompressionLevel.Fastest);
                        using var entryStream = entry.Open();
                        entryStream.Write(fileData, 0, fileData.Length);
                    }
                }
                ms.Seek(0, SeekOrigin.Begin);
                string zipName = $"PaySlips_Bulk_{new DateTime(req.Year, req.Month, 1):MMM_yyyy}.zip";
                return File(ms.ToArray(), "application/zip", zipName);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Download bulk pay slips failed");
                return StatusCode(500, new { message = "Failed to generate bulk pay slips", details = ex.Message });
            }
        }

        [HttpPost("payslip/bulk-pdf")]
        public async Task<IActionResult> DownloadBulkPaySlipsPdf([FromBody] BulkPaySlipRequest req)
        {
            var orgId = CurrentOrgId;
            try
            {
                if (req.Month == 0 || req.SalaryYearId == 0)
                    return BadRequest("Invalid filter criteria provided.");

                using var conn = _db.CreateConnection();
                
                var org = await conn.QueryFirstOrDefaultAsync<Organization>(
                    "sp_GetOrganizationById", new { Id = orgId }, commandType: CommandType.StoredProcedure);
                if (org == null) return NotFound("Organization not found");

                var parameters = new DynamicParameters();
                parameters.Add("@OrganizationId", orgId);
                var allSalaries = await conn.QueryAsync<StaffSalary>(
                    "sp_GetStaffSalariesByOrg", parameters, commandType: CommandType.StoredProcedure);
                
                var targetSalaries = allSalaries.Where(s => s.Month == req.Month && s.SalaryYearId == req.SalaryYearId).ToList();
                
                if (UserRole == "User")
                {
                    var currentUserId = CurrentUserId;
                    var currentEmpId = await conn.ExecuteScalarAsync<int>("sp_GetEmployeeIdByUserId", new { UserId = currentUserId, OrganizationId = orgId }, commandType: CommandType.StoredProcedure);
                    targetSalaries = targetSalaries.Where(s => s.EmployeeId == currentEmpId).ToList();
                }

                if (!targetSalaries.Any()) return BadRequest("No salary records found for the selected month.");

                var exportService = HttpContext.RequestServices.GetRequiredService<backend.Services.ExportService>();

                using var outPdf = new PdfDocument();

                foreach (var salary in targetSalaries)
                {
                    var employee = await conn.QueryFirstOrDefaultAsync<Employee>(
                        "sp_GetEmployeeById", new { Id = salary.EmployeeId, OrganizationId = orgId }, commandType: CommandType.StoredProcedure);
                    if (employee == null) continue;

                    var bankDetails = await conn.QueryFirstOrDefaultAsync(
                        "sp_GetEmployeeAccountDetails", new { EmployeeId = employee.Id }, commandType: CommandType.StoredProcedure);
                    if (bankDetails != null)
                    {
                        employee.AccountNumber = bankDetails.AccountNumber?.ToString();
                        employee.BankName = bankDetails.Branch;
                        employee.IfscCode = bankDetails.Ifsc;
                    }

                    var fileData = exportService.GenerateIndividualPaySlipPdf(salary, employee, org, req.Month, req.Year);
                    
                    using var ms = new MemoryStream(fileData);
                    using var inputPdf = PdfReader.Open(ms, PdfDocumentOpenMode.Import);
                    foreach (PdfPage page in inputPdf.Pages)
                    {
                        outPdf.AddPage(page);
                    }
                }

                using var outMs = new MemoryStream();
                outPdf.Save(outMs);
                string pdfName = $"PaySlips_Combined_{new DateTime(req.Year, req.Month, 1):MMM_yyyy}.pdf";
                return File(outMs.ToArray(), "application/pdf", pdfName);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Download combined bulk pay slips PDF failed");
                return StatusCode(500, new { message = "Failed to generate combined bulk pay slips PDF", details = ex.Message });
            }
        }

        [HttpGet("check-assignments")]
    public async Task<IActionResult> CheckAssignments([FromQuery] string orgId)
    {
        int finalOrgId = _hashId.Decode(orgId);
        try
        {
            using var conn = _db.CreateConnection();
            
            // 1. Check Allowances/Deductions
            // Query for employees who have NO allowances or NO deductions (if they are active)
            var missingAssignments = await conn.QueryAsync<dynamic>(@"
                SELECT e.id, e.name, e.employee_code,
                       (SELECT COUNT(*) FROM StaffAllowance sa WHERE sa.EmployeeId = e.id) as AllowanceCount,
                       (SELECT COUNT(*) FROM StaffDeductions sd WHERE sd.EmployeeId = e.id) as DeductionCount,
                       e.pt_available as PTAvailable
                FROM employees e
                WHERE e.organization_id = @OrgId AND e.status = 'Active'",
                new { OrgId = finalOrgId }
            );

            bool allAllowances = missingAssignments.All(x => (int)x.AllowanceCount > 0);
            bool allDeductions = missingAssignments.All(x => (int)x.DeductionCount > 0);
            bool allPT = missingAssignments.All(x => (bool)x.PTAvailable);

            return Ok(new {
                allAllowancesAssigned = allAllowances,
                allDeductionsAssigned = allDeductions,
                allPTAssigned = allPT,
                missingSummary = missingAssignments.Where(x => (int)x.AllowanceCount == 0 || (int)x.DeductionCount == 0 || !(bool)x.PTAvailable)
                                                  .Select(x => new { x.name, x.employee_code })
            });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error checking assignments");
            return StatusCode(500, new { message = "Failed to check assignments." });
        }
    }
}
}
