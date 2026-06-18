using Dapper; // v31: TIME→VARCHAR fix
using Serilog;
using Microsoft.Data.SqlClient;
using System.Text.RegularExpressions;
using BCrypt.Net;

namespace backend.Data;

public static class DbInitializer
{
    // Initializing the database with stored procedures and seed data.
    public static void Initialize(string connectionString, string schemaPath, string migrationsPath, string seedFieldsPath, string employeesLookupPath, string leaveTypesPath, string attendancePath, string empotPath, string professionalTaxPath, string allowancePath, string deductionPath, string salaryYearPath, string salarySettingsPath, string salaryPerEmployeePath, string weekendPolicyPath, string attendanceImportPath, string form16Path, string biometricIntegrationPath, string employeePath, string leaveManagementPath, string shiftsPath, string adminEmail, string adminPassword)
    {
        using var conn = new SqlConnection(connectionString);
        Log.Information("=== ProDesX-HRM Backend Starting (Migrations Rev 7: Salary Settings) ===");
        try
        {
            conn.Open();
            Log.Information("[DB] Connected to: {Server} | {Database}", conn.DataSource, conn.Database);

            // Detect a fresh vs existing database.
            // We consider "fresh" only if there are no user tables at all.
            var userTableCount = conn.ExecuteScalar<int>(
                "SELECT COUNT(*) FROM sys.tables WHERE is_ms_shipped = 0");

            if (userTableCount == 0)
            {
                // ── Fresh database: run full schema.sql ──────────────────
                Log.Information("--------------------------------------------------");
                Log.Information("[DB] Database not initialized. Running schema.sql...");

                RunSqlFile(conn, schemaPath, "schema.sql");

                // Bring a fresh DB up to latest revisions too.
                // This avoids having to manually keep schema.sql perfectly in sync with every migration.
                RunSqlFile(conn, migrationsPath, "migrations.sql");

                // --- CUSTOM: Run LeaveTypes.sql after migrations ---
                RunSqlFile(conn, leaveTypesPath, "LeaveTypes.sql");

                SeedInitialData(conn, adminEmail, adminPassword);

                // Seed dynamic employee fields after default org exists
                RunSqlFile(conn, seedFieldsPath, "seed_fields.sql");

                // --- NEW: Employees Lookup Schema ---
                RunSqlFile(conn, employeesLookupPath, "Employees_Lookup.sql");

                // --- NEW: New Master-Detail Attendance Schema ---
                RunSqlFile(conn, attendancePath, "Attendence.sql");

                // --- NEW: Employee Over Duty (OT) Schema ---
                RunSqlFile(conn, empotPath, "OrgOT.sql");

                // --- NEW: Professional Tax (PT) Schema ---
                RunSqlFile(conn, professionalTaxPath, "ProfessionalTax.sql");

                // --- NEW: Allowances & Benefits Schema ---
                RunSqlFile(conn, allowancePath, "Allowances.sql");

                // --- NEW: Deductions Schema ---
                RunSqlFile(conn, deductionPath, "Deduction.sql");

                // --- NEW: Salary Year Schema ---
                RunSqlFile(conn, salaryYearPath, "SalaryYear.sql");

                // --- NEW: Salary Settings Schema ---
                RunSqlFile(conn, salarySettingsPath, "SalarySettings.sql");

                // --- NEW: Staff Salary (Payroll) Schema ---
                RunSqlFile(conn, salaryPerEmployeePath, "SalaryPerEmployee.sql");

                // --- NEW: Weekend Policy Schema ---
                RunSqlFile(conn, weekendPolicyPath, "WeekendConfig.sql");

                // --- NEW: eSSL Attendance Import Schema ---
                RunSqlFile(conn, attendanceImportPath, "EsslAttendanceImport.sql");

                // --- NEW: Form 16 / Salary Summary Stored Procedures ---
                RunSqlFile(conn, form16Path, "Form16.sql");

                // --- NEW: Biometric Integration Schema ---
                RunSqlFile(conn, biometricIntegrationPath, "BiometricIntegration.sql");

                // --- NEW: Employee Core SPs ---
                RunSqlFile(conn, employeePath, "Employee.sql");

                // --- NEW: Leave Management Schema ---
                RunSqlFile(conn, leaveManagementPath, "LeaveManagement.sql");

                // --- NEW: Shifts Schema ---
                RunSqlFile(conn, shiftsPath, "Shifts.sql");

                Log.Information("[DB] Database initialization complete.");
                Log.Information("--------------------------------------------------");
            }
            else
            {
                // ── Existing database: run migrations.sql ────────────────
                Log.Information("[DB] Database exists. Running migrations.sql...");

                RunSqlFile(conn, migrationsPath, "migrations.sql");

                // --- CUSTOM: Run LeaveTypes.sql after migrations ---
                RunSqlFile(conn, leaveTypesPath, "LeaveTypes.sql");

                // --- NEW: Employees Lookup Schema ---
                RunSqlFile(conn, employeesLookupPath, "Employees_Lookup.sql");

                // --- NEW: New Master-Detail Attendance Schema ---
                RunSqlFile(conn, attendancePath, "Attendence.sql");

                // --- NEW: Employee Over Duty (OT) Schema ---
                RunSqlFile(conn, empotPath, "OrgOT.sql");

                // --- NEW: Professional Tax (PT) Schema ---
                RunSqlFile(conn, professionalTaxPath, "ProfessionalTax.sql");

                // --- NEW: Allowances & Benefits Schema ---
                RunSqlFile(conn, allowancePath, "Allowances.sql");

                // --- NEW: Deductions Schema ---
                RunSqlFile(conn, deductionPath, "Deduction.sql");

                // --- NEW: Salary Year Schema ---
                RunSqlFile(conn, salaryYearPath, "SalaryYear.sql");

                // --- NEW: Salary Settings Schema ---
                RunSqlFile(conn, salarySettingsPath, "SalarySettings.sql");

                // --- NEW: Staff Salary (Payroll) Schema ---
                RunSqlFile(conn, salaryPerEmployeePath, "SalaryPerEmployee.sql");

                // --- NEW: Weekend Policy Schema ---
                RunSqlFile(conn, weekendPolicyPath, "WeekendConfig.sql");

                // --- NEW: eSSL Attendance Import Schema ---
                RunSqlFile(conn, attendanceImportPath, "EsslAttendanceImport.sql");

                // --- NEW: Form 16 / Salary Summary Stored Procedures ---
                RunSqlFile(conn, form16Path, "Form16.sql");

                // --- NEW: Biometric Integration Schema ---
                RunSqlFile(conn, biometricIntegrationPath, "BiometricIntegration.sql");

                // --- NEW: Employee Core SPs ---
                RunSqlFile(conn, employeePath, "Employee.sql");

                // --- NEW: Leave Management Schema ---
                RunSqlFile(conn, leaveManagementPath, "LeaveManagement.sql");

                // --- NEW: Shifts Schema ---
                RunSqlFile(conn, shiftsPath, "Shifts.sql");

                Log.Information("[DB] Migrations complete.");
            }
        }
        catch (Exception ex)
        {
            Log.Fatal(ex, "[DB] CRITICAL ERROR during Database Initialization");
        }
    }

