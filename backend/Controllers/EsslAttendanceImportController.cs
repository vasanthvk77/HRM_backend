using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using ClosedXML.Excel;
using Dapper;
using System.Data;
using backend.Data;
using backend.Models;
using backend.Hubs;
using System.Security.Claims;

namespace backend.Controllers
{
    [Authorize]
    [ApiController]
    [Route("api/[controller]")]
    public class EsslAttendanceImportController : BaseController<EsslAttendanceImportController>
    {
        private readonly DataBaseConnection _db;
        private readonly IHubContext<EsslAttendanceImportHub> _hubContext;
        private readonly IHubContext<EmployeesHub> _empHub;

        public EsslAttendanceImportController(
            DataBaseConnection db, 
            IHubContext<EsslAttendanceImportHub> hubContext,
            IHubContext<EmployeesHub> empHub,
            ILogger<EsslAttendanceImportController> logger) : base(logger)
        {
            _db = db;
            _hubContext = hubContext;
            _empHub = empHub;
        }

        public class ImportPreviewRequest
        {
            public IFormFile File { get; set; } = null!;
            public int OrganizationId { get; set; }
        }

        public class EsslAttendanceRow
        {
            public string EmployeeCode { get; set; } = string.Empty;
            public string Name { get; set; } = string.Empty;
            public string Date { get; set; } = string.Empty;
            public string Time { get; set; } = string.Empty;
            public string State { get; set; } = string.Empty;
            public bool IsValid { get; set; } = true;
            public string? ErrorMessage { get; set; }
            public int? EmployeeId { get; set; }
            public string FN { get; set; } = "A"; // Default to Absent
            public string AN { get; set; } = "A";
            public string? ShiftInfo { get; set; }
            public string? FirstPunch { get; set; }
            public string? LastPunch { get; set; }
        }

