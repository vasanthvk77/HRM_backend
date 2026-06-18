using Dapper;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Data;
using backend.Models;
using backend.Data;
using Newtonsoft.Json;

namespace backend.Controllers
{
    [Authorize]
    [ApiController]
    [Route("api/form-16")]
    public class Form16Controller : BaseController<Form16Controller>
    {
        private readonly DataBaseConnection _db;
        private readonly backend.Services.ExportService _exportService;

        public Form16Controller(DataBaseConnection db, ILogger<Form16Controller> logger, backend.Services.ExportService exportService)
            : base(logger)
        {
            _db = db;
            _exportService = exportService;
        }

        [HttpGet("list")]
        public async Task<IActionResult> GetList([FromQuery] string financialYear)
        {
            var orgId = CurrentOrgId;
            try
            {
                string[] parts = financialYear.Split('-');
                if (parts.Length != 2)
                    return BadRequest(new { message = "Invalid financial year format. Expected e.g. 2025-26" });

                string fromYear = parts[0];
                string toYear = "20" + parts[1]; // Convert 26 to 2026

                using var conn = _db.CreateConnection();
                
                // Find corresponding SalaryYear
                var salaryYear = await conn.QueryFirstOrDefaultAsync<SalaryYear>(
                    "sp_GetSalaryYearByOrgAndYears",
                    new { OrgId = orgId, FromYear = fromYear, ToYear = toYear },
                    commandType: CommandType.StoredProcedure
                );

                var rows = await conn.QueryAsync(
                    "sp_GetSalarySummaryList",
                    new { OrgId = orgId, SalaryYearId = salaryYear?.SalaryYearId },
                    commandType: CommandType.StoredProcedure
                );

                var list = new List<Form16Record>();
                foreach (var row in rows)
                {
                    var partB = new
                    {
                        grossSalary = Convert.ToDecimal(row.EarnedGross ?? 0m),
                        totalDeductions = Convert.ToDecimal(row.TotalDeduction ?? 0m),
                        netPay = Convert.ToDecimal(row.EarnedGross ?? 0m) - Convert.ToDecimal(row.TotalDeduction ?? 0m),
                        fixedGross = Convert.ToDecimal(row.FixedGross ?? 0m),
                        earnedGross = Convert.ToDecimal(row.EarnedGross ?? 0m)
                    };

                    list.Add(new Form16Record
                    {
                        Id = row.EmployeeId,
                        EmployeeId = row.EmployeeId,
                        OrganizationId = orgId,
                        FinancialYear = financialYear,
                        EmployeeName = row.EmployeeName,
                        EmployeeCode = row.EmployeeCode,
                        ProfilePictureUrl = row.ProfilePictureUrl,
                        PartBDetailsJson = JsonConvert.SerializeObject(partB),
                        IsSignedFileUploaded = false
                    });
                }

                if (UserRole == "User")
                {
                    var currentEmpId = await conn.ExecuteScalarAsync<int>(
                        "sp_GetEmployeeIdByUserId",
                        new { UserId = CurrentUserId, OrganizationId = orgId },
                        commandType: CommandType.StoredProcedure
                    );
                    list = list.Where(r => r.EmployeeId == currentEmpId).ToList();
                }

                return Ok(list);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error fetching Form 16 list for OrgId: {OrgId}", orgId);
                return StatusCode(500, new { message = ex.Message });
            }
        }