    // Reads a SQL file, splits on GO, and executes each batch independently
    private static void RunSqlFile(SqlConnection conn, string filePath, string label)
    {
        if (!File.Exists(filePath))
        {
            Log.Warning("[DB] SQL file not found: {FilePath}", filePath);
            return;
        }

        var script = File.ReadAllText(filePath);
        var batches = Regex.Split(script, @"^\s*GO\s*$",
            RegexOptions.Multiline | RegexOptions.IgnoreCase);

        int success = 0, skipped = 0;
        foreach (var batch in batches)
        {
            if (string.IsNullOrWhiteSpace(batch)) continue;
            try
            {
                conn.Execute(batch);
                success++;
            }
            catch (Exception ex)
            {
                // Log and continue — one bad batch shouldn't block the rest
                skipped++;
                Log.Warning("[DB] Batch skipped in {Label}: {Error}", label, ex.Message.Split('\n')[0]);
            }
        }

        Log.Information("[DB] Finished running {Label}. {Success} batches applied, {Skipped} skipped.", label, success, skipped);

        // Ensure stored procedures are always up-to-date on every start.
        if (label.Equals("migrations.sql", StringComparison.OrdinalIgnoreCase) || 
            label.Equals("LeaveTypes.sql", StringComparison.OrdinalIgnoreCase) ||
            label.Equals("Employees_Lookup.sql", StringComparison.OrdinalIgnoreCase) ||
            label.Equals("Attendence.sql", StringComparison.OrdinalIgnoreCase) ||
            label.Equals("OrgOT.sql", StringComparison.OrdinalIgnoreCase) ||
            label.Equals("ProfessionalTax.sql", StringComparison.OrdinalIgnoreCase) ||
            label.Equals("Allowances.sql", StringComparison.OrdinalIgnoreCase) ||
            label.Equals("Deduction.sql", StringComparison.OrdinalIgnoreCase) ||
            label.Equals("SalaryYear.sql", StringComparison.OrdinalIgnoreCase) ||
            label.Equals("SalarySettings.sql", StringComparison.OrdinalIgnoreCase) ||
            label.Equals("SalaryPerEmployee.sql", StringComparison.OrdinalIgnoreCase) ||
            label.Equals("WeekendConfig.sql", StringComparison.OrdinalIgnoreCase) ||
            label.Equals("EsslAttendanceImport.sql", StringComparison.OrdinalIgnoreCase) ||
            label.Equals("BiometricIntegration.sql", StringComparison.OrdinalIgnoreCase) ||
            label.Equals("Employee.sql", StringComparison.OrdinalIgnoreCase) ||
            label.Equals("LeaveManagement.sql", StringComparison.OrdinalIgnoreCase) ||
            label.Equals("Shifts.sql", StringComparison.OrdinalIgnoreCase) ||
            label.Equals("Form16.sql", StringComparison.OrdinalIgnoreCase))
        {
            ApplyProceduresAsCreateOrAlter(conn, script);
        }
    }

