using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Authorization;
using Dapper;
using System.Data;
using backend.Data;
using backend.Models;
using Microsoft.AspNetCore.SignalR;

namespace backend.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class BiometricController : BaseController<BiometricController>
    {
        private readonly DataBaseConnection _db;
        private readonly Microsoft.AspNetCore.SignalR.IHubContext<backend.Hubs.AttendanceHub> _hubContext;
        private static bool _initialized = false;
        private static readonly object _lock = new object();
        // Sync timer for background biometric processing
        private static System.Threading.Timer? _syncTimer;

        public BiometricController(DataBaseConnection db, ILogger<BiometricController> logger, Microsoft.AspNetCore.SignalR.IHubContext<backend.Hubs.AttendanceHub> hubContext) : base(logger)
        {
            _db = db;
            _hubContext = hubContext;
            EnsureDatabaseAndBackgroundSync();
        }

        #region Database & Background Sync Auto-Initialization

        private void EnsureDatabaseAndBackgroundSync()
        {
            if (_initialized) return;

            lock (_lock)
            {
                if (_initialized) return;

                try
                {
                    // 1. Initialize DB Schema
                    var scriptPath = Path.Combine(Directory.GetCurrentDirectory(), "..", "DBModules", "BiometricIntegration.sql");
                    if (System.IO.File.Exists(scriptPath))
                    {
                        _logger.LogInformation("Biometric Module: Executing schema integration script...");
                        var scriptContent = System.IO.File.ReadAllText(scriptPath);
                        
                        // Split by GO separator
                        var commands = scriptContent.Split(new[] { "GO\r\n", "GO\n", "GO" }, StringSplitOptions.RemoveEmptyEntries);
                        using var conn = _db.CreateConnection();
                        foreach (var command in commands)
                        {
                            var cmdText = command.Trim();
                            if (!string.IsNullOrWhiteSpace(cmdText))
                            {
                                conn.Execute(cmdText);
                            }
                        }
                        _logger.LogInformation("Biometric Module: Schema integration completed successfully.");
                    }
                    else
                    {
                        _logger.LogWarning("Biometric Module: Schema script not found at {Path}", scriptPath);
                    }

                    // 2. Start Periodic Background Sync Worker (Runs every 5 minutes)
                    _syncTimer = new System.Threading.Timer(ExecuteSyncCallback, null, TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(5));
                    _logger.LogInformation("Biometric Module: Background sync worker scheduled successfully (runs every 5 minutes).");

                    _initialized = true;
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Biometric Module: Auto-initialization failed.");
                }
            }
        }

        private async void ExecuteSyncCallback(object? state)
        {
            try
            {
                using var conn = _db.CreateConnection();

                // Process attendance punches for all active orgs
                var orgIds = await conn.QueryAsync<int>("sp_GetActiveBiometricOrgIds", commandType: CommandType.StoredProcedure);
                
                var today = DateTime.Today;
                var yesterday = today.AddDays(-1);

                foreach (var orgId in orgIds)
                {
                    _logger.LogInformation("Biometric Module Background Sync: Processing organization {OrgId} for {Yesterday} and {Today}", orgId, yesterday.ToString("yyyy-MM-dd"), today.ToString("yyyy-MM-dd"));
                    
                    // Process yesterday's logs
                    await conn.ExecuteAsync(
                        "sp_ProcessBiometricPunches",
                        new { OrganizationId = orgId, TargetDate = yesterday },
                        commandType: CommandType.StoredProcedure
                    );

                    // Process today's logs
                    await conn.ExecuteAsync(
                        "sp_ProcessBiometricPunches",
                        new { OrganizationId = orgId, TargetDate = today },
                        commandType: CommandType.StoredProcedure
                    );
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Biometric Module Background Sync: Error occurred during execution.");
            }
        }

        #endregion

        #region Device Management (CRUD)

        [Authorize(Roles = "SuperAdmin")]
        [HttpGet("devices")]
        public async Task<IActionResult> GetDevices([FromQuery] int? orgId = null)
        {
            var targetOrgId = orgId ?? CurrentOrgId;
            try
            {
                using var conn = _db.CreateConnection();
                
                // Mark stale devices offline (silent for more than 2 minutes)
                await conn.ExecuteAsync("sp_UpdateBiometricDeviceStatusOffline", commandType: CommandType.StoredProcedure);

                var devices = await conn.QueryAsync<BiometricDevice>(
                    "sp_GetBiometricDevices",
                    new { OrganizationId = targetOrgId },
                    commandType: CommandType.StoredProcedure
                );
                return Ok(devices);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error getting biometric devices");
                return StatusCode(500, ex.Message);
            }
        }

        [Authorize(Roles = "SuperAdmin")]
        [HttpPost("devices")]
        public async Task<IActionResult> CreateDevice([FromBody] CreateDeviceRequest request)
        {
            var orgId = request.OrganizationId ?? CurrentOrgId;
            try
            {
                using var conn = _db.CreateConnection();
                string name = request.DeviceName;
                string serial = request.DeviceSerial;
                string? ip = request.IpAddress;
                int? port = request.Port;

                if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(serial))
                {
                    return BadRequest("DeviceName and DeviceSerial are required.");
                }

                await conn.ExecuteAsync(
                    "sp_RegisterBiometricDevice",
                    new { OrganizationId = orgId, DeviceName = name, DeviceSerial = serial, IpAddress = ip, Port = port },
                    commandType: CommandType.StoredProcedure
                );

                return Ok(new { message = "Device registered successfully." });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error creating biometric device");
                return StatusCode(500, ex.Message);
            }
        }

        [Authorize(Roles = "SuperAdmin")]
        [HttpDelete("devices/{id}")]
        public async Task<IActionResult> DeleteDevice(int id)
        {
            var orgId = CurrentOrgId;
            try
            {
                using var conn = _db.CreateConnection();
                var affected = await conn.ExecuteAsync(
                    "sp_DeleteBiometricDevice",
                    new { DeviceId = id, OrganizationId = orgId },
                    commandType: CommandType.StoredProcedure
                );

                if (affected == 0) return NotFound("Device not found or unauthorized.");
                return Ok(new { message = "Device deleted successfully." });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error deleting biometric device");
                return StatusCode(500, ex.Message);
            }
        }

        #endregion

        #region Embedding Fetch

        /// <summary>
        /// Queues USERINFO + FINGERTMP commands for ALL registered devices immediately.
        /// Called manually from the UI "Sync Biometric Templates" button.
        /// </summary>
        [Authorize(Roles = "SuperAdmin")]
        [HttpPost("fetch-embeddings")]
        public async Task<IActionResult> FetchEmbeddings()
        {
            try
            {
                using var conn = _db.CreateConnection();

                var devices = await conn.QueryAsync(
                    "SELECT DeviceId, OrganizationId FROM BioDevicesMaster",
                    commandType: CommandType.Text
                );

                int queued = 0;
                foreach (var device in devices)
                {
                    await conn.ExecuteAsync(
                        "sp_QueueBiometricCommand",
                        new { OrganizationId = (int)device.OrganizationId, DeviceId = (int)device.DeviceId, CommandType = "USERINFO", CommandPayload = "DATA QUERY userinfo fielddesc=*" },
                        commandType: CommandType.StoredProcedure
                    );
                    await conn.ExecuteAsync(
                        "sp_QueueBiometricCommand",
                        new { OrganizationId = (int)device.OrganizationId, DeviceId = (int)device.DeviceId, CommandType = "FINGERTMP", CommandPayload = "DATA QUERY fingertmp fielddesc=*" },
                        commandType: CommandType.StoredProcedure
                    );
                    queued++;
                }

                _logger.LogInformation("FetchEmbeddings: Queued USERINFO+FINGERTMP for {Count} device(s) on demand.", queued);
                return Ok(new { message = $"Embedding sync queued for {queued} device(s). Templates will upload on the next device heartbeat." });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error queuing embedding fetch commands");
                return StatusCode(500, ex.Message);
            }
        }

        #endregion

        #region ZKTeco / Identix PUSH Protocol / ADMS Endpoints

        // Endpoint for device initialization / check-ins
        [AllowAnonymous]
        [HttpGet("/iclock/cdata")]
        [HttpGet("/iclock/cdata.aspx")]
        public async Task<IActionResult> DeviceCheckIn([FromQuery] string SN)
        {
            if (string.IsNullOrEmpty(SN)) return BadRequest("SN is missing.");

            try
            {
                using var conn = _db.CreateConnection();
                // Check and check-in device
                var device = conn.QueryFirstOrDefault(
                    "sp_BiometricDeviceCheckIn",
                    new { DeviceSerial = SN },
                    commandType: CommandType.StoredProcedure
                );

                if (device == null)
                {
                    _logger.LogWarning("Biometric Device Check-in: Unregistered device serial {SN} attempted connection.", SN);
                    return BadRequest("Device unregistered.");
                }

                int orgId = device.OrganizationId;

                // Broadcast real-time update to organization group via SignalR
                await _hubContext.Clients.Group($"Org_{orgId}").SendAsync("ReceiveBiometricUpdate");

                // Return basic ZKTeco settings response
                var response = "GET OPTION FROM: " + SN + "\r\n" +
                               "RegistryCode=Default\r\n" +
                               "ErrorDelay=60\r\n" +
                               "Delay=30\r\n" +
                               "TransTimes=00:00;14:00\r\n" +
                               "TransInterval=2\r\n" +
                               "Realtime=1\r\n" +
                               "Encrypt=0\r\n";

                return Content(response, "text/plain");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error handling biometric device cdata GET");
                return StatusCode(500, ex.Message);
            }
        }

        // Endpoint for device command request polling from ZKTeco/Identix
        [AllowAnonymous]
        [HttpGet("/iclock/getrequest")]
        [HttpGet("/iclock/getrequest.aspx")]
        public async Task<IActionResult> DeviceGetRequest([FromQuery] string SN)
        {
            if (string.IsNullOrEmpty(SN)) return BadRequest("SN is missing.");
            
            try
            {
                using var conn = _db.CreateConnection();
                var cmd = await conn.QueryFirstOrDefaultAsync(
                    "sp_GetPendingBiometricCommand",
                    new { DeviceSerial = SN },
                    commandType: CommandType.StoredProcedure
                );

                if (cmd != null)
                {
                    var response = $"C:{cmd.QueueId}:{cmd.CommandPayload}\r\n";
                    _logger.LogInformation("Sending command to device SN {SN}: {Command}", SN, response.Trim());
                    return Content(response, "text/plain");
                }

                return Content("OK", "text/plain");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error getting pending biometric command for SN {SN}", SN);
                return Content("OK", "text/plain");
            }
        }

        // Endpoint for device command execution acknowledgement
        [AllowAnonymous]
        [HttpGet("/iclock/devicecmd")]
        [HttpGet("/iclock/devicecmd.aspx")]
        [HttpPost("/iclock/devicecmd")]
        [HttpPost("/iclock/devicecmd.aspx")]
        public async Task<IActionResult> DeviceCommandAck([FromQuery] string SN)
        {
            if (string.IsNullOrEmpty(SN)) return BadRequest("SN is missing.");

            try
            {
                using var reader = new StreamReader(Request.Body);
                var body = await reader.ReadToEndAsync();
                _logger.LogInformation("Biometric Device SN {SN} sent command ack payload:\n{Body}", SN, body);

                // Parse standard format, e.g. "ID=1&Return=0" or line-separated
                var lines = body.Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries);
                foreach (var line in lines)
                {
                    var parts = line.Split('&');
                    string idStr = "";
                    string returnStr = "";

                    foreach (var part in parts)
                    {
                        var eqIdx = part.IndexOf('=');
                        if (eqIdx > 0)
                        {
                            var key = part.Substring(0, eqIdx).Trim();
                            var val = part.Substring(eqIdx + 1).Trim();
                            if (key.Equals("ID", StringComparison.OrdinalIgnoreCase)) idStr = val;
                            if (key.Equals("Return", StringComparison.OrdinalIgnoreCase)) returnStr = val;
                        }
                    }

                    if (long.TryParse(idStr, out var queueId))
                    {
                        string status = (returnStr == "0") ? "Success" : "Failed";
                        using var conn = _db.CreateConnection();
                        await conn.ExecuteAsync(
                            "UPDATE BiometricSyncQueue SET Status = @Status, ProcessedTime = GETDATE() WHERE QueueId = @QueueId",
                            new { Status = status, QueueId = queueId }
                        );
                        _logger.LogInformation("Updated BiometricSyncQueue Cmd {QueueId} to {Status}", queueId, status);
                    }
                }

                return Content("OK", "text/plain");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error acknowledging biometric device command for SN {SN}", SN);
                return Content("OK", "text/plain");
            }
        }

        // Endpoint for raw attendance log upload from ZKTeco/Identix and data query uploads
        [AllowAnonymous]
        [HttpPost("/iclock/cdata")]
        [HttpPost("/iclock/cdata.aspx")]
        [HttpPost("/iclock/querydata")]
        [HttpPost("/iclock/querydata.aspx")]
        public async Task<IActionResult> DevicePostLogs([FromQuery] string SN, [FromQuery] string table)
        {
            if (string.IsNullOrEmpty(SN)) return BadRequest("SN is missing.");
            
            string body;
            using (var reader = new StreamReader(Request.Body))
            {
                body = await reader.ReadToEndAsync();
            }
            _logger.LogInformation("Biometric Device SN {SN} POSTed logs/query for table {Table} (Length={Length}):\n{Body}", SN, table, body.Length, body);

            // Handle user information upload (in response to DATA QUERY USERINFO command)
            if (string.Equals(table, "user", StringComparison.OrdinalIgnoreCase) || 
                string.Equals(table, "userinfo", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    using var conn = _db.CreateConnection();
                    var lines = body.Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries);
                    
                    int savedCount = 0;
                    foreach (var line in lines)
                    {
                        var parts = line.Split('\t');
                        if (parts.Length >= 1)
                        {
                            string employeeCode = "";
                            string employeeName = "";
                            string planName = "Default";

                            // Check if format is key-value based (e.g. PIN=101\tName=John)
                            var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                            foreach (var part in parts)
                            {
                                var eqIdx = part.IndexOf('=');
                                if (eqIdx > 0)
                                {
                                    var key = part.Substring(0, eqIdx).Trim();
                                    var val = part.Substring(eqIdx + 1).Trim();
                                    dict[key] = val;
                                }
                            }

                            if (dict.ContainsKey("PIN"))
                            {
                                employeeCode = dict["PIN"];
                                dict.TryGetValue("Name", out employeeName);
                            }
                            else
                            {
                                // Position-based: parts[0] is Code, parts[1] is Name if it exists
                                employeeCode = parts[0].Trim();
                                if (parts.Length >= 2)
                                {
                                    employeeName = parts[1].Trim();
                                }
                            }

                            if (string.IsNullOrWhiteSpace(employeeCode))
                            {
                                continue;
                            }
                            
                            await conn.ExecuteAsync(
                                "sp_InsertBiometricUserRegistration",
                                new { DeviceSerial = SN, EmployeeCode = employeeCode, PlanName = planName, EmployeeName = employeeName },
                                commandType: CommandType.StoredProcedure
                            );
                            savedCount++;
                        }
                    }

                    _logger.LogInformation("Biometric Device User Sync: Received {LinesCount} users from device {SN}, updated {SavedCount} records.", lines.Length, SN, savedCount);
                    return Content("OK", "text/plain");
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Error saving biometric device user roster");
                    return StatusCode(500, ex.Message);
                }
            }

            // Handle biometric templates/embeddings uploads
            bool isTemplateTable = string.Equals(table, "fingerprint", StringComparison.OrdinalIgnoreCase) || 
                string.Equals(table, "face", StringComparison.OrdinalIgnoreCase) || 
                string.Equals(table, "template", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(table, "fptemplate", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(table, "facetemplate", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(table, "biodata", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(table, "templatev10", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(table, "templatev9", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(table, "fingertmp", StringComparison.OrdinalIgnoreCase);

            // ZK devices sometimes post template query responses under the "OPERLOG" table parameter, with "FP " prefix
            if (string.Equals(table, "OPERLOG", StringComparison.OrdinalIgnoreCase) && 
                (body.Contains("TMP=") || body.Contains("FP ") || body.Contains("Template=")))
            {
                isTemplateTable = true;
            }

            if (isTemplateTable)
            {
                try
                {
                    using var conn = _db.CreateConnection();
                    var lines = body.Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries);
                    
                    int savedCount = 0;
                    foreach (var line in lines)
                    {
                        var trimmedLine = line.Trim();
                        if (trimmedLine.StartsWith("FP ", StringComparison.OrdinalIgnoreCase))
                        {
                            trimmedLine = trimmedLine.Substring(3).Trim();
                        }
                        var parts = trimmedLine.Split('\t');
                        if (parts.Length >= 1)
                        {
                            string employeeCode = "";
                            int templateIndex = 0;
                            string templateData = "";
                            int biometricTypeId = 1; // Default: Fingerprint
                            string algoVersion = "10.0";

                            // Check if format is key-value based (e.g. PIN=101\tFID=1\tTMP=base64)
                            var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                            foreach (var part in parts)
                            {
                                var eqIdx = part.IndexOf('=');
                                if (eqIdx > 0)
                                {
                                    var key = part.Substring(0, eqIdx).Trim();
                                    var val = part.Substring(eqIdx + 1).Trim();
                                    dict[key] = val;
                                }
                            }

                            if (dict.ContainsKey("PIN"))
                            {
                                employeeCode = dict["PIN"];
                                if (dict.ContainsKey("FID")) int.TryParse(dict["FID"], out templateIndex);
                                else if (dict.ContainsKey("TID")) int.TryParse(dict["TID"], out templateIndex);
                                
                                if (dict.ContainsKey("TMP")) templateData = dict["TMP"];
                                else if (dict.ContainsKey("BMP")) templateData = dict["BMP"];
                                else if (dict.ContainsKey("Template")) templateData = dict["Template"];
                                
                                if (dict.ContainsKey("ALGO")) algoVersion = dict["ALGO"];
                                else if (dict.ContainsKey("Version")) algoVersion = dict["Version"];

                                if (dict.TryGetValue("Type", out var typeStr) && int.TryParse(typeStr, out var parsedType))
                                {
                                    if (parsedType == 9 || parsedType == 15)
                                        biometricTypeId = 15; // Face ID
                                    else
                                        biometricTypeId = parsedType;
                                }
                            }
                            else if (parts.Length >= 3)
                            {
                                // Position-based: parts[0] is Code, parts[1] is index, parts[2] is template data
                                employeeCode = parts[0].Trim();
                                int.TryParse(parts[1].Trim(), out templateIndex);
                                templateData = parts[2].Trim();
                            }

                            if (string.IsNullOrWhiteSpace(employeeCode) || string.IsNullOrWhiteSpace(templateData))
                            {
                                continue;
                            }

                            // Determine biometric type ID: 15 for Face ID, 1 for Fingerprint (if not explicitly set by biodata Type)
                            if (biometricTypeId == 1 && (string.Equals(table, "face", StringComparison.OrdinalIgnoreCase) || 
                                string.Equals(table, "facetemplate", StringComparison.OrdinalIgnoreCase) || 
                                templateIndex >= 10))
                            {
                                biometricTypeId = 15; // Face ID
                            }

                            await conn.ExecuteAsync(
                                "sp_SaveBiometricTemplate",
                                new { 
                                    DeviceSerial = SN, 
                                    EmployeeCode = employeeCode, 
                                    BiometricTypeId = biometricTypeId, 
                                    TemplateIndex = templateIndex, 
                                    TemplateData = templateData, 
                                    AlgorithmVersion = algoVersion 
                                },
                                commandType: CommandType.StoredProcedure
                            );
                            savedCount++;
                        }
                    }

                    _logger.LogInformation("Biometric Device Template Sync: Received {LinesCount} templates from device {SN}, updated {SavedCount} records.", lines.Length, SN, savedCount);
                    return Content("OK", "text/plain");
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Error saving biometric device templates for table {Table}", table);
                    return StatusCode(500, ex.Message);
                }
            }

            // Only parse attlog table uploads (case-insensitive)
            if (!string.Equals(table, "attlog", StringComparison.OrdinalIgnoreCase))
            {
                return Content("OK", "text/plain");
            }

            try
            {
                using var conn = _db.CreateConnection();
                var device = await conn.QueryFirstOrDefaultAsync(
                    "sp_BiometricDeviceCheckIn",
                    new { DeviceSerial = SN },
                    commandType: CommandType.StoredProcedure
                );

                if (device == null)
                {
                    _logger.LogWarning("Biometric Device Logs: Rejecting logs from unregistered device {SN}.", SN);
                    return BadRequest("Device unregistered.");
                }

                int orgId = device.OrganizationId;

                // Parse standard ZKTeco PUSH body lines
                var lines = body.Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries);
                
                int savedCount = 0;
                foreach (var line in lines)
                {
                    var parts = line.Split('\t');
                    if (parts.Length >= 2)
                    {
                        var employeeCode = parts[0].Trim();
                        var timeStr = parts[1].Trim();
                        
                        // Parse status/state and verification mode if present
                        int rawState = 0; // Default: Check-in
                        int? biometricTypeId = null;

                        if (parts.Length >= 3 && int.TryParse(parts[2].Trim(), out var parsedState))
                        {
                            rawState = parsedState;
                        }

                        if (parts.Length >= 4 && int.TryParse(parts[3].Trim(), out var parsedMode))
                        {
                            // Map only if the TypeId is a valid seeded TypeId in BiometricTypes
                            if (parsedMode == 1 || parsedMode == 2 || parsedMode == 3 || parsedMode == 9 || parsedMode == 15 || parsedMode == 25)
                            {
                                biometricTypeId = parsedMode;
                            }
                        }

                        _logger.LogInformation("Parsed Raw Log Line -> EmployeeCode: {Code}, PunchTime: {Time}, State: {State}, Mode: {Mode}", 
                            employeeCode, timeStr, rawState, biometricTypeId);

                        if (DateTime.TryParse(timeStr, out var punchTime))
                        {
                            if (IsHistoricalPunch(punchTime))
                            {
                                _logger.LogInformation("Skipping historical log for Employee {Code} at {Time} (before today).", employeeCode, punchTime);
                                continue;
                            }

                            // Store raw punch and register employee/biometrics using Stored Procedure
                            await conn.ExecuteAsync(
                                "sp_InsertBiometricPunchAndRegisterUser",
                                new { 
                                    DeviceSerial = SN, 
                                    EmployeeCode = employeeCode, 
                                    PunchTime = punchTime, 
                                    RawState = rawState, 
                                    BiometricTypeId = biometricTypeId 
                                },
                                commandType: CommandType.StoredProcedure
                            );
                            savedCount++;
                        }
                    }
                }

                _logger.LogInformation("Biometric Device Logs: Received {LinesCount} logs from device {SN}, saved {SavedCount} records.", lines.Length, SN, savedCount);

                // Broadcast real-time update to organization group via SignalR
                await _hubContext.Clients.Group($"Org_{orgId}").SendAsync("ReceiveBiometricUpdate");

                return Content("OK", "text/plain");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error saving biometric device logs");
                return StatusCode(500, ex.Message);
            }
        }

        #endregion

        #region Manual Trigger Processing Endpoint

        [Authorize(Roles = "SuperAdmin")]
        [HttpPost("process")]
        public async Task<IActionResult> TriggerProcess([FromQuery] string date)
        {
            var orgId = CurrentOrgId;
            if (!DateTime.TryParse(date, out var targetDate))
            {
                return BadRequest("Invalid date format.");
            }

            try
            {
                using var conn = _db.CreateConnection();
                await conn.ExecuteAsync(
                    "sp_ProcessBiometricPunches",
                    new { OrganizationId = orgId, TargetDate = targetDate },
                    commandType: CommandType.StoredProcedure
                );
                return Ok(new { message = $"Biometric logs processed successfully for {targetDate:yyyy-MM-dd}." });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error manually processing biometric punches");
                return StatusCode(500, ex.Message);
            }
        }

        [Authorize(Roles = "SuperAdmin")]
        [HttpPost("devices/{id}/fetch-users")]
        public async Task<IActionResult> FetchUsers(int id)
        {
            var orgId = CurrentOrgId;
            try
            {
                using var conn = _db.CreateConnection();
                var device = await conn.QueryFirstOrDefaultAsync<BiometricDevice>(
                    "SELECT * FROM BioDevicesMaster WHERE DeviceId = @DeviceId AND OrganizationId = @OrganizationId",
                    new { DeviceId = id, OrganizationId = orgId }
                );

                if (device == null)
                {
                    return NotFound("Device not found or unauthorized.");
                }

                await conn.ExecuteAsync(
                    "sp_QueueBiometricCommand",
                    new { 
                        OrganizationId = orgId, 
                        DeviceId = id, 
                        CommandType = "USERINFO", 
                        CommandPayload = "DATA QUERY userinfo fielddesc=*" 
                    },
                    commandType: CommandType.StoredProcedure
                );

                await conn.ExecuteAsync(
                    "sp_QueueBiometricCommand",
                    new { 
                        OrganizationId = orgId, 
                        DeviceId = id, 
                        CommandType = "FINGERTMP", 
                        CommandPayload = "DATA QUERY fingertmp fielddesc=*" 
                    },
                    commandType: CommandType.StoredProcedure
                );

                return Ok(new { message = "Commands to fetch users and fingerprints queued successfully. The device will execute them in sequence on subsequent heartbeats." });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error queueing fetch users and templates command for device {DeviceId}", id);
                return StatusCode(500, ex.Message);
            }
        }

        private bool IsHistoricalPunch(DateTime punchTime)
        {
            // Allow historical punches to be fetched/processed (e.g. offline device batch uploads)
            return false;
        }

        #endregion
    }

    public class CreateDeviceRequest
    {
        public int? OrganizationId { get; set; }
        public string DeviceName { get; set; } = string.Empty;
        public string DeviceSerial { get; set; } = string.Empty;
        public string? IpAddress { get; set; }
        public int? Port { get; set; }
    }

    public class BiometricDevice
    {
        public int DeviceId { get; set; }
        public int OrganizationId { get; set; }
        public string DeviceName { get; set; } = string.Empty;
        public string DeviceSerial { get; set; } = string.Empty;
        public string? IpAddress { get; set; }
        public int? Port { get; set; }
        public string Status { get; set; } = "Offline";
        public DateTime? LastHeartbeat { get; set; }
        public DateTime CreatedAt { get; set; }
        public DateTime UpdatedAt { get; set; }
    }
}
