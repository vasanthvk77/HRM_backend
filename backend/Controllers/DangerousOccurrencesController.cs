




using backend.Hubs;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.Mvc;
using Dapper;
using backend.Models;
using backend.Data;
using System.Data;
using Microsoft.AspNetCore.Authorization;
using System.Security.Claims;

namespace backend.Controllers
{
    [Authorize]
    [ApiController]
    [Route("api/[controller]")]
    public class DangerousOccurrencesController : BaseController<DangerousOccurrencesController>
    {
        private readonly DataBaseConnection _db;
        private readonly IHubContext<DangerousOccurrencesHub> _hubContext;
        private readonly Services.ExportService _exportService;

        public DangerousOccurrencesController(
            DataBaseConnection db, 
            IHubContext<DangerousOccurrencesHub> hubContext, 
            ILogger<DangerousOccurrencesController> logger,
            Services.ExportService exportService)
            : base(logger)
        {
            _db = db;
            _hubContext = hubContext;
            _exportService = exportService;
        }



        private async Task<Organization> GetOrganization(int orgId)
        {
            using var conn = _db.CreateConnection();
            return await conn.QueryFirstOrDefaultAsync<Organization>("SELECT * FROM Organizations WHERE Id = @Id", new { Id = orgId }) 
                   ?? new Organization { Name = "Organization" };
        }

        [HttpGet]
        public async Task<IActionResult> GetAllOccurrences([FromQuery] int? year, [FromQuery] DateTime? fromDate, [FromQuery] DateTime? toDate)
        {
            var targetOrgId = CurrentOrgId;
            _logger.LogInformation("[DangerousOccurrences] GET all | OrgId={OrgId} | Year={Year} | From={FromDate} | To={ToDate}", targetOrgId, year, fromDate, toDate);
            try
            {
                using var conn = _db.CreateConnection();
                var occurrences = await conn.QueryAsync<DangerousOccurrence>(
                    "sp_GetDangerousOccurrences",
                    new { 
                        OrgId = targetOrgId, 
                        CalendarYear = year, 
                        FromDate = fromDate, 
                        ToDate = toDate?.Date.AddDays(1).AddTicks(-1) 
                    },
                    commandType: CommandType.StoredProcedure
                );
                return Ok(occurrences);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "[DangerousOccurrences] GET all failed | OrgId={OrgId}", targetOrgId);
                return StatusCode(500, "Failed to fetch dangerous occurrences");
            }
        }