        [HttpPost("preview")]
        public async Task<IActionResult> PreviewImport([FromForm] IFormFile file, [FromForm] int organizationId)
        {
            if (file == null || file.Length == 0) return BadRequest("No file uploaded.");
            
            var orgId = organizationId > 0 ? organizationId : CurrentOrgId;
            var connectionId = Request.Headers["X-SignalR-Connection-Id"].ToString();

            _logger.LogInformation("eSSL PreviewImport - parameter organizationId: {organizationId}, resolved orgId: {orgId}, CurrentOrgId: {CurrentOrgId}", organizationId, orgId, CurrentOrgId);

            try
            {
                await SendProgress(connectionId, "Uploading file...", 10);
                
                var tempPath = Path.Combine(Directory.GetCurrentDirectory(), "wwwroot", "temp_uploads");
                if (!Directory.Exists(tempPath)) Directory.CreateDirectory(tempPath);
                
                var fileName = $"{Guid.NewGuid()}{Path.GetExtension(file.FileName)}";
                var filePath = Path.Combine(tempPath, fileName);
                
                using (var stream = new FileStream(filePath, FileMode.Create))
                {
                    await file.CopyToAsync(stream);
                }

                await SendProgress(connectionId, "Parsing eSSL Excel file...", 30);
                
                var previewRows = new List<EsslAttendanceRow>();
                using (var workbook = new XLWorkbook(filePath))
                {
                    var worksheet = workbook.Worksheets.FirstOrDefault();
                    if (worksheet == null) return BadRequest("Excel file is empty.");

                    var range = worksheet.RangeUsed();
                    if (range == null) return BadRequest("Excel file is empty.");
                    var rows = range.RowsUsed().Skip(1); // Skip header
                    foreach (var row in rows)
                    {
                        var empCode = row.Cell(2).GetFormattedString().Trim();
                        var name = row.Cell(3).GetFormattedString().Trim();
                        var state = row.Cell(8).GetFormattedString().Trim();

                        if (string.IsNullOrEmpty(empCode)) continue;

                        string dateStr = "";
                        string timeStr = "";

                        try {
                            var dateVal = row.Cell(5).Value;
                            if (dateVal.IsDateTime) 
                                dateStr = dateVal.GetDateTime().ToString("yyyy-MM-dd");
                            else 
                                dateStr = row.Cell(5).GetFormattedString().Trim();

                            var timeVal = row.Cell(6).Value;
                            if (timeVal.IsDateTime) 
                                timeStr = timeVal.GetDateTime().ToString("HH:mm:ss");
                            else 
                                timeStr = row.Cell(6).GetFormattedString().Trim();
                        } catch {
                            dateStr = row.Cell(5).GetFormattedString().Trim();
                            timeStr = row.Cell(6).GetFormattedString().Trim();
                        }

                        previewRows.Add(new EsslAttendanceRow
                        {
                            EmployeeCode = empCode,
                            Name = name,
                            Date = dateStr,
                            Time = timeStr,
                            State = state
                        });
                    }
                }

                await SendProgress(connectionId, "Validating & Calculating Logs...", 60);

                using var conn = _db.CreateConnection();
                var employees = (await conn.QueryAsync<Employee>(
                    "SELECT id, name, employee_code as EmployeeCode FROM employees WHERE organization_id = @OrgId",
                    new { OrgId = orgId }
                )).ToList();

                var empMap = employees.ToDictionary(e => e.EmployeeCode ?? "", e => e.Id, StringComparer.OrdinalIgnoreCase);

                var shifts = (await conn.QueryAsync<dynamic>(
                    @"SELECT employee_id, start_time, end_time, late_grace_period 
                      FROM ShiftAssignments 
                      WHERE organization_id = @OrgId",
                    new { OrgId = orgId }
                )).ToDictionary(s => (int)s.employee_id, s => s);

                var processedRows = new List<EsslAttendanceRow>();
                var dayGroups = previewRows.GroupBy(r => new { r.EmployeeCode, r.Date });

                foreach (var group in dayGroups)
                {
                    var firstRow = group.First();
                    var dayRecord = new EsslAttendanceRow
                    {
                        EmployeeCode = firstRow.EmployeeCode,
                        Name = firstRow.Name,
                        Date = firstRow.Date,
                        IsValid = true
                    };

                    if (empMap.TryGetValue(dayRecord.EmployeeCode, out var empId))
                    {
                        dayRecord.EmployeeId = empId;
                        var punches = group.Where(g => !string.IsNullOrEmpty(g.Time)).OrderBy(g => g.Time).ToList();
                        
                        if (punches.Any())
                        {
                            var firstPunchStr = punches.First().Time;
                            var lastPunchStr = punches.Last().Time;
                            dayRecord.FirstPunch = firstPunchStr;
                            dayRecord.LastPunch = lastPunchStr;

                            string fn = "A", an = "A", shiftInfo = "No Shift";

                            if (shifts.TryGetValue(empId, out var shift))
                            {
                                TimeSpan startTime = (TimeSpan)shift.start_time;
                                TimeSpan endTime = (TimeSpan)shift.end_time;
                                shiftInfo = $"{startTime:hh\\:mm} - {endTime:hh\\:mm}";

                                if (TimeSpan.TryParse(firstPunchStr, out var pIn) && TimeSpan.TryParse(lastPunchStr, out var pOut))
                                {
                                    var fnCutoff = startTime.Add(TimeSpan.FromHours(3)); 
                                    if (pIn <= fnCutoff) fn = "P";
                                    
                                    if (pOut >= endTime.Subtract(TimeSpan.FromMinutes(30)) || pOut.Subtract(pIn).TotalHours >= 4)
                                    {
                                        an = "P";
                                    }
                                    
                                    if (punches.Count == 1) an = "A"; 
                                }
                            }
                            else
                            {
                                fn = "P"; an = "P";
                            }

                            dayRecord.FN = fn;
                            dayRecord.AN = an;
                            dayRecord.ShiftInfo = shiftInfo;
                        }
                    }
                    else
                    {
                        dayRecord.IsValid = false;
                        dayRecord.ErrorMessage = $"{dayRecord.Name} ({dayRecord.EmployeeCode}) is not existed in the Organization";
                    }
                    processedRows.Add(dayRecord);
                }

                // Check if any month in the uploaded data is locked in MonthlyAttendanceMaster
                var monthsInExcel = processedRows
                    .Select(r => {
                        if (TryParseExcelDate(r.Date, out var d)) {
                            return new { Month = d.Month, Year = d.Year };
                        }
                        return null;
                    })
                    .Where(m => m != null)
                    .Select(m => m!)
                    .Distinct()
                    .ToList();

                bool isLocked = false;
                string lockedMonthName = "";
                string excelMonthName = "";
                
                if (monthsInExcel.Any())
                {
                    var firstMonth = monthsInExcel.First();
                    excelMonthName = $"{System.Globalization.CultureInfo.CurrentCulture.DateTimeFormat.GetMonthName(firstMonth.Month)} {firstMonth.Year}";
                    
                    foreach (var mInfo in monthsInExcel)
                    {
                        var isFinalized = await conn.ExecuteScalarAsync<bool>(
                            @"SELECT COALESCE((SELECT TOP 1 IsFinalized 
                               FROM MonthlyAttendanceMaster 
                               WHERE OrganizationId = @OrgId 
                                 AND [Month] = @Month 
                                 AND [Year] = @Year), 0)",
                            new { OrgId = orgId, Month = mInfo.Month, Year = mInfo.Year }
                        );
                        
                        if (isFinalized)
                        {
                            isLocked = true;
                            lockedMonthName = $"{System.Globalization.CultureInfo.CurrentCulture.DateTimeFormat.GetMonthName(mInfo.Month)} {mInfo.Year}";
                            break;
                        }
                    }
                }