        [HttpGet("draft-data/{employeeId}")]
        public async Task<IActionResult> GetDraftData(int employeeId, [FromQuery] string financialYear)
        {
            var orgId = CurrentOrgId;
            try
            {
                if (UserRole == "User")
                {
                    using var connection = _db.CreateConnection();
                    var currentEmpId = await connection.ExecuteScalarAsync<int>(
                        "sp_GetEmployeeIdByUserId",
                        new { UserId = CurrentUserId, OrganizationId = orgId },
                        commandType: CommandType.StoredProcedure
                    );
                    if (employeeId != currentEmpId)
                        return Forbid("You can only access your own tax draft data.");
                }

                string[] parts = financialYear.Split('-');
                if (parts.Length != 2)
                    return BadRequest(new { message = "Invalid financial year format. Expected e.g. 2025-26" });

                string fromYear = parts[0];
                string toYear = "20" + parts[1]; // Convert 26 to 2026

                using var conn = _db.CreateConnection();
                var org = await conn.QueryFirstOrDefaultAsync<Organization>(
                    "sp_GetOrganizationById",
                    new { Id = orgId },
                    commandType: CommandType.StoredProcedure
                );
                if (org == null) return NotFound(new { message = "Organization not found" });

                var employee = await conn.QueryFirstOrDefaultAsync<Employee>(
                    "sp_GetEmployeeById",
                    new { Id = employeeId },
                    commandType: CommandType.StoredProcedure
                );
                if (employee == null) return NotFound(new { message = "Employee not found" });

                string? orgPan = null;
                string? orgTan = null;
                string? empPan = null;

                // Find corresponding SalaryYear
                var salaryYear = await conn.QueryFirstOrDefaultAsync<SalaryYear>(
                    "sp_GetSalaryYearByOrgAndYears",
                    new { OrgId = orgId, FromYear = fromYear, ToYear = toYear },
                    commandType: CommandType.StoredProcedure
                );

                if (salaryYear == null)
                {
                    return Ok(new Form16DraftData
                    {
                        EmployeeId = employee.Id,
                        EmployeeName = employee.Name,
                        EmployeeCode = employee.EmployeeCode,
                        EmployeePAN = empPan,
                        EmployerPAN = orgPan,
                        EmployerTAN = orgTan,
                        FinancialYear = financialYear,
                        AssessmentYear = $"{int.Parse(fromYear) + 1}-{int.Parse(toYear) + 1 - 2000}"
                    });
                }

                // Fetch monthly salary history for employee
                var salaries = await conn.QueryAsync<StaffSalary>(
                    "sp_GetStaffSalariesByEmployeeId",
                    new { EmployeeId = employeeId },
                    commandType: CommandType.StoredProcedure
                );

                var fySalaries = salaries.Where(s => s.SalaryYearId == salaryYear.SalaryYearId).ToList();

                decimal grossSalary = 0;
                decimal fixedGross = 0;
                decimal sec10Exemptions = 0;
                decimal ptDeducted = 0;
                decimal pfContributions = 0;
                decimal tdsDeducted = 0;
                decimal totalDeductions = 0;

                // Dictionary to accumulate individual deductions
                var deductionAccumulator = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);

                // List to map monthly details
                var monthlyDetails = new List<dynamic>();

                foreach (var salary in fySalaries)
                {
                    grossSalary += salary.EarnedGross;
                    fixedGross += salary.FixedGross;
                    ptDeducted += salary.PTAmount;
                    totalDeductions += salary.TotalDeduction;

                    if (salary.PTAmount > 0)
                    {
                        var key = "Professional Tax (PT)";
                        if (!deductionAccumulator.ContainsKey(key)) deductionAccumulator[key] = 0;
                        deductionAccumulator[key] += salary.PTAmount;
                    }

                    // Parse Allowances Detail for HRA/LTA Exemptions
                    if (!string.IsNullOrEmpty(salary.AllowancesDetail))
                    {
                        var allowances = JsonConvert.DeserializeObject<List<dynamic>>(salary.AllowancesDetail);
                        if (allowances != null)
                        {
                            foreach (var item in allowances)
                            {
                                string? name = (string?)item.name;
                                if (!string.IsNullOrEmpty(name) && (name.Contains("HRA", StringComparison.OrdinalIgnoreCase) ||
                                                                    name.Contains("House Rent", StringComparison.OrdinalIgnoreCase) ||
                                                                    name.Contains("LTA", StringComparison.OrdinalIgnoreCase) ||
                                                                    name.Contains("Leave Travel", StringComparison.OrdinalIgnoreCase)))
                                {
                                    sec10Exemptions += (decimal?)item.amount ?? 0m;
                                }
                            }
                        }
                    }

                    // Parse Deductions Detail for PF, TDS, and other individual items
                    if (!string.IsNullOrEmpty(salary.DeductionsDetail))
                    {
                        var deductions = JsonConvert.DeserializeObject<List<dynamic>>(salary.DeductionsDetail);
                        if (deductions != null)
                        {
                            foreach (var item in deductions)
                            {
                                string? name = (string?)item.name;
                                if (string.IsNullOrEmpty(name)) continue;

                                decimal amount = (decimal?)item.amount ?? 0m;
                                if (amount <= 0) continue;

                                if (name.Equals("PF", StringComparison.OrdinalIgnoreCase))
                                {
                                    pfContributions += amount;
                                }
                                else if (name.Contains("TDS", StringComparison.OrdinalIgnoreCase) ||
                                         name.Contains("Tax", StringComparison.OrdinalIgnoreCase) ||
                                         name.Contains("Income Tax", StringComparison.OrdinalIgnoreCase))
                                {
                                    tdsDeducted += amount;
                                }

                                // Accumulate all individually
                                if (!deductionAccumulator.ContainsKey(name))
                                    deductionAccumulator[name] = 0;
                                deductionAccumulator[name] += amount;
                            }
                        }
                    }

                    // Format Month Name
                    string monthName = System.Globalization.CultureInfo.CurrentCulture.DateTimeFormat.GetMonthName(salary.Month);
                    monthlyDetails.Add(new
                    {
                        monthIndex = salary.Month,
                        monthName = monthName,
                        fixedGross = salary.FixedGross,
                        earnedGross = salary.EarnedGross,
                        totalDeductions = salary.TotalDeduction,
                        netPay = salary.EarnedGross - salary.TotalDeduction
                    });
                }

                // Format the breakdown as dynamic array mapping name/amount
                var breakdownList = deductionAccumulator.Select(kvp => new { name = kvp.Key, amount = kvp.Value }).ToList();
                string deductionsBreakdownJson = JsonConvert.SerializeObject(breakdownList);

                // Sort monthly details chronologically by fiscal year layout (April is monthIndex 4, up to March monthIndex 3 next year)
                var sortedMonthlyDetails = monthlyDetails
                    .OrderBy(m => ((int)m.monthIndex >= 4) ? (int)m.monthIndex - 4 : (int)m.monthIndex + 8)
                    .ToList();
                string monthlySalariesJson = JsonConvert.SerializeObject(sortedMonthlyDetails);

                var draft = new Form16DraftData
                {
                    EmployeeId = employee.Id,
                    EmployeeName = employee.Name,
                    EmployeeCode = employee.EmployeeCode,
                    EmployeePAN = empPan,
                    EmployerPAN = orgPan,
                    EmployerTAN = orgTan,
                    FinancialYear = financialYear,
                    AssessmentYear = $"{int.Parse(fromYear) + 1}-{(int.Parse(toYear) + 1) % 100}",
                    GrossSalary = grossSalary,
                    FixedGross = fixedGross,
                    EarnedGross = grossSalary,
                    Section10Exemptions = sec10Exemptions,
                    GrossSalaryAfterExemptions = grossSalary - sec10Exemptions,
                    ProfessionalTaxDeducted = ptDeducted,
                    ProvidentFundContribution = pfContributions,
                    TotalTdsDeducted = tdsDeducted,
                    TotalDeductions = totalDeductions,
                    NetPay = grossSalary - totalDeductions,
                    DeductionsBreakdown = deductionsBreakdownJson,
                    MonthlySalariesJson = monthlySalariesJson
                };

                return Ok(draft);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error getting draft Form 16 data for Employee: {EmployeeId}", employeeId);
                return StatusCode(500, new { message = ex.Message });
            }
        }

