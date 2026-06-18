# Implementation Plan: Biometric Attendance System — SQL Server Migration

## Goal
Rebuild the NIthra People biometric attendance pipeline as a single, clean ASP.NET Core 9 solution that:
- Implements **all core features** from `AuraClock Source` and `BIOMETRIC_BRIDGE (UPDATED)`
- Replaces **MySQL** with **SQL Server** throughout (ADO.NET + EF Core layers)
- Fixes the **security gaps** identified in the analysis (re-enable auth, token middleware)
- Uses the cleaner **EF Core + DI pattern** from `BIOMETRIC_BRIDGE (UPDATED)` as the architectural baseline

---

## User Review Required

> [!IMPORTANT]
> **Target SQL Server instance**: Please confirm the SQL Server connection string format:
> - Windows Authentication: `Server=.\SQLEXPRESS;Database=BiometricDB;Trusted_Connection=True;`
> - SQL Auth: `Server=localhost;Database=BiometricDB;User Id=sa;Password=xxx;`

> [!IMPORTANT]
> **Which project gets migrated?**  
> Recommendation: Use **AuraClock Source** as the base (it has all the protocol logic), refactor its DB layer to SQL Server, and adopt the EF Core pattern from BIOMETRIC_BRIDGE (UPDATED) for the entity/context layer.

> [!WARNING]
> **Authentication re-enablement**: The plan re-enables the commented-out `DBFunctions.Authenticate(token)` checks. Every management API (`Reboot`, `DownloadRecords`, `CopyUser`, etc.) will require a valid token in the `token` request header. Confirm this is desired.

---

## Open Questions

1. Should the new project be a **single solution** (one API handles both PUSH protocol + management) or **two separate APIs** (PUSH bridge vs management API)?
2. Should the `DeleteAllUsers` and `DeleteAllData` endpoints remain **disabled** (currently "Disabled by Admin")?
3. Should the **AWS Lambda forwarding** be kept, or should attendance land only in SQL Server locally?
4. Should the **License system** (`License.cs`) be kept, removed, or upgraded to use `Aes.Create()` + PBKDF2?

---

## Proposed Changes

### Solution Structure

```
BiometricAttendance.sln
├── BiometricAttendance.Api          (ASP.NET Core Web API — entry point)
├── BiometricAttendance.Core         (EF Core entities, DbContext, migrations)
└── BiometricAttendance.Data         (ADO.NET data access layer — replaces DBFunctionsMySQL.cs)
```

---

### Phase 1 — NuGet Package Changes

---

#### [MODIFY] AuraClock.csproj
```diff
- <PackageReference Include="MySql.Data" Version="8.0.32" />
- <PackageReference Include="Pomelo.EntityFrameworkCore.MySql" Version="9.0.0" />
+ <PackageReference Include="Microsoft.Data.SqlClient" Version="5.2.2" />
+ <PackageReference Include="Microsoft.EntityFrameworkCore.SqlServer" Version="9.0.0" />
  <PackageReference Include="Dapper" Version="2.1.66" />
  <PackageReference Include="Newtonsoft.Json" Version="13.0.3" />
  <PackageReference Include="Swashbuckle.AspNetCore" Version="9.0.6" />
```

#### [MODIFY] BiometricBridge.Core.csproj
```diff
- <PackageReference Include="Pomelo.EntityFrameworkCore.MySql" Version="9.0.0" />
+ <PackageReference Include="Microsoft.EntityFrameworkCore.SqlServer" Version="9.0.0" />
```

#### [MODIFY] BiometricBridge.Api.csproj
```diff
- <PackageReference Include="Pomelo.EntityFrameworkCore.MySql" Version="9.0.0" />
+ <PackageReference Include="Microsoft.EntityFrameworkCore.SqlServer" Version="9.0.0" />
```

---

### Phase 2 — Connection String & Configuration

---

#### [MODIFY] appsettings.json (AuraClock)
```diff
- "DBConnection": "server=localhost;port=3306;database=auraclock;user=root;password=Admin@123;"
+ "DBConnection": "Server=localhost;Database=BiometricDB;Trusted_Connection=True;TrustServerCertificate=True;"
```
> Remove hardcoded credentials. Use Windows Auth or environment variable injection via `appsettings.Production.json`.

#### [MODIFY] appsettings.json (BiometricBridge)
```diff
- "DefaultConnection": "server=localhost;..."
+ "DefaultConnection": "Server=localhost;Database=BiometricDB;Trusted_Connection=True;TrustServerCertificate=True;"
```

---

### Phase 3 — DB Layer Rewrite (`DBFunctionsMySQL.cs` → `DBFunctions.cs`)

This is the **largest change**. Two categories of work:

