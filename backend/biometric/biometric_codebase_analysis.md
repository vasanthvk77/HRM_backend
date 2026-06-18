# NIthra People – Biometric Attendance System: Codebase Analysis

## 1. High-Level System Architecture

The four repositories together form a **ZKTeco biometric-device attendance pipeline** for the NIthra People HR platform. Each project has a distinct role:

```
┌──────────────────────────────────────────────────────────────┐
│  ZKTeco Biometric Device (fingerprint / face scanner)         │
│  Speaks the ZKTeco PUSH protocol over HTTP                    │
└──────────────┬───────────────────────────────────────────────┘
               │ HTTP (iclock/cdata, iclock/getrequest, …)
               ▼
┌─────────────────────────────┐   ┌──────────────────────────────┐
│  AuraClock Source           │   │  BIOMETRIC_BRIDGE (UPDATED)  │
│  ASP.NET Core Web API       │   │  ASP.NET Core Web API        │
│  (full-featured, production)│   │  (lean EF-Core refactor)     │
└──────────────┬──────────────┘   └──────────────┬───────────────┘
               │                                 │
               │ MySQL (raw ADO.NET + Dapper)     │ MySQL (EF Core)
               ▼                                 ▼
┌─────────────────────────────────────────────────────────────┐
│  MySQL Database  (deviceActivity, deviceUsers, biometrics,  │
│                   realtimeLogs, deviceSettings, Devices, …) │
└──────────────────────────────┬──────────────────────────────┘
                               │ HTTP POST (attendance records)
                               ▼
           https://gqmvukl4w2.execute-api.ap-south-1.amazonaws.com
           (AWS Lambda – NIthra People attendance store)

┌──────────────────────────────────────────────────────────────┐
│  NetFrameworkZKTecoAttLogsDemo                               │
│  Windows Forms desktop app (ZKTeco Standalone SDK demo)      │
│  Used for direct USB / TCP SDK access during development     │
└──────────────────────────────────────────────────────────────┘

┌──────────────────────────────────────────────────────────────┐
│  Biometric (original BiometricBridge)                        │
│  Minimal ASP.NET Core API  +  EF Core scaffold               │
│  Earlier / simpler version of BIOMETRIC_BRIDGE (UPDATED)     │
└──────────────────────────────────────────────────────────────┘
```

---

## 2. Project-by-Project Breakdown

### 2.1 AuraClock Source (`AuraClock/`)
**Stack:** ASP.NET Core Web API · MySQL (MySql.Data + Dapper) · .NET 6+

This is the **main production server**. It implements the complete ZKTeco PUSH protocol server that biometric devices call home to.

