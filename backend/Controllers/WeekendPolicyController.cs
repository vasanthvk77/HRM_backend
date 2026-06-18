using Dapper;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Data;
using backend.Models;
using backend.Data;

namespace backend.Controllers
{
    [Authorize]
    [ApiController]
    [Route("api/weekend-policy")]
    public class WeekendPolicyController : BaseController<WeekendPolicyController>
    {
        private readonly DataBaseConnection _db;

        public WeekendPolicyController(DataBaseConnection db, ILogger<WeekendPolicyController> logger)
            : base(logger)
        {
            _db = db;
        }

        [HttpGet("patterns")]
        public async Task<IActionResult> GetPatterns()
        {
            try
            {
                using var conn = _db.CreateConnection();
                var patterns = await conn.QueryAsync<WeekendPattern>("sp_GetWeekendPatterns", commandType: CommandType.StoredProcedure);
                return Ok(patterns);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error fetching weekend patterns");
                return StatusCode(500, "Internal server error");
            }
        }

        [HttpGet("org-policy")]
        public async Task<IActionResult> GetOrgPolicy()
        {
            try
            {
                using var conn = _db.CreateConnection();
                var policy = await conn.QueryFirstOrDefaultAsync<OrganizationWeekendPolicy>(
                    "sp_GetOrganizationWeekendPolicy", 
                    new { OrganizationId = CurrentOrgId }, 
                    commandType: CommandType.StoredProcedure);
                return Ok(policy);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error fetching organization weekend policy");
                return StatusCode(500, "Internal server error");
            }
        }

        [HttpPost("upsert")]
        public async Task<IActionResult> UpsertPolicy([FromBody] UpsertWeekendPolicyRequest request)
        {
            try
            {
                using var conn = _db.CreateConnection();
                await conn.ExecuteAsync(
                    "sp_UpsertOrganizationWeekendPolicy",
                    new { OrganizationId = CurrentOrgId, PatternId = request.PatternId },
                    commandType: CommandType.StoredProcedure);
                return Ok(new { message = "Weekend policy updated successfully" });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error updating weekend policy");
                return StatusCode(500, "Internal server error");
            }
        }
    }
}