    private static void ApplyProceduresAsCreateOrAlter(SqlConnection conn, string script)
    {
        var batches = Regex.Split(script, @"^\s*GO\s*$",
            RegexOptions.Multiline | RegexOptions.IgnoreCase);

        int applied = 0, failed = 0;
        foreach (var batch in batches)
        {
            if (string.IsNullOrWhiteSpace(batch)) continue;
            if (Regex.IsMatch(batch, @"EXEC\s*\(\s*'", RegexOptions.IgnoreCase)) continue;

            var procName = GetProcedureName(batch);
            if (string.IsNullOrEmpty(procName)) continue;

            try
            {
                // Compatibility mode for older SQL Servers (2005-2014)
                conn.Execute($"IF OBJECT_ID('{procName}', 'P') IS NOT NULL DROP PROCEDURE {procName}");
                conn.Execute(batch);
                applied++;
            }
            catch (Exception ex)
            {
                failed++;
                Log.Warning("[DB] Procedure {Proc} apply skipped: {Error}", procName, ex.Message.Split('\n')[0]);
            }
        }

        if (applied + failed > 0)
        {
            Log.Information("[DB] Procedures refreshed (Compatibility Mode). {Applied} applied, {Failed} skipped.", applied, failed);
        }
    }

    private static string? GetProcedureName(string batch)
    {
        var match = Regex.Match(batch, @"\bCREATE\s+(?:OR\s+ALTER\s+)?PROCEDURE\s+(?:\[?dbo\]?\.?|)?\[?(\w+)\]?", RegexOptions.IgnoreCase);
        return match.Success ? match.Groups[1].Value : null;
    }

    // Seed called only on fresh database
    private static void SeedInitialData(SqlConnection conn, string adminEmail, string adminPassword)
    {
        var orgCount = conn.ExecuteScalar<int>("SELECT COUNT(*) FROM organizations");
        if (orgCount > 0) return;

        // Insert default organization
        conn.Execute("INSERT INTO organizations (name, email) VALUES ('ProDesX HQ', 'hq@prodesx.com')");
        var orgId = conn.ExecuteScalar<int>("SELECT TOP 1 id FROM organizations ORDER BY id DESC");

        // Insert SuperAdmin (password from config)
        string passHash = BCrypt.Net.BCrypt.HashPassword(adminPassword);
        conn.Execute(@"
            INSERT INTO users (name, email, password_hash, role, organization_id)
            VALUES ('Super Admin', @Email, @Hash, 'SuperAdmin', @OrgId)",
            new { Email = adminEmail, Hash = passHash, OrgId = orgId });

        var superAdminId = conn.ExecuteScalar<int>("SELECT TOP 1 id FROM users ORDER BY id DESC");
        var superAdminRoleId = conn.ExecuteScalar<int>("SELECT RoleID FROM Roles WHERE RoleName = 'SuperAdmin'");

        // Give SuperAdmin an entry in UserOrganizationAccess for the home org
        conn.Execute(@"
            INSERT INTO UserOrganizationAccess (UserID, OrganizationID, RoleID, GrantedByID)
            VALUES (@UserId, @OrgId, @RoleId, @UserId)",
            new { UserId = superAdminId, OrgId = orgId, RoleId = superAdminRoleId });

        Log.Information("[DB] SuperAdmin ('{Email}') created and seeded from config.", adminEmail);
    }
}