#### 3a. Driver swap — every connection/command object
```diff
- using MySql.Data.MySqlClient;
+ using Microsoft.Data.SqlClient;

- new MySqlConnection(connectionString)
+ new SqlConnection(connectionString)

- new MySqlCommand()
+ new SqlCommand()

- MySqlDataReader
+ SqlDataReader
```

#### 3b. SQL syntax — `ON DUPLICATE KEY UPDATE` → `MERGE`

MySQL's `ON DUPLICATE KEY UPDATE` has **no direct equivalent** in SQL Server. Replace with T-SQL `MERGE`.

**Pattern used in 5 places**: `UpdateDeviceActivity`, `UpdateDeviceInfo`, `UpdateDeviceProtocol`, `SaveUsersToDB`, `SaveTemplatesToDB`

**Template to use for each:**
```sql
-- MySQL (OLD):
INSERT INTO deviceActivity (deviceSerial, lastActivity, host, deviceIP)
VALUES (@deviceSerial, @lastActivity, @host, @deviceIP)
ON DUPLICATE KEY UPDATE lastActivity=@lastActivity, host=@host, deviceIP=@deviceIP;

-- SQL Server (NEW):
MERGE deviceActivity AS target
USING (SELECT @deviceSerial AS deviceSerial) AS source
    ON target.deviceSerial = source.deviceSerial
WHEN MATCHED THEN
    UPDATE SET lastActivity=@lastActivity, host=@host, deviceIP=@deviceIP
WHEN NOT MATCHED THEN
    INSERT (deviceSerial, lastActivity, host, deviceIP)
    VALUES (@deviceSerial, @lastActivity, @host, @deviceIP);
```

**All 5 MERGE rewrites needed:**

| Method | Table | Merge Key |
|--------|-------|-----------|
| `UpdateDeviceActivity()` | `deviceActivity` | `deviceSerial` |
| `UpdateDeviceInfo()` | `deviceActivity` | `deviceSerial` |
| `UpdateDeviceProtocol()` | `deviceActivity` | `deviceSerial` |
| `SaveUsersToDB()` | `deviceUsers` | `deviceSerial + user` |
| `SaveTemplatesToDB()` | `biometrics` | `deviceSerial + user + templType + templateIndex` |

#### 3c. `INSERT IGNORE` → conditional insert

Used in the old local `realtimeLogs` path (now commented out, but kept for reference):
```sql
-- MySQL:
INSERT IGNORE INTO realtimeLogs (...)
-- SQL Server:
IF NOT EXISTS (SELECT 1 FROM realtimeLogs WHERE ...) INSERT INTO realtimeLogs (...)
```

#### 3d. Backtick identifiers → square brackets

MySQL uses backticks for reserved words (`` `group` ``). SQL Server uses square brackets.
```diff
- `group`
+ [group]
```
Affected in `SaveUsersToDB` query.

#### 3e. `LIKE '%{0}%'` with string format → parameterised
The `ListDevices()` method uses `string.Format` to inject `deviceSerial` into a LIKE clause, which is a SQL injection risk. Fix:
```diff
- string cmdQuery = "SELECT ... WHERE deviceSerial LIKE '%{0}%' ...";
- cmdQuery = string.Format(cmdQuery, deviceSerial);
+ string cmdQuery = "SELECT ... WHERE deviceSerial LIKE @serialFilter ...";
+ loadCmd.Parameters.AddWithValue("@serialFilter", $"%{deviceSerial}%");
```

#### 3f. Dapper device CRUD — driver-agnostic (no change needed)
Dapper works with `IDbConnection`. Only change: swap `MySqlConnection` → `SqlConnection` for the connection object. The queries themselves need no change.

---

### Phase 4 — EF Core Provider Swap (BiometricBridge.Core + Api)

#### [MODIFY] BiometricDbContext.cs
No changes to the context class itself — only the registration changes.

#### [MODIFY] Program.cs (BiometricBridge.Api)
```diff
- options.UseMySql(
-     builder.Configuration.GetConnectionString("DefaultConnection"),
-     new MySqlServerVersion(new Version(8, 0, 36))
- )
+ options.UseSqlServer(
+     builder.Configuration.GetConnectionString("DefaultConnection")
+ )
```

#### [NEW] EF Core Migrations
After the provider swap, drop existing migrations and regenerate:
```bash
dotnet ef migrations add InitialSqlServer --project BiometricBridge.Core --startup-project BiometricBridge.Api
dotnet ef database update --project BiometricBridge.Core --startup-project BiometricBridge.Api
```

---

### Phase 5 — SQL Server Database Schema

Create the following tables (equivalent to MySQL schema, with T-SQL syntax):

