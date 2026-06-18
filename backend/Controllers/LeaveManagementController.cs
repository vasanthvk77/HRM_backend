using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Authorization;
using Dapper;
using System.Data;
using backend.Data;
using backend.Models;
using backend.Hubs;
using Microsoft.AspNetCore.SignalR;

namespace backend.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize]
public class LeaveManagementController : BaseController<LeaveManagementController>
{
    private readonly DataBaseConnection _db;
    private readonly IHubContext<AttendanceHub> _hubContext;

    public LeaveManagementController(
        DataBaseConnection db, 
        IHubContext<AttendanceHub> hubContext,
        ILogger<LeaveManagementController> logger) : base(logger)
    {
        _db = db;
        _hubContext = hubContext;
    }

    [AllowAnonymous]
    [HttpGet("test-debug")]
    public async Task<IActionResult> TestDebug()
    {
        try
        {
            using var conn = _db.CreateConnection();
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("=== Leave Management DB Diagnostics ===");

            // 1. Table counts
            var empCount = await conn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM employees");
            var settingsCount = await conn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM OrganizationCalendarSettings");
            var leaveTypesCount = await conn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM LeaveType");
            var displayCount = await conn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM LeaveTypeDisplay");
            var balanceCount = await conn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM EmployeeLeaveBalance");

            sb.AppendLine($"Table Counts: employees={empCount}, Settings={settingsCount}, LeaveType={leaveTypesCount}, LeaveTypeDisplay={displayCount}, EmployeeLeaveBalance={balanceCount}");

            // 2. Employees
            var emps = await conn.QueryAsync<dynamic>("SELECT id, name, user_id, organization_id, status, email FROM employees");
            sb.AppendLine("Employees:");
            foreach (var e in emps)
            {
                sb.AppendLine($"  EmpId: {e.id}, Name: {e.name}, UserId: {e.user_id}, OrgId: {e.organization_id}, Status: {e.status}, Email: {e.email}");
            }

            // 3. Organization Settings
            var settings = await conn.QueryAsync<dynamic>("SELECT * FROM OrganizationCalendarSettings");
            sb.AppendLine("OrganizationCalendarSettings:");
            foreach (var s in settings)
            {
                sb.AppendLine($"  OrgId: {s.organization_id}, Cycle: {s.DefaultLeaveQuotaCycle}, Days: {s.DefaultLeaveDays}, MaxPerMonth: {s.MaxLeaveDaysPerMonth}, AcadStartMonth: {s.academic_start_month}");
            }

            // 4. LeaveTypeDisplay rows
            var displays = await conn.QueryAsync<dynamic>("SELECT * FROM LeaveTypeDisplay");
            sb.AppendLine("LeaveTypeDisplay:");
            foreach (var d in displays)
            {
                sb.AppendLine($"  LeaveTypeId: {d.LeaveTypeId}, OrgId: {d.OrganisationId}, IsShow: {d.IsShow}, IsPaid: {d.IsPaid}");
            }

            // 5. EmployeeLeaveBalance rows
            var balances = await conn.QueryAsync<dynamic>("SELECT * FROM EmployeeLeaveBalance");
            sb.AppendLine("EmployeeLeaveBalance:");
            foreach (var b in balances)
            {
                sb.AppendLine($"  BalanceId: {b.BalanceId}, EmpId: {b.EmployeeId}, LeaveTypeId: {b.LeaveTypeId}, Year: {b.Year}, Month: {b.Month}, Alloc: {b.AllocatedCredits}, Used: {b.UsedCredits}, Avail: {b.AvailableCredits}");
            }

            return Content(sb.ToString(), "text/plain");
        }
        catch (Exception ex)
        {
            return Content("Error running diagnostics:\n" + ex.ToString(), "text/plain");
        }
    }