        [HttpPost]
        public async Task<IActionResult> CreateOccurrence([FromBody] DangerousOccurrence occ)
        {
            if (occ == null) return BadRequest("Data is null");
            occ.OrgId = occ.OrgId > 0 ? occ.OrgId : CurrentOrgId;
            _logger.LogInformation("[DangerousOccurrences] CREATE requested | OrgId={OrgId}", occ.OrgId);
            try
            {
                occ.CreatedBy = CurrentUserId;
                using var conn = _db.CreateConnection();
                await conn.ExecuteAsync(
                    "sp_CreateDangerousOccurrence",
                    new {
                        OrgId = occ.OrgId,
                        CalendarYear = occ.CalendarYear,
                        DangerousOccurrenceSerialNo = occ.DangerousOccurrenceSerialNo,
                        OccurrenceDatetime = occ.OccurrenceDatetime,
                        Form18aDespatchDate = occ.Form18aDespatchDate,
                        DangerousOccurrencePlace = occ.DangerousOccurrencePlace,
                        OccurrenceDescriptionActionTaken = occ.OccurrenceDescriptionActionTaken,
                        DamageDetailsDamageLossRepairReplacementCost = occ.DamageDetailsDamageLossRepairReplacementCost,
                        ManagerRemarksAndInitials = occ.ManagerRemarksAndInitials,
                        CreatedBy = occ.CreatedBy
                    },
                    commandType: CommandType.StoredProcedure
                );

                await _hubContext.Clients.Group($"Org_{occ.OrgId}").SendAsync("ReceiveDangerousOccurrenceUpdate");
                return Ok(new { message = "Occurrence recorded successfully" });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "[DangerousOccurrences] CREATE failed | OrgId={OrgId}", occ.OrgId);
                return StatusCode(500, $"Failed to create dangerous occurrence: {ex.Message}");
            }
        }

        [HttpPut("{id}")]
        public async Task<IActionResult> UpdateOccurrence(int id, [FromBody] DangerousOccurrence occ)
        {
            if (occ == null) return BadRequest("Data is null");
            occ.OrgId = occ.OrgId > 0 ? occ.OrgId : CurrentOrgId;
            _logger.LogInformation("[DangerousOccurrences] UPDATE requested | Id={Id}", id);
            try
            {
                occ.LastUpdatedBy = CurrentUserId;
                using var conn = _db.CreateConnection();
                int rows = await conn.ExecuteAsync(
                    "sp_UpdateDangerousOccurrence",
                    new {
                        Id = id,
                        OrgId = occ.OrgId,
                        CalendarYear = occ.CalendarYear,
                        DangerousOccurrenceSerialNo = occ.DangerousOccurrenceSerialNo,
                        OccurrenceDatetime = occ.OccurrenceDatetime,
                        Form18aDespatchDate = occ.Form18aDespatchDate,
                        DangerousOccurrencePlace = occ.DangerousOccurrencePlace,
                        OccurrenceDescriptionActionTaken = occ.OccurrenceDescriptionActionTaken,
                        DamageDetailsDamageLossRepairReplacementCost = occ.DamageDetailsDamageLossRepairReplacementCost,
                        ManagerRemarksAndInitials = occ.ManagerRemarksAndInitials,
                        UpdatedBy = occ.LastUpdatedBy
                    },
                    commandType: CommandType.StoredProcedure
                );

                if (rows == 0) return NotFound("Occurrence not found");

                await _hubContext.Clients.Group($"Org_{occ.OrgId}").SendAsync("ReceiveDangerousOccurrenceUpdate");
                return Ok(new { message = "Occurrence updated successfully" });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "[DangerousOccurrences] UPDATE failed | Id={Id}", id);
                return StatusCode(500, "Failed to update dangerous occurrence");
            }
        }

        [HttpDelete("{id}")]
        public async Task<IActionResult> DeleteOccurrence(int id)
        {
            var targetOrgId = CurrentOrgId;
            _logger.LogInformation("[DangerousOccurrences] DELETE requested | Id={Id} | OrgId={OrgId}", id, targetOrgId);
            try
            {
                using var conn = _db.CreateConnection();
                int rows = await conn.ExecuteAsync(
                    "sp_DeleteDangerousOccurrence",
                    new { Id = id, OrgId = targetOrgId },
                    commandType: CommandType.StoredProcedure
                );
                
                if (rows == 0) return NotFound("Occurrence not found");

                await _hubContext.Clients.Group($"Org_{targetOrgId}").SendAsync("ReceiveDangerousOccurrenceUpdate");
                return Ok(new { message = "Occurrence deleted successfully" });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "[DangerousOccurrences] DELETE failed | Id={Id}", id);
                return StatusCode(500, "Failed to delete dangerous occurrence");
            }
        }

        [HttpGet("SerialNo")]
        public async Task<IActionResult> GetNextSerialNo([FromQuery] int calendarYear)
        {
            var targetOrgId = CurrentOrgId;
            try
            {
                using var conn = _db.CreateConnection();
                int nextSerial = await conn.ExecuteScalarAsync<int>(
                    "sp_GetNextDangerousOccurrenceSerialNo",
                    new { OrgId = targetOrgId, CalendarYear = calendarYear },
                    commandType: CommandType.StoredProcedure
                );
                return Ok(new { nextSerialNo = nextSerial });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "[DangerousOccurrences] GetNextSerialNo failed");
                return StatusCode(500, "Failed to fetch serial number");
            }
        }

        [HttpPost("export-pdf")]
        public async Task<IActionResult> ExportPdf([FromBody] GenericExportRequest req)
        {
            var targetOrgId = req.OrganizationId ?? CurrentOrgId;
            _logger.LogInformation("[DangerousOccurrences] Export PDF | OrgId={OrgId} | Year={Year} | From={FromDate} | To={ToDate} | Search={Search}", targetOrgId, req.Year, req.FromDate, req.ToDate, req.SearchQuery);
            try
            {
                DateTime? fromDate = string.IsNullOrEmpty(req.FromDate) ? null : DateTime.Parse(req.FromDate);
                DateTime? toDate = string.IsNullOrEmpty(req.ToDate) ? null : DateTime.Parse(req.ToDate);

                var occurrences = await GetFilteredOccurrences(targetOrgId, req.Year, fromDate, toDate, req.SearchQuery);
                var org = await GetOrganization(targetOrgId);
                var pdfBytes = _exportService.GenerateDangerousOccurrencesPdf(occurrences, org);
                var fileName = $"Form_26A_Dangerous_Occurrences_{org.Name.Replace(" ", "_")}_{DateTime.Now:yyyyMMdd}.pdf";
                return File(pdfBytes, "application/pdf", fileName);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "[DangerousOccurrences] Export PDF failed | OrgId={OrgId}", targetOrgId);
                return StatusCode(500, "Failed to generate PDF report");
            }
        }

        [HttpPost("export-excel")]
        public async Task<IActionResult> ExportExcel([FromBody] GenericExportRequest req)
        {
            var targetOrgId = req.OrganizationId ?? CurrentOrgId;
            _logger.LogInformation("[DangerousOccurrences] Export Excel | OrgId={OrgId} | Year={Year} | From={FromDate} | To={ToDate} | Search={Search}", targetOrgId, req.Year, req.FromDate, req.ToDate, req.SearchQuery);
            try
            {
                DateTime? fromDate = string.IsNullOrEmpty(req.FromDate) ? null : DateTime.Parse(req.FromDate);
                DateTime? toDate = string.IsNullOrEmpty(req.ToDate) ? null : DateTime.Parse(req.ToDate);

                var occurrences = await GetFilteredOccurrences(targetOrgId, req.Year, fromDate, toDate, req.SearchQuery);
                var org = await GetOrganization(targetOrgId);
                var excelBytes = _exportService.GenerateDangerousOccurrencesExcel(occurrences, org);
                var fileName = $"Form_26A_Dangerous_Occurrences_{org.Name.Replace(" ", "_")}_{DateTime.Now:yyyyMMdd}.xlsx";
                return File(excelBytes, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", fileName);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "[DangerousOccurrences] Export Excel failed | OrgId={OrgId}", targetOrgId);
                return StatusCode(500, "Failed to generate Excel report");
            }
        }

        private async Task<List<DangerousOccurrence>> GetFilteredOccurrences(int targetOrgId, int? year, DateTime? fromDate, DateTime? toDate, string? searchQuery)
        {
            using var conn = _db.CreateConnection();
            var occurrences = (await conn.QueryAsync<DangerousOccurrence>(
                "sp_GetDangerousOccurrences",
                new { 
                    OrgId = targetOrgId, 
                    CalendarYear = year, 
                    FromDate = fromDate, 
                    ToDate = toDate?.Date.AddDays(1).AddTicks(-1) 
                },
                commandType: CommandType.StoredProcedure
            )).OrderBy(o => o.DangerousOccurrenceSerialNo).ToList();

            if (!string.IsNullOrEmpty(searchQuery))
            {
                occurrences = occurrences.Where(item => 
                    (item.DangerousOccurrencePlace?.Contains(searchQuery, StringComparison.OrdinalIgnoreCase) ?? false) || 
                    (item.DangerousOccurrenceSerialNo.ToString().Contains(searchQuery))
                ).ToList();
            }

            if (occurrences.Count == 0)
            {
                var displayYear = year ?? (fromDate.HasValue ? fromDate.Value.Year : DateTime.Now.Year);
                occurrences.Add(new DangerousOccurrence
                {
                    CalendarYear = displayYear,
                    DangerousOccurrenceSerialNo = 0,
                    OccurrenceDatetime = null,
                    Form18aDespatchDate = null,
                    DangerousOccurrencePlace = $"No Dangerous Occurrences happened during the Year {displayYear}",
                    OccurrenceDescriptionActionTaken = "---------",
                    DamageDetailsDamageLossRepairReplacementCost = "---------",
                    ManagerRemarksAndInitials = "---------"
                });
            }
            return occurrences;
        }
    }
}