#### Controllers
| File | Route prefix | Purpose |
|------|-------------|---------|
| [DeviceController.cs](file:///d:/downloads/NIthra%20people/AuraClock%20Source/AuraClock/Controllers/DeviceController.cs) | `iclock/` | Core ZKTeco PUSH endpoint handler |
| [UserController.cs](file:///d:/downloads/NIthra%20people/AuraClock%20Source/AuraClock/Controllers/UserController.cs) | `users/` | User CRUD + copy between devices |
| [RestrictedDeviceController.cs](file:///d:/downloads/NIthra%20people/AuraClock%20Source/AuraClock/Controllers/RestrictedDeviceController.cs) | `api/RestrictedDevice` | Managed device registry |
| [ZKTPushController.cs](file:///d:/downloads/NIthra%20people/AuraClock%20Source/AuraClock/Controllers/ZKTPushController.cs) | `iclock/` | **Fully commented out** – archived predecessor of DeviceController |

#### Key Data Flow (ZKTeco PUSH Protocol)
```
Device → GET  iclock/cdata?SN=xxx           → server sends config (stamps, timezone, flags)
Device → POST iclock/cdata?table=attlog     → server stores attendance records
Device → POST iclock/cdata?table=operlog    → server stores user / template changes
Device → GET  iclock/getrequest?SN=xxx      → server delivers queued commands
Device → POST iclock/devicecmd?SN=xxx       → device acknowledges command execution
```

#### Models / DB Layer
| File | Role |
|------|------|
| [DBFunctionsMySQL.cs](file:///d:/downloads/NIthra%20people/AuraClock%20Source/AuraClock/Models/DBFunctionsMySQL.cs) | All MySQL operations (ADO.NET + Dapper), 1 246 lines |
| [UserInfo.cs](file:///d:/downloads/NIthra%20people/AuraClock%20Source/AuraClock/Models/UserInfo.cs) | User entity + `GetUserFromDB`, `DeleteUser` |
| [BioTemplate.cs](file:///d:/downloads/NIthra%20people/AuraClock%20Source/AuraClock/Models/BioTemplate.cs) | Finger/face template storage entity |
| [DeviceParameters.cs](file:///d:/downloads/NIthra%20people/AuraClock%20Source/AuraClock/Models/DeviceParameters.cs) | Per-device in-memory state (stamps) |

#### Attendance Record Pipeline
1. `ProcessAttLogsV2()` parses the raw tab-delimited attendance log from the device.
2. `DBFunctionsMySQL.SaveRecordToDB()` checks the **Devices** table to see if the device is "restricted".  
   - If **restricted** → record is **silently dropped** (not forwarded).  
   - If **not restricted** → POSTs the records as JSON to the **AWS Lambda** endpoint: `https://gqmvukl4w2.execute-api.ap-south-1.amazonaws.com/production/common-api-attendance-store`.
3. The old direct-to-MySQL path is commented out; the live path bypasses the local DB entirely for attendance records.

#### License System ([License.cs](file:///d:/downloads/NIthra%20people/AuraClock%20Source/AuraClock/License.cs))
- Reads `LicenseKey` and `ActivationKey` from `appsettings.json`.
- `ActivationKey` is AES-256-CBC encrypted (Rijndael, SHA1 key derivation, `PasswordDeriveBytes`).
- Decrypted payload = `MachineID + StartDate(yyyyMMdd) + EndDate(yyyyMMdd)`.
- Checks machine ID equality and date validity.
- **Note:** License validation is **commented out** on all endpoints in the current code — the server always behaves as "activated."

---

### 2.2 Biometric (`Biometric/src/`)
**Stack:** ASP.NET Core · EF Core (scaffold only)

This is an **early / skeletal version** of the bridge. It has:
- A `BiometricBridge.Core` project with `BiometricDbContext` and entity classes.
- A `BiometricBridge.Api` with a minimal `Program.cs` (no controllers listed in its `Controllers/` folder at the time of this snapshot).
- No attendance processing logic — purely a DB-context scaffold.

---

### 2.3 BIOMETRIC_BRIDGE (UPDATED) (`BIO/`)
**Stack:** ASP.NET Core · EF Core + MySQL (Pomelo) · XML + JSON formatters · Swagger

This is a **cleaner, refactored version** of the bridge using EF Core dependency injection instead of static ADO.NET.

#### Controllers
| File | Route | Purpose |
|------|-------|---------|
| [CdataController.cs](file:///d:/downloads/NIthra%20people/BIOMETRIC_BRIDGE%28UPDATED%29/BIO/BiometricBridge.Api/Controllers/CdataController.cs) | `POST iclock/cdata` | Accepts XML/JSON; routes by `Operation` field: ATTLOG / USERINFO / FPTEMPLATES / FACETEMPLATES |
| [GetRequestController.cs](file:///d:/downloads/NIthra%20people/BIOMETRIC_BRIDGE%28UPDATED%29/BIO/BiometricBridge.Api/Controllers/GetRequestController.cs) | `GET iclock/getrequest?SN=` | Returns next unexecuted command for a device |
| [DeviceCmdController.cs](file:///d:/downloads/NIthra%20people/BIOMETRIC_BRIDGE%28UPDATED%29/BIO/BiometricBridge.Api/Controllers/DeviceCmdController.cs) | `iclock/devicecmd` | Handles device command acknowledgements |

#### Entities
| Entity | Table |
|--------|-------|
| `AttendanceLog` | Attendance punch records |
| `DeviceUser` | Users enrolled on a device |
| `Template` | Finger/face biometric templates |
| `DeviceCommand` | Queued commands (has `Executed` flag) |

#### Program.cs highlights
- Uses `builder.Services.AddDbContext<BiometricDbContext>()` with Pomelo MySQL.
- XML and JSON formatters registered side-by-side.
- Swagger UI enabled **in development only** (good practice).

---

### 2.4 NetFrameworkZKTecoAttLogsDemo (`NetFrameworkZKTecoAttLogsDemo-master/`)
**Stack:** .NET Framework (WinForms) · ZKTeco Standalone SDK v6.3.1.37

A **Windows desktop demo application** from ZKTeco's official SDK demo, adapted for NIthra. It connects to devices **directly** via TCP/IP or USB (not the PUSH protocol) using the proprietary ZKEMKEEPER COM SDK.

#### Main Form Sections (menu panels)
| Menu | Form loaded | Purpose |
|------|------------|---------|
| Terminal | `TerminalForm` | Connect / disconnect device, read device info |
| User | `UserMngForm` | Enroll / list / delete users and fingerprints |
| Personalize | `PersonalizeMngForm` | Device display / voice customisation |
| Data | `DataMngForm` | Download attendance logs, clear logs |
| Access | `AccessMngForm` | Access control rules |
| Other | `OtherMngForm` | Misc SDK operations |

`SDKHelper.cs` (247 KB) is a comprehensive wrapper over the ZKTeco COM SDK, covering every SDK call.

---

## 3. Core Features

| Feature | Where |
|---------|-------|
| **Real-time attendance collection** via ZKTeco PUSH | AuraClock – `DeviceController.cdata` |
| **Forward attendance to AWS Lambda** | AuraClock – `DBFunctionsMySQL.SaveRecordToDB` |
| **Restricted device filtering** (block forwarding) | AuraClock – `DBFunctionsMySQL.SaveRecordToDB` |
| **Biometric template sync** (finger + face + BIODATA) | AuraClock – `ProcessFingerDataV2`, `ProcessFaceDataV2`, `ProcessTemplateData` |
| **User enrolment sync** (push/pull across devices) | AuraClock – `UserController.CopyUser`, `SaveUserDB` |
| **Device health / activity tracking** | AuraClock – `DeviceActivity` table, `UpdateDeviceActivity()` |
| **Device command queue** (Reboot, DownloadRecords, etc.) | AuraClock – `DBFunctionsMySQL.SaveCommand / GetCommand` |
| **Timezone per device** | AuraClock – `DBFunctionsMySQL.GetTimezone` |
| **EF Core clean-room version** | BIOMETRIC_BRIDGE UPDATED |
| **Direct SDK device management** | NetFrameworkZKTecoAttLogsDemo |
| **License / activation system** | AuraClock – `License.cs` (currently bypassed) |

---

## 4. Security Measures – Analysis

### ✅ What Is Present

| Measure | Detail |
|---------|--------|
| **AES-256-CBC License encryption** | `License.cs` uses `RijndaelManaged` in CBC mode with a 256-bit key derived via `PasswordDeriveBytes` + SHA1, with a 16-byte IV. Protects activation keys. |
| **Token-based authentication (designed)** | `DBFunctionsMySQL.Authenticate(token)` queries an `authentication` table. `token` header is read on `Reboot`, `DownloadRecords`, `DownloadUsers`, `CopyUser`, etc. Parameterised query prevents SQL injection. |
| **Parameterised SQL everywhere** | All ADO.NET queries use `Parameters.AddWithValue(...)`. No string concatenation in SQL → no SQL injection risk. |
| **Dapper typed queries** | Device CRUD via Dapper uses typed parameter objects, also safe. |
| **Restricted device list** | A `Devices` table acts as a block-list. Records from listed device serials are silently discarded before forwarding. |
| **Input sanitisation (serial numbers)** | SN strings from query params are trimmed at the first space character to prevent injection of extra parameters. |
| **Configurable logging** | `Logs:SaveLog` flag prevents writing sensitive body data to disk by default. |
| **Swagger restricted to Development** | `BIOMETRIC_BRIDGE UPDATED` only enables Swagger when `env.IsDevelopment()`. |
| **User Photo parameter mismatch guard** | `SaveUserPicToDB` uses `@userPic` but code comments out the `@userpic` alias – minor but it shows awareness of param-name injection. |

### ⚠️ Security Gaps / Risks

| Risk | Location | Detail |
|------|----------|--------|
| **Authentication completely bypassed** | `DeviceController`, `UserController` | Every `if (DBFunctionsMySQL.Authenticate(token))` block is **commented out**. All endpoints are effectively **open / unauthenticated** in the current code. |
| **License check bypassed** | All controllers | The `License.isLicenseValid()` guards are commented out. Any caller can use the API without a valid license. |
| **Hardcoded DB credentials in appsettings** | `appsettings.json` | MySQL password `Admin@123` is committed in plain text. Should use secrets management or environment variables. |
| **Hardcoded device serial** | `UserController.SaveUserDB` | `sourceDevice` and `targetDevice` are hardcoded to `"JYK8240100123"`. |
| **Static connection string in class field** | `DBFunctionsMySQL` | `_connectionString` is a static field initialised at class load time from `appsettings.json`, meaning a reconfiguration requires a process restart. |
| **No rate limiting** | All controllers | The PUSH endpoints (especially `cdata`) can be flooded; no throttling or IP allow-listing is in place. |
| **Empty catch blocks** | Throughout | Many exceptions are silently swallowed (e.g., in `License.isLicenseValid()`), making failures invisible. |
| **No HTTPS enforcement** | Kestrel config | Kestrel is configured on `http://0.0.0.0:80` only. TLS is expected to be terminated upstream (reverse proxy), but this is not documented. |
| **`RijndaelManaged` is obsolete** | `License.cs` | `RijndaelManaged` is marked obsolete in .NET 6+. Should migrate to `Aes.Create()` with explicit CBC mode. |
| **`PasswordDeriveBytes` is non-standard** | `License.cs` | `PasswordDeriveBytes` (PKCS#1) is non-standard and deprecated. `Rfc2898DeriveBytes` (PBKDF2) should be used instead. |
| **Attendance forwarded to external AWS URL** | `DBFunctionsMySQL` | The AWS Lambda URL is hardcoded. No mTLS or signing of the outbound request is shown; relies solely on the URL being secret. |

---

## 5. Data Flow Summary

```
ZKTeco Device
    │
    │ POST /iclock/cdata?table=attlog&SN=XXXXXX
    ▼
DeviceController.cdata()
    └─ cdataV2()
         └─ ProcessAttLogsV2(body, SN)
               │
               └─ DBFunctionsMySQL.SaveRecordToDB(records, SN)
                       │
                       ├── GetAllDevices()  ← checks Devices table
                       │       if SN is in list → STOP (restricted)
                       │
                       └── HttpClient.PostAsJsonAsync(AWS Lambda URL, records)
                               → attendance stored in NIthra cloud
```

---

## 6. Technology Stack Summary

| Layer | Technology |
|-------|-----------|
| API framework | ASP.NET Core (AuraClock), ASP.NET Core + EF Core (BiometricBridge) |
| Database | MySQL 8 |
| DB access | MySql.Data (ADO.NET), Dapper, EF Core (Pomelo provider) |
| Device protocol | ZKTeco PUSH SDK v2 (HTTP text protocol) |
| Direct device SDK | ZKTeco Standalone SDK v6.3.1.37 (COM/ZKEMKEEPER) |
| Cloud integration | AWS API Gateway + Lambda (ap-south-1 region) |
| Encryption | AES-256-CBC (Rijndael) + PasswordDeriveBytes (SHA1) |
| Serialisation | System.Text.Json, Newtonsoft.Json, XML (XmlSerializer) |
| Authentication | Token-based (DB table) – **currently disabled** |