        // Removed save and upload-pdf endpoints because the module is fully simplified
        // and calculated dynamically on-the-fly directly from monthly StaffSalary records.

        [HttpGet("download/{employeeId}")]
        public async Task<IActionResult> DownloadPdf(int employeeId, [FromQuery] string financialYear)
        {
            var orgId = CurrentOrgId;

            try
            {
                if (UserRole == "User")
                {
                    using var connection = _db.CreateConnection();
                    var currentEmpId = await connection.ExecuteScalarAsync<int>(
                        "sp_GetEmployeeIdByUserId",
                        new { UserId = CurrentUserId, OrganizationId = orgId },
                        commandType: CommandType.StoredProcedure
                    );
                    if (employeeId != currentEmpId)
                        return Forbid("You can only download your own tax files.");
                }

                using var conn = _db.CreateConnection();
                var org = await conn.QueryFirstOrDefaultAsync<Organization>(
                    "sp_GetOrganizationById",
                    new { Id = orgId },
                    commandType: CommandType.StoredProcedure
                );
                if (org == null) return NotFound(new { message = "Organization not found." });

                var employee = await conn.QueryFirstOrDefaultAsync<Employee>(
                    "sp_GetEmployeeById",
                    new { Id = employeeId },
                    commandType: CommandType.StoredProcedure
                );
                if (employee == null) return NotFound(new { message = "Employee not found." });

                string[] parts = financialYear.Split('-');
                if (parts.Length != 2)
                    return BadRequest(new { message = "Invalid financial year format. Expected e.g. 2025-26" });

                string fromYear = parts[0];
                string toYear = "20" + parts[1]; // Convert 26 to 2026

                // Find corresponding SalaryYear
                var salaryYear = await conn.QueryFirstOrDefaultAsync<SalaryYear>(
                    "sp_GetSalaryYearByOrgAndYears",
                    new { OrgId = orgId, FromYear = fromYear, ToYear = toYear },
                    commandType: CommandType.StoredProcedure
                );

                if (salaryYear == null)
                {
                    return BadRequest(new { message = "Salary settings are not configured for this financial year." });
                }

                // Fetch monthly salary history for employee
                var salaries = await conn.QueryAsync<StaffSalary>(
                    "sp_GetStaffSalariesByEmployeeId",
                    new { EmployeeId = employeeId },
                    commandType: CommandType.StoredProcedure
                );

                var fySalaries = salaries.Where(s => s.SalaryYearId == salaryYear.SalaryYearId).ToList();
                if (!fySalaries.Any())
                {
                    return BadRequest(new { message = "No finalized salary slips found for this financial year." });
                }

                decimal grossSalary = 0;
                decimal fixedGross = 0;
                decimal sec10Exemptions = 0;
                decimal ptDeducted = 0;
                decimal pfContributions = 0;
                decimal tdsDeducted = 0;
                decimal totalDeductions = 0;

                // Dictionary to accumulate individual deductions
                var deductionAccumulator = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);

                // List to map monthly details
                var monthlyDetails = new List<dynamic>();

                foreach (var salary in fySalaries)
                {
                    grossSalary += salary.EarnedGross;
                    fixedGross += salary.FixedGross;
                    ptDeducted += salary.PTAmount;
                    totalDeductions += salary.TotalDeduction;

                    if (salary.PTAmount > 0)
                    {
                        var key = "Professional Tax (PT)";
                        if (!deductionAccumulator.ContainsKey(key)) deductionAccumulator[key] = 0;
                        deductionAccumulator[key] += salary.PTAmount;
                    }

                    // Parse Allowances Detail for HRA/LTA Exemptions
                    if (!string.IsNullOrEmpty(salary.AllowancesDetail))
                    {
                        var allowances = JsonConvert.DeserializeObject<List<dynamic>>(salary.AllowancesDetail);
                        if (allowances != null)
                        {
                            foreach (var item in allowances)
                            {
                                string? name = (string?)item.name;
                                if (!string.IsNullOrEmpty(name) && (name.Contains("HRA", StringComparison.OrdinalIgnoreCase) ||
                                                                    name.Contains("House Rent", StringComparison.OrdinalIgnoreCase) ||
                                                                    name.Contains("LTA", StringComparison.OrdinalIgnoreCase) ||
                                                                    name.Contains("Leave Travel", StringComparison.OrdinalIgnoreCase)))
                                {
                                    sec10Exemptions += (decimal?)item.amount ?? 0m;
                                }
                            }
                        }
                    }

                    // Parse Deductions Detail for PF, TDS, and other individual items
                    if (!string.IsNullOrEmpty(salary.DeductionsDetail))
                    {
                        var deductions = JsonConvert.DeserializeObject<List<dynamic>>(salary.DeductionsDetail);
                        if (deductions != null)
                        {
                            foreach (var item in deductions)
                            {
                                string? name = (string?)item.name;
                                if (string.IsNullOrEmpty(name)) continue;

                                decimal amount = (decimal?)item.amount ?? 0m;
                                if (amount <= 0) continue;

                                if (name.Equals("PF", StringComparison.OrdinalIgnoreCase))
                                {
                                    pfContributions += amount;
                                }
                                else if (name.Contains("TDS", StringComparison.OrdinalIgnoreCase) ||
                                         name.Contains("Tax", StringComparison.OrdinalIgnoreCase) ||
                                         name.Contains("Income Tax", StringComparison.OrdinalIgnoreCase))
                                {
                                    tdsDeducted += amount;
                                }

                                // Accumulate all individually
                                if (!deductionAccumulator.ContainsKey(name))
                                    deductionAccumulator[name] = 0;
                                deductionAccumulator[name] += amount;
                            }
                        }
                    }

                    // Format Month Name
                    string monthName = System.Globalization.CultureInfo.CurrentCulture.DateTimeFormat.GetMonthName(salary.Month);
                    monthlyDetails.Add(new
                    {
                        monthIndex = salary.Month,
                        monthName = monthName,
                        fixedGross = salary.FixedGross,
                        earnedGross = salary.EarnedGross,
                        totalDeductions = salary.TotalDeduction,
                        netPay = salary.EarnedGross - salary.TotalDeduction
                    });
                }

                // Format the breakdown as dynamic array mapping name/amount
                var breakdownList = deductionAccumulator.Select(kvp => new { name = kvp.Key, amount = kvp.Value }).ToList();
                string deductionsBreakdownJson = JsonConvert.SerializeObject(breakdownList);

                // Sort monthly details chronologically by fiscal year layout (April is monthIndex 4, up to March monthIndex 3 next year)
                var sortedMonthlyDetails = monthlyDetails
                    .OrderBy(m => ((int)m.monthIndex >= 4) ? (int)m.monthIndex - 4 : (int)m.monthIndex + 8)
                    .ToList();
                string monthlySalariesJson = JsonConvert.SerializeObject(sortedMonthlyDetails);

                // Create a temporary Part B Details structure matching schema expectations
                var partBObject = new
                {
                    grossSalary = grossSalary,
                    totalDeductions = totalDeductions,
                    netPay = grossSalary - totalDeductions,
                    fixedGross = fixedGross,
                    earnedGross = grossSalary
                };

                var record = new Form16Record
                {
                    EmployeeId = employeeId,
                    OrganizationId = orgId,
                    FinancialYear = financialYear,
                    AssessmentYear = $"{int.Parse(fromYear) + 1}-{(int.Parse(toYear) + 1) % 100}",
                    PartBDetailsJson = JsonConvert.SerializeObject(partBObject),
                    MonthlySalariesJson = monthlySalariesJson,
                    EmployeeName = employee.Name,
                    EmployeeCode = employee.EmployeeCode,
                    EmployeePAN = null
                };

                var fileData = _exportService.GenerateForm16Pdf(record, employee, org);
                string fileName = $"SalarySummary_{employee.Name.Replace(" ", "_")}_{financialYear}.pdf";

                return File(fileData, "application/pdf", fileName);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error downloading PDF for employee {EmployeeId}", employeeId);
                return StatusCode(500, new { message = "Failed to download Salary Summary", details = ex.Message });
            }
        }
    }
}