                var now = DateTime.Today;
                bool isMonthDifferent = false;
                if (monthsInExcel.Any())
                {
                    isMonthDifferent = monthsInExcel.Any(m => m.Month != now.Month || m.Year != now.Year);
                }
                var currentMonthName = $"{System.Globalization.CultureInfo.CurrentCulture.DateTimeFormat.GetMonthName(now.Month)} {now.Year}";

                await SendProgress(connectionId, "Analysis complete", 100);

                if (System.IO.File.Exists(filePath)) System.IO.File.Delete(filePath);

                return Ok(new { 
                    rows = processedRows, 
                    summary = new {
                        total = processedRows.Count,
                        valid = processedRows.Count(r => r.IsValid),
                        invalid = processedRows.Count(r => !r.IsValid)
                    },
                    isLocked,
                    lockedMonthName,
                    isMonthDifferent,
                    excelMonthName,
                    currentMonthName
                });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "eSSL import preview failed");
                return StatusCode(500, new { message = "Import failed", details = ex.Message });
            }
        }

        [HttpPost("confirm")]
        public async Task<IActionResult> ConfirmImport([FromBody] List<EsslAttendanceRow> rows, [FromQuery] int organizationId)
        {
            var orgId = organizationId > 0 ? organizationId : CurrentOrgId;
            var userId = CurrentUserId;
            var connectionId = Request.Headers["X-SignalR-Connection-Id"].ToString();

            _logger.LogInformation("eSSL ConfirmImport - parameter organizationId: {organizationId}, resolved orgId: {orgId}, CurrentOrgId: {CurrentOrgId}", organizationId, orgId, CurrentOrgId);

            if (rows == null || !rows.Any()) return BadRequest("No data to import.");
            if (rows.Any(r => !r.IsValid)) return BadRequest("Cannot import data with validation errors.");

            try
            {
                await SendProgress(connectionId, "Preparing eSSL bulk data...", 10);

                var dt = new DataTable();
                dt.Columns.Add("EmployeeId", typeof(int));
                dt.Columns.Add("AttendanceDate", typeof(DateTime));
                dt.Columns.Add("FH", typeof(string));
                dt.Columns.Add("SH", typeof(string));

                var grouped = rows.GroupBy(r => new { r.EmployeeId, r.Date });
                foreach (var group in grouped)
                {
                    if (TryParseExcelDate(group.Key.Date, out var date))
                    {
                        var firstRecord = group.First();
                        dt.Rows.Add(group.Key.EmployeeId, date, firstRecord.FN, firstRecord.AN);
                    }
                }

                await SendProgress(connectionId, "Executing eSSL bulk import in SQL...", 40);

                using var conn = _db.CreateConnection();
                var result = await conn.QueryFirstOrDefaultAsync(
                    "sp_ImportEsslAttendance",
                    new {
                        OrganizationId = orgId,
                        AttendanceData = dt.AsTableValuedParameter("EsslAttendanceImportType"),
                        UserId = userId
                    },
                    commandType: CommandType.StoredProcedure
                );

                await SendProgress(connectionId, "Import successful!", 100);

                await _empHub.Clients.Group($"Org_{orgId}").SendAsync("AttendanceChanged", new { action = "BulkUpdate" });

                return Ok(new { message = "eSSL logs imported successfully", count = dt.Rows.Count });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "eSSL bulk import failed");
                return StatusCode(500, new { message = "Import failed", details = ex.Message });
            }
        }

        private async Task SendProgress(string connectionId, string message, int percentage)
        {
            if (!string.IsNullOrEmpty(connectionId))
            {
                await _hubContext.Clients.Client(connectionId).SendAsync("ReceiveProgress", new { message, percentage });
            }
        }

        private static readonly string[] ExcelDateFormats = { 
            "yyyy-MM-dd", "dd-MM-yyyy", "MM-dd-yyyy",
            "yyyy/MM/dd", "dd/MM/yyyy", "MM/dd/yyyy",
            "yyyy.MM.dd", "dd.MM.yyyy", "MM.dd.yyyy",
            "d-M-yyyy", "d/M/yyyy", "yyyy-M-d", "yyyy/M/d"
        };

        private static bool TryParseExcelDate(string dateStr, out DateTime date)
        {
            date = DateTime.MinValue;
            if (string.IsNullOrWhiteSpace(dateStr)) return false;

            if (DateTime.TryParseExact(dateStr, ExcelDateFormats, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out date))
            {
                return true;
            }

            return DateTime.TryParse(dateStr, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out date)
                || DateTime.TryParse(dateStr, out date);
        }
    }
}