    // ─────────────────────────────────────────────────────────────────────
    // POST api/leavemanagement/apply
    // Employee submits a leave request.
    // ─────────────────────────────────────────────────────────────────────
    [HttpPost("apply")]
    public async Task<IActionResult> ApplyLeave([FromBody] ApplyLeaveDto request)
    {
        try
        {
            using var conn = _db.CreateConnection();

            // 1. Calculate duration in C# (business logic stays in the app layer)
            decimal totalDays = 0;
            if (request.IsHourly)
            {
                request.EndDate = request.StartDate;
                if (string.IsNullOrWhiteSpace(request.FromTime) || string.IsNullOrWhiteSpace(request.ToTime))
                    return BadRequest(new { message = "From Time and To Time are required for hourly permissions." });

                if (!TimeSpan.TryParse(request.FromTime, out var fromTime) || !TimeSpan.TryParse(request.ToTime, out var toTime))
                    return BadRequest(new { message = "Invalid time format." });

                if (toTime <= fromTime)
                    return BadRequest(new { message = "To Time must be after From Time." });

                totalDays = (decimal)(toTime - fromTime).TotalHours;
            }
            else
            {
                totalDays = CalculateLeaveDuration(request.StartDate, request.StartPeriod, request.EndDate, request.EndPeriod);
            }

            if (totalDays <= 0)
                return BadRequest(new { message = "Invalid leave dates or hours selected." });

            // 2. Resolve employee profile
            var employeeId = await conn.ExecuteScalarAsync<int>(
                "sp_GetEmployeeIdByUserId",
                new { UserId = CurrentUserId, OrganizationId = CurrentOrgId },
                commandType: CommandType.StoredProcedure
            );
            if (employeeId == 0) return BadRequest(new { message = "Employee profile not found." });

            var employee = await conn.QueryFirstOrDefaultAsync<Employee>(
                "sp_GetEmployeeById",
                new { Id = employeeId, OrganizationId = CurrentOrgId },
                commandType: CommandType.StoredProcedure
            );
            if (employee == null) return BadRequest(new { message = "Employee profile not found." });

            // 3. Validate balance (Skip validation for Permissions as they are purely for tracking)
            if (!request.IsHourly)
            {
                var balance = await conn.QueryFirstOrDefaultAsync<dynamic>(
                    "sp_GetLeaveBalanceForRequest",
                    new {
                        EmployeeId  = employee.Id,
                        LeaveTypeId = (byte)request.LeaveTypeId,
                        OrgId       = CurrentOrgId,
                        StartDate   = request.StartDate.Date
                    },
                    commandType: CommandType.StoredProcedure
                );

                if (balance != null)
                {
                    decimal allocated = (decimal)balance.AllocatedCredits;
                    decimal available = (decimal)balance.AvailableCredits;
                    if (allocated > 0 && totalDays > available)
                        return BadRequest(new {
                            message = $"Insufficient leave balance. You requested {totalDays} days, but only have {available} days available."
                        });
                }
            }

            // 4. Create the leave request record
            var leaveRequestId = await conn.ExecuteScalarAsync<int>(
                "sp_CreateLeaveRequest",
                new {
                    EmployeeId  = employee.Id,
                    LeaveTypeId = request.LeaveTypeId,
                    StartDate   = request.StartDate,
                    StartPeriod = (byte)request.StartPeriod,
                    EndDate     = request.EndDate,
                    EndPeriod   = (byte)request.EndPeriod,
                    IsHourly    = request.IsHourly,
                    FromTime    = !string.IsNullOrWhiteSpace(request.FromTime) ? TimeSpan.Parse(request.FromTime) : (TimeSpan?)null,
                    ToTime      = !string.IsNullOrWhiteSpace(request.ToTime)   ? TimeSpan.Parse(request.ToTime)  : (TimeSpan?)null,
                    TotalDays   = totalDays,
                    Reason      = request.Reason,
                    CreatedBy   = CurrentUserId
                },
                commandType: CommandType.StoredProcedure
            );

            // 5. Notify manager via DB + SignalR
            if (employee.ManagerId.HasValue)
            {
                var manager = await conn.QueryFirstOrDefaultAsync<Employee>(
                    "sp_GetEmployeeById",
                    new { Id = employee.ManagerId.Value, OrganizationId = CurrentOrgId },
                    commandType: CommandType.StoredProcedure
                );

                if (manager?.UserId.HasValue == true)
                {
                    var managerUserId = manager.UserId.Value;
                    var title      = "📋 New Leave Request";
                    var msgText    = request.IsHourly
                        ? $"{employee.Name} requested {(totalDays == 1 ? "1 hour" : $"{totalDays:0.##} hours")} of permission."
                        : $"{employee.Name} requested {(totalDays == 1 ? "1 day" : $"{totalDays:0.##} days")} of leave.";
                    var actionUrl  = "/hr/leaves?tab=approvals";

                    var unreadCount = await conn.ExecuteScalarAsync<int>(
                        "sp_CreateUserNotification",
                        new { UserId = managerUserId, Title = title, Message = msgText, ActionUrl = actionUrl },
                        commandType: CommandType.StoredProcedure
                    );

                    await _hubContext.Clients.User(managerUserId.ToString()).SendAsync("ReceiveNotification", new {
                        Title       = title,
                        Message     = msgText,
                        UnreadCount = unreadCount
                    });
                }
            }

            await _hubContext.Clients.Group($"Org_{CurrentOrgId}").SendAsync("ReceiveLeaveRequestUpdate");
            return Ok(new { message = "Leave request submitted successfully", leaveRequestId, totalDays });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error applying for leave");
            return StatusCode(500, new { message = "An error occurred while submitting the leave request.", error = ex.Message });
        }
    }

    // ─────────────────────────────────────────────────────────────────────
    // POST api/leavemanagement/approve
    // Manager approves or rejects an employee's leave request.
    //
    // LeaveEffectRule (from org settings) controls when this approval
    // takes effect in ATTENDANCE & SALARY:
    //   'Immediate'       → the approved leave is counted as absent/leave
    //                       from the moment the manager clicks Approve.
    //                       Attendance and payroll modules should treat any
    //                       approved leave whose StartDate <= TODAY as absent.
    //   'OnRequestedDate' → the leave only takes effect on the actual StartDate.
    //                       Attendance/salary modules should NOT mark the
    //                       employee absent until StartDate arrives.
    //
    // The approval itself always writes to the DB immediately; it's the
    // attendance/salary query that filters by ApprovalDateTime vs StartDate
    // based on this setting.
    // ─────────────────────────────────────────────────────────────────────
    [HttpPost("approve")]
    public async Task<IActionResult> ApproveOrRejectLeave([FromBody] UpdateLeaveStatusDto request)
    {
        try
        {
            using var conn = _db.CreateConnection();

            // Resolve approver's employee id
            var approverId = await conn.ExecuteScalarAsync<int>(
                "sp_GetEmployeeIdByUserId",
                new { UserId = CurrentUserId, OrganizationId = CurrentOrgId },
                commandType: CommandType.StoredProcedure
            );
            if (approverId == 0) return BadRequest(new { message = "Approver profile not found." });

            // Update status + deduct balance (SP is cycle-aware)
            await conn.ExecuteAsync(
                "sp_UpdateLeaveRequestStatus",
                new {
                    LeaveRequestId       = request.LeaveRequestId,
                    Status               = request.Status,   // "Approved" or "Rejected"
                    ManagerRemarks       = request.ManagerRemarks,
                    ApprovedByEmployeeId = approverId
                },
                commandType: CommandType.StoredProcedure
            );

            // If Approved, automatically apply the approved leave to the employee's attendance grid
            if (request.Status == "Approved")
            {
                await conn.ExecuteAsync(
                    "sp_ApplyApprovedLeaveToAttendance",
                    new {
                        LeaveRequestId   = request.LeaveRequestId,
                        ApprovedByUserId = CurrentUserId
                    },
                    commandType: CommandType.StoredProcedure
                );
            }

            // Fetch leave details for the notification (no inline SQL — uses SP)
            var leaveInfo = await conn.QueryFirstOrDefaultAsync<dynamic>(
                "sp_GetLeaveRequestForNotification",
                new { LeaveRequestId = request.LeaveRequestId },
                commandType: CommandType.StoredProcedure
            );

            // Notify the employee via DB record + live SignalR push
            if (leaveInfo?.UserId != null)
            {
                int  employeeUserId = (int)leaveInfo.UserId;
                bool isApproved     = request.Status == "Approved";

                string title     = isApproved ? "✅ Leave Approved" : "❌ Leave Rejected";
                string dateRange = ((DateTime)leaveInfo.StartDate).Date == ((DateTime)leaveInfo.EndDate).Date
                    ? ((DateTime)leaveInfo.StartDate).ToString("dd MMM yyyy")
                    : $"{((DateTime)leaveInfo.StartDate):dd MMM} – {((DateTime)leaveInfo.EndDate):dd MMM yyyy}";

                string msgText = isApproved
                    ? $"Your {leaveInfo.LeaveTypeName} request for {dateRange} has been approved."
                    : $"Your {leaveInfo.LeaveTypeName} request for {dateRange} has been rejected." +
                      (string.IsNullOrWhiteSpace(request.ManagerRemarks) ? "" : $" Reason: {request.ManagerRemarks}");

                var unreadCount = await conn.ExecuteScalarAsync<int>(
                    "sp_CreateUserNotification",
                    new { UserId = employeeUserId, Title = title, Message = msgText, ActionUrl = "/hr/leaves" },
                    commandType: CommandType.StoredProcedure
                );

                await _hubContext.Clients.User(employeeUserId.ToString()).SendAsync("ReceiveNotification", new {
                    Title       = title,
                    Message     = msgText,
                    UnreadCount = unreadCount
                });
            }

            await _hubContext.Clients.Group($"Org_{CurrentOrgId}").SendAsync("ReceiveLeaveRequestUpdate");
            return Ok(new { message = $"Leave request {request.Status.ToLower()} successfully." });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error approving/rejecting leave request");
            return StatusCode(500, new { message = "An error occurred while updating the leave status.", error = ex.Message });
        }
    }

    // ─────────────────────────────────────────────────────────────────────
    // GET api/leavemanagement/my-requests?year=2026&month=6
    // year and month are optional — omit to return all requests.
    // ─────────────────────────────────────────────────────────────────────
    [HttpGet("my-requests")]
    public async Task<IActionResult> GetMyRequests([FromQuery] int? year, [FromQuery] int? month)
    {
        using var conn = _db.CreateConnection();
        var employeeId = await conn.ExecuteScalarAsync<int>(
            "sp_GetEmployeeIdByUserId",
            new { UserId = CurrentUserId, OrganizationId = CurrentOrgId },
            commandType: CommandType.StoredProcedure
        );
        if (employeeId == 0) return Ok(new List<object>());

        var requests = await conn.QueryAsync<MyLeaveRequestDto>(
            "sp_GetMyLeaveRequests",
            new { EmployeeId = employeeId, Year = year, Month = month },
            commandType: CommandType.StoredProcedure
        );

        return Ok(requests);
    }

    // ─────────────────────────────────────────────────────────────────────
    // GET api/leavemanagement/my-balances?year=YYYY
    // ─────────────────────────────────────────────────────────────────────
    [HttpGet("my-balances")]
    public async Task<IActionResult> GetMyBalances([FromQuery] int year, [FromQuery] int? month)
    {
        using var conn = _db.CreateConnection();
        var employeeId = await conn.ExecuteScalarAsync<int>(
            "sp_GetEmployeeIdByUserId",
            new { UserId = CurrentUserId, OrganizationId = CurrentOrgId },
            commandType: CommandType.StoredProcedure
        );

        var balances = new System.Collections.Generic.List<EmployeeLeaveBalance>();
        if (employeeId > 0)
        {
            var result = await conn.QueryAsync<EmployeeLeaveBalance>(
                "sp_GetEmployeeLeaveBalance",
                new { EmployeeId = employeeId, Year = year, TargetMonth = month },
                commandType: CommandType.StoredProcedure
            );
            balances = result.AsList();
        }

        try
        {
            var sb = new System.Text.StringBuilder();
            sb.AppendLine($"Time: {DateTime.Now}");
            sb.AppendLine($"UserId: {CurrentUserId}");
            sb.AppendLine($"OrgId: {CurrentOrgId}");
            sb.AppendLine($"EmployeeId: {employeeId}");
            sb.AppendLine($"Year: {year}");
            sb.AppendLine($"Balances Count: {balances.Count}");

            // 1. Query current employee info
            var emp = await conn.QueryFirstOrDefaultAsync<dynamic>("SELECT * FROM employees WHERE id = @Id", new { Id = employeeId });
            if (emp != null)
            {
                sb.AppendLine($"Employee Name: {emp.name}, OrgId: {emp.organization_id}, Status: {emp.status}, JoiningDate: {emp.JoiningDate}");
            }
            else
            {
                sb.AppendLine("Employee not found in employees table.");
            }

            // 2. Count tables
            var empCount = await conn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM employees");
            var settingsCount = await conn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM OrganizationCalendarSettings");
            var leaveTypesCount = await conn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM LeaveType");
            var displayCount = await conn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM LeaveTypeDisplay");
            var balanceCount = await conn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM EmployeeLeaveBalance");

            sb.AppendLine($"Table Counts: employees={empCount}, Settings={settingsCount}, LeaveType={leaveTypesCount}, LeaveTypeDisplay={displayCount}, EmployeeLeaveBalance={balanceCount}");

            // 3. Show settings for current org
            var settings = await conn.QueryFirstOrDefaultAsync<dynamic>("SELECT * FROM OrganizationCalendarSettings WHERE organization_id = @OrgId", new { OrgId = CurrentOrgId });
            if (settings != null)
            {
                sb.AppendLine($"Settings found: Cycle={settings.DefaultLeaveQuotaCycle}, Days={settings.DefaultLeaveDays}, MaxPerMonth={settings.MaxLeaveDaysPerMonth}");
            }
            else
            {
                sb.AppendLine($"No OrganizationCalendarSettings found for OrgId={CurrentOrgId}");
            }

            // 4. Show LeaveTypeDisplay for current org
            var displays = await conn.QueryAsync<dynamic>("SELECT * FROM LeaveTypeDisplay WHERE OrganisationId = @OrgId", new { OrgId = CurrentOrgId });
            sb.AppendLine("LeaveTypeDisplay rows for this org:");
            foreach (var d in displays)
            {
                sb.AppendLine($"  LeaveTypeId: {d.LeaveTypeId}, IsShow: {d.IsShow}, IsPaid: {d.IsPaid}");
            }

            // 5. Show existing balances for this employee
            var ebal = await conn.QueryAsync<dynamic>("SELECT * FROM EmployeeLeaveBalance WHERE EmployeeId = @Id", new { Id = employeeId });
            sb.AppendLine("EmployeeLeaveBalance rows for this employee:");
            foreach (var eb in ebal)
            {
                sb.AppendLine($"  BalanceId: {eb.BalanceId}, TypeId: {eb.LeaveTypeId}, Year: {eb.Year}, Month: {eb.Month}, Alloc: {eb.AllocatedCredits}, Used: {eb.UsedCredits}");
            }

            System.IO.File.WriteAllText("c:\\Repos_Work\\HRM_Prodex\\debug_balances.txt", sb.ToString());
        }
        catch (Exception ex)
        {
            System.IO.File.WriteAllText("c:\\Repos_Work\\HRM_Prodex\\debug_balances.txt", "Error during debug query: " + ex.ToString());
        }

        if (employeeId == 0) return Ok(new System.Collections.Generic.List<EmployeeLeaveBalance>());
        return Ok(balances);
    }

    // ─────────────────────────────────────────────────────────────────────
    // GET api/leavemanagement/pending-approvals
    // ─────────────────────────────────────────────────────────────────────
    [HttpGet("pending-approvals")]
    public async Task<IActionResult> GetPendingApprovals()
    {
        try
        {
            using var conn = _db.CreateConnection();
            var employeeId = await conn.ExecuteScalarAsync<int>(
                "sp_GetEmployeeIdByUserId",
                new { UserId = CurrentUserId, OrganizationId = CurrentOrgId },
                commandType: CommandType.StoredProcedure
            );
            if (employeeId == 0) return Ok(new List<PendingApprovalDto>());

            var approvals = await conn.QueryAsync<PendingApprovalDto>(
                "sp_GetPendingLeaveRequestsForManager",
                new { ManagerEmployeeId = employeeId },
                commandType: CommandType.StoredProcedure
            );

            return Ok(approvals);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error getting pending leave approvals");
            return StatusCode(500, new { message = "Failed to fetch pending leave approvals.", error = ex.Message });
        }
    }

    // ─────────────────────────────────────────────────────────────────────
    // GET api/leavemanagement/notifications
    // ─────────────────────────────────────────────────────────────────────
    [HttpGet("notifications")]
    public async Task<IActionResult> GetUnreadNotifications()
    {
        using var conn = _db.CreateConnection();
        var notifications = await conn.QueryAsync<UserNotification>(
            "sp_GetUnreadNotifications",
            new { UserId = CurrentUserId },
            commandType: CommandType.StoredProcedure
        );

        return Ok(notifications);
    }

    // ─────────────────────────────────────────────────────────────────────
    // POST api/leavemanagement/notifications/mark-read
    // ─────────────────────────────────────────────────────────────────────
    [HttpPost("notifications/mark-read")]
    public async Task<IActionResult> MarkNotificationAsRead([FromBody] MarkNotificationReadDto request)
    {
        using var conn = _db.CreateConnection();
        await conn.ExecuteAsync(
            "sp_MarkNotificationAsRead",
            new { NotificationId = request.NotificationId },
            commandType: CommandType.StoredProcedure
        );

        return Ok(new { message = "Notification marked as read." });
    }

    // ─────────────────────────────────────────────────────────────────────
    // GET api/leavemanagement/admin/approved-leaves?date=YYYY-MM-DD  [Admin/SuperAdmin]
    // ─────────────────────────────────────────────────────────────────────
    [HttpGet("admin/approved-leaves")]
    [Authorize(Roles = "Admin,SuperAdmin")]
    public async Task<IActionResult> GetApprovedLeaves([FromQuery] string date)
    {
        if (!DateTime.TryParse(date, out var parsedDate))
            return BadRequest(new { message = "Invalid date format. Use YYYY-MM-DD." });

        try
        {
            using var conn = _db.CreateConnection();
            var result = await conn.QueryAsync<dynamic>(
                @"SELECT lr.LeaveRequestId, lr.EmployeeId, lr.StartDate, lr.EndDate, lr.TotalDays, lt.FullName AS LeaveTypeName, lt.ShortName AS LeaveTypeShortName
                  FROM LeaveRequest lr
                  JOIN LeaveType lt ON lr.LeaveTypeId = lt.LeaveTypeId
                  JOIN employees e ON lr.EmployeeId = e.id
                  WHERE e.organization_id = @OrgId 
                    AND lr.Status = 'Approved'
                    AND @Date BETWEEN lr.StartDate AND lr.EndDate",
                new { OrgId = CurrentOrgId, Date = parsedDate.Date }
            );
            return Ok(result);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error getting approved leaves");
            return StatusCode(500, new { message = "Failed to fetch approved leaves.", error = ex.Message });
        }
    }

    // ─────────────────────────────────────────────────────────────────────
    // GET api/leavemanagement/admin/balances?year=YYYY  [Admin/SuperAdmin]
    // ─────────────────────────────────────────────────────────────────────
    [HttpGet("admin/balances")]
    [Authorize(Roles = "Admin,SuperAdmin")]
    public async Task<IActionResult> GetCompanyBalances([FromQuery] int year)
    {
        try
        {
            using var conn = _db.CreateConnection();

            var result = await conn.QueryAsync<dynamic>(
                "sp_GetCompanyLeaveBalances",
                new { OrgId = CurrentOrgId, Year = year },
                commandType: CommandType.StoredProcedure
            );

            var employeesList = result
                .GroupBy(r => new {
                    r.EmployeeId,
                    r.Name,
                    r.EmployeeCode,
                    r.DepartmentName,
                    r.DesignationName,
                    r.ProfilePictureUrl
                })
                .Select(g => new {
                    g.Key.EmployeeId,
                    g.Key.Name,
                    g.Key.EmployeeCode,
                    g.Key.DepartmentName,
                    g.Key.DesignationName,
                    g.Key.ProfilePictureUrl,
                    Balances = g.Where(r => r.LeaveTypeId != null).Select(r => new {
                        r.BalanceId,
                        r.LeaveTypeId,
                        r.LeaveTypeName,
                        AllocatedCredits = (decimal)r.AllocatedCredits,
                        UsedCredits      = (decimal)r.UsedCredits,
                        AvailableCredits = (decimal)r.AvailableCredits
                    }).ToList()
                }).ToList();

            return Ok(employeesList);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error getting company leave balances");
            return StatusCode(500, new { message = "Failed to fetch company leave balances.", error = ex.Message });
        }
    }

    // ─────────────────────────────────────────────────────────────────────
    // POST api/leavemanagement/admin/update-balance  [Admin/SuperAdmin]
    // ─────────────────────────────────────────────────────────────────────
    [HttpPost("admin/update-balance")]
    [Authorize(Roles = "Admin,SuperAdmin")]
    public async Task<IActionResult> UpdateEmployeeBalance([FromBody] UpdateBalanceDto request)
    {
        try
        {
            using var conn = _db.CreateConnection();

            // Verify the employee belongs to this org (uses SP — no inline SQL)
            var empExists = await conn.ExecuteScalarAsync<int>(
                "sp_ValidateEmployeeInOrg",
                new { EmployeeId = request.EmployeeId, OrgId = CurrentOrgId },
                commandType: CommandType.StoredProcedure
            );
            if (empExists == 0) return BadRequest(new { message = "Employee not found in your organization." });

            await conn.ExecuteAsync(
                "sp_UpdateEmployeeLeaveBalance",
                new {
                    EmployeeId       = request.EmployeeId,
                    LeaveTypeId      = request.LeaveTypeId,
                    Year             = request.Year,
                    AllocatedCredits = request.AllocatedCredits,
                    UpdatedBy        = CurrentUserId
                },
                commandType: CommandType.StoredProcedure
            );

            await _hubContext.Clients.Group($"Org_{CurrentOrgId}").SendAsync("ReceiveLeaveRequestUpdate");
            return Ok(new { message = "Leave balance updated successfully." });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error updating employee leave balance");
            return StatusCode(500, new { message = "Failed to update employee leave balance.", error = ex.Message });
        }
    }

    // ─────────────────────────────────────────────────────────────────────
    // POST api/leavemanagement/seed-monthly-balances  [Admin/SuperAdmin]
    // Call on the 1st of every month (cron job / SQL Agent).
    // ─────────────────────────────────────────────────────────────────────
    [HttpPost("seed-monthly-balances")]
    public async Task<IActionResult> SeedMonthlyBalances()
    {
        if (UserRole != "Admin" && UserRole != "SuperAdmin")
            return Forbid();

        try
        {
            using var conn = _db.CreateConnection();
            await conn.ExecuteAsync("sp_SeedMonthlyLeaveBalances", commandType: CommandType.StoredProcedure);
            return Ok(new { message = $"Monthly leave balances seeded for {DateTime.Now:MMMM yyyy}." });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error seeding monthly leave balances");
            return StatusCode(500, new { message = "Failed to seed monthly balances.", error = ex.Message });
        }
    }

    // ─────────────────────────────────────────────────────────────────────
    // POST api/leavemanagement/seed-yearly-balances  [Admin/SuperAdmin]
    // Safe to call daily — the SP checks if today matches AcademicStartMonth.
    // ─────────────────────────────────────────────────────────────────────
    [HttpPost("seed-yearly-balances")]
    public async Task<IActionResult> SeedYearlyBalances()
    {
        if (UserRole != "Admin" && UserRole != "SuperAdmin")
            return Forbid();

        try
        {
            using var conn = _db.CreateConnection();
            await conn.ExecuteAsync("sp_SeedYearlyLeaveBalances", commandType: CommandType.StoredProcedure);
            return Ok(new { message = $"Yearly leave balances seeded for salary year starting {DateTime.Now:MMMM yyyy}." });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error seeding yearly leave balances");
            return StatusCode(500, new { message = "Failed to seed yearly balances.", error = ex.Message });
        }
    }

    // ─────────────────────────────────────────────────────────────────────
    // PRIVATE: Leave duration calculator (pure C# — no DB round trip needed)
    // ─────────────────────────────────────────────────────────────────────
    private static decimal CalculateLeaveDuration(DateTime start, PeriodType startPeriod, DateTime end, PeriodType endPeriod)
    {
        if (start.Date > end.Date) return 0;

        if (start.Date == end.Date)
        {
            if (startPeriod == PeriodType.FullDay   && endPeriod == PeriodType.FullDay)   return 1.0m;
            if (startPeriod == PeriodType.FirstHalf && endPeriod == PeriodType.FirstHalf) return 0.5m;
            if (startPeriod == PeriodType.SecondHalf&& endPeriod == PeriodType.SecondHalf)return 0.5m;
            return 1.0m;
        }

        int daysBetween = (end.Date - start.Date).Days - 1;
        decimal total   = daysBetween < 0 ? 0 : daysBetween;

        total += startPeriod == PeriodType.FullDay    ? 1.0m
               : startPeriod == PeriodType.FirstHalf  ? 1.0m   // starts morning
               : 0.5m;                                          // starts afternoon

        total += endPeriod == PeriodType.FullDay      ? 1.0m
               : endPeriod == PeriodType.FirstHalf    ? 0.5m   // ends morning
               : 1.0m;                                          // ends afternoon

        return total;
    }

    private static string FormatDuration(decimal value, string unit = "days")
    {
        if (value == 0) return $"0 {unit}";

        double totalSeconds = 0;
        string unitLower = unit.ToLower();

        if (unitLower == "days" || unitLower == "day")
            totalSeconds = (double)value * 24 * 3600;
        else if (unitLower == "hours" || unitLower == "hour")
            totalSeconds = (double)value * 3600;
        else if (unitLower == "minutes" || unitLower == "minute")
            totalSeconds = (double)value * 60;
        else
            totalSeconds = (double)value;

        var timeUnits = new[]
        {
            new { Label = "D", Seconds = 24 * 3600.0 },
            new { Label = "H", Seconds = 3600.0 },
            new { Label = "M", Seconds = 60.0 },
            new { Label = "S", Seconds = 1.0 }
        };

        double remainingSeconds = Math.Round(totalSeconds);
        var parts = new List<string>();

        foreach (var tu in timeUnits)
        {
            int count = (int)(remainingSeconds / tu.Seconds);
            if (count > 0)
            {
                parts.Add($"{count}{tu.Label}");
                remainingSeconds %= tu.Seconds;
            }
        }

        return parts.Count > 0 ? string.Join(" ", parts) : "0S";
    }
}