```sql
-- Devices block-list
CREATE TABLE Devices (
    Id           INT IDENTITY(1,1) PRIMARY KEY,
    DeviceSerial NVARCHAR(100) NOT NULL UNIQUE
);

-- Device heartbeat & info
CREATE TABLE deviceActivity (
    deviceSerial  NVARCHAR(100) PRIMARY KEY,
    lastActivity  DATETIME2    NOT NULL DEFAULT GETDATE(),
    host          NVARCHAR(255) NULL,
    deviceIP      NVARCHAR(50)  NULL,
    deviceVersion NVARCHAR(100) NULL,
    deviceName    NVARCHAR(255) NULL,
    pushVersion   NVARCHAR(20)  NULL
);

-- Device settings (timezone etc.)
CREATE TABLE deviceSettings (
    deviceSerial NVARCHAR(100) PRIMARY KEY,
    timezone     NVARCHAR(20)  NOT NULL DEFAULT '330'
);

-- Enrolled users
CREATE TABLE deviceUsers (
    deviceSerial NVARCHAR(100)  NOT NULL,
    [user]       NVARCHAR(50)   NOT NULL,
    name         NVARCHAR(255)  NULL,
    card         NVARCHAR(50)   NULL,
    password     NVARCHAR(100)  NULL,
    privilege    NVARCHAR(10)   NULL DEFAULT '0',
    [group]      INT            NULL DEFAULT 1,
    userPic      NVARCHAR(MAX)  NULL,
    PRIMARY KEY (deviceSerial, [user])
);

-- Biometric templates
CREATE TABLE biometrics (
    deviceSerial    NVARCHAR(100) NOT NULL,
    [user]          NVARCHAR(50)  NOT NULL,
    templType       NVARCHAR(10)  NOT NULL,
    templateIndex   INT           NOT NULL DEFAULT 0,
    template        NVARCHAR(MAX) NULL,
    majorver        NVARCHAR(20)  NULL,
    minorver        NVARCHAR(20)  NULL,
    PRIMARY KEY (deviceSerial, [user], templType, templateIndex)
);

-- Device command queue
CREATE TABLE commands (
    id            INT IDENTITY(1,1) PRIMARY KEY,
    deviceSerial  NVARCHAR(100) NOT NULL,
    commandTime   DATETIME2     NOT NULL DEFAULT GETDATE(),
    status        INT           NOT NULL DEFAULT 0,  -- 0=pending, 1=executed
    command       NVARCHAR(MAX) NOT NULL,
    issuer        NVARCHAR(255) NULL
);

-- API authentication tokens
CREATE TABLE authentication (
    id    INT IDENTITY(1,1) PRIMARY KEY,
    token NVARCHAR(500) NOT NULL UNIQUE
);

-- Real-time attendance logs (local buffer, before forwarding)
CREATE TABLE realtimeLogs (
    id           INT IDENTITY(1,1) PRIMARY KEY,
    deviceSerial NVARCHAR(100) NOT NULL,
    [user]       NVARCHAR(50)  NOT NULL,
    recordTime   DATETIME2     NOT NULL,
    inOutMode    INT           NOT NULL DEFAULT 0,
    verifyType   NVARCHAR(10)  NULL,
    status       INT           NOT NULL DEFAULT 0,  -- 0=unsynced, 1=synced
    CONSTRAINT UQ_realtimelogs UNIQUE (deviceSerial, [user], recordTime)
);
```

---

### Phase 6 — Security: Re-enable Authentication

Currently all `Authenticate(token)` blocks are commented out. The plan is to **re-enable them using ASP.NET Core middleware** instead of per-endpoint checks.

#### [NEW] TokenAuthMiddleware.cs
```csharp
public class TokenAuthMiddleware
{
    private readonly RequestDelegate _next;
    public TokenAuthMiddleware(RequestDelegate next) => _next = next;

    public async Task InvokeAsync(HttpContext context, BiometricDbContext db)
    {
        // PUSH protocol endpoints are called by devices — no token needed
        var path = context.Request.Path.Value ?? "";
        if (path.StartsWith("/iclock/"))
        {
            await _next(context);
            return;
        }

        // Management endpoints require a valid token
        var token = context.Request.Headers["token"].FirstOrDefault();
        if (string.IsNullOrEmpty(token) || !db.AuthTokens.Any(t => t.Token == token))
        {
            context.Response.StatusCode = 401;
            await context.Response.WriteAsync("Unauthorized");
            return;
        }
        await _next(context);
    }
}
```

#### [MODIFY] Program.cs
```csharp
app.UseMiddleware<TokenAuthMiddleware>();
```

#### [MODIFY] DeviceController.cs + UserController.cs
- Remove all the commented-out `if (DBFunctions.Authenticate(token))` blocks — now handled centrally by middleware.
- Remove the per-endpoint `token` header reading.

---

### Phase 7 — License System (Optional Upgrade)

> [!NOTE]
> The existing `License.cs` uses deprecated `RijndaelManaged` + `PasswordDeriveBytes`. Since it is currently bypassed, two options:

**Option A (Recommended):** Remove `License.cs` entirely and rely on the token-based auth middleware instead.  
**Option B:** Upgrade to `Aes.Create()` + `Rfc2898DeriveBytes` (PBKDF2) if machine-bound licensing is needed.

---

### Phase 8 — Core Feature Checklist (Verification)

All features from the existing system must be preserved:

| Feature | Handled By | Status After Migration |
|---------|-----------|------------------------|
| ZKTeco PUSH — attendance collect (`cdata`) | `DeviceController` | ✅ No logic change, only DB layer |
| ZKTeco PUSH — user/template sync (`operlog`) | `DeviceController` | ✅ No logic change |
| Command queue — get/deliver | `DeviceController.GetRequest()` + `DBFunctions.GetCommand()` | ✅ MERGE rewrite only |
| Command queue — ACK | `DeviceController.devicecmd()` | ✅ No change |
| Forward attendance to AWS Lambda | `DBFunctions.SaveRecordToDB()` | ✅ No change (HTTP call, DB-independent) |
| Restricted device filtering | `DBFunctions.SaveRecordToDB()` → `GetAllDevices()` | ✅ Dapper query, driver swap only |
| Device heartbeat tracking | `DBFunctions.UpdateDeviceActivity()` | ✅ MERGE rewrite |
| Device command dispatch (Reboot, DownloadRecords, DownloadUsers) | `DeviceController` | ✅ No change |
| User CRUD — save, list, delete | `UserController` + `UserInfoAPI` | ✅ Driver swap + MERGE |
| User cross-device copy | `UserController.CopyUser()` | ✅ No change |
| Biometric template storage | `DBFunctions.SaveTemplatesToDB()` | ✅ MERGE rewrite |
| Timezone per device | `DBFunctions.GetTimezone()` | ✅ Driver swap |
| EF Core PUSH handler | `CdataController` / `GetRequestController` | ✅ Provider swap |
| API auth | Middleware (new) | ✅ Re-enabled |

---

## Verification Plan

### Automated
1. Build both projects — zero compile errors after package and driver swap.
2. Run `dotnet ef migrations add` — migration generates without errors.
3. Run `dotnet ef database update` — tables created in SQL Server.

### Manual / Integration
1. **`GET /iclock/check`** → returns `"service running"` and `"Activated: True"`.
2. **`GET /iclock/checkdb`** → returns `"DB connection successful"` against SQL Server.
3. Configure a ZKTeco device (or use Postman to simulate):
   - `GET /iclock/cdata?SN=TEST001` → returns config block.
   - `POST /iclock/cdata?SN=TEST001&table=attlog` with sample log body → record forwarded to AWS / stored.
   - `GET /iclock/getrequest?SN=TEST001` → returns `"OK"` or a queued command.
4. **`POST /users/SaveUserDB`** with JSON body → user saved and command queued.
5. **Management endpoints with invalid/missing token** → `401 Unauthorized`.
6. **Management endpoints with valid token** → `200 OK`.

---

## File-by-File Summary of Changes

| File | Change Type | What Changes |
|------|-------------|--------------|
| `AuraClock.csproj` | MODIFY | Remove MySql.Data + Pomelo; add Microsoft.Data.SqlClient + EF SqlServer |
| `appsettings.json` | MODIFY | SQL Server connection string; remove hardcoded password |
| `Models/DBFunctionsMySQL.cs` | MODIFY (rename to `DBFunctions.cs`) | All `MySql*` → `Sql*`; 5× MERGE rewrites; `LIKE` fix; backtick→bracket |
| `Models/UserInfo.cs` | MODIFY | `MySql*` → `Sql*`; backtick→bracket in `SaveUser()` |
| `Models/BioTemplate.cs` | MODIFY | `MySql*` → `Sql*` |
| `Controllers/DeviceController.cs` | MODIFY | Remove per-endpoint auth comments; reference updated `DBFunctions` |
| `Controllers/UserController.cs` | MODIFY | Remove per-endpoint auth comments |
| `Controllers/RestrictedDeviceController.cs` | NO CHANGE | Dapper queries are already provider-agnostic |
| `Program.cs` (AuraClock) | MODIFY | Register `TokenAuthMiddleware` |
| `TokenAuthMiddleware.cs` | NEW | Central token auth, bypassing `/iclock/*` routes |
| `BiometricBridge.Core.csproj` | MODIFY | Pomelo → SqlServer EF package |
| `BiometricBridge.Api.csproj` | MODIFY | Pomelo → SqlServer EF package |
| `BiometricBridge.Api/Program.cs` | MODIFY | `UseMySql()` → `UseSqlServer()` |
| `BiometricBridge.Core/Migrations/` | DELETE + REGENERATE | New SQL Server migrations |
| `schema.sql` | NEW | T-SQL CREATE TABLE scripts for all 8 tables |
