# Core Files & Methods — All Four Repositories

---

## 📁 1. AuraClock Source
**Path:** `d:\downloads\NIthra people\AuraClock Source\AuraClock\`  
**Type:** ASP.NET Core Web API · MySQL

---

### 🔵 Controllers

---

#### [DeviceController.cs](file:///d:/downloads/NIthra%20people/AuraClock%20Source/AuraClock/Controllers/DeviceController.cs)
**Route:** `iclock/`  
The primary ZKTeco PUSH protocol handler. Devices call this to send attendance data and receive commands.

| Method | HTTP | Route | What it does |
|--------|------|-------|--------------|
| `CheckDeviceActivity(string SN)` | GET | `checkdevice/{SN}` | Checks if a device is active (last heartbeat < 1 min) |
| `check()` | GET | `check` | Health check — returns server version & activation status |
| `checkdb()` | GET | `checkdb` | Tests MySQL DB connectivity |
| `devicecmd()` | GET/POST | `devicecmd` / `devicecmd.aspx` | Receives device's acknowledgement of a command execution |
| `GetRequest()` | GET | `getrequest` / `getrequest.aspx` | Returns next queued command for a device |
| `cdata()` | GET/POST | `cdata` / `cdata.aspx` | Main data sync endpoint — routes to `cdataV2()` |
| `cdataV2()` *(private)* | — | — | Handles GET (config push) and POST (data upload) from device |
| `ProcessAttLogsV2()` *(private)* | — | — | Parses tab-delimited attendance logs and saves to DB |
| `ProcessUserInfoV2()` *(private)* | — | — | Parses USER lines from `operlog` and saves to DB |
| `ProcessUserPic()` *(private)* | — | — | Parses USERPIC / BIOPHOTO lines and saves to DB |
| `ProcessFingerDataV2()` *(private)* | — | — | Parses FP lines and saves fingerprint templates |
| `ProcessFaceDataV2()` *(private)* | — | — | Parses FACE lines and saves face templates |
| `ProcessTemplateData()` *(private)* | — | — | Generic template parser for BIODATA entries |
| `UpdateLog()` *(static)* | — | — | Appends timestamped entries to daily log file |
| `Reboot(string deviceSerial, string issuer)` *(internal)* | — | — | Queues a REBOOT command for a device |
| `DownloadRecords(string deviceSerial, string dates, string user)` *(internal)* | — | — | Queues a DATA QUERY ATTLOG command |
| `Reboot()` | GET/POST | `Reboot` | HTTP endpoint — calls internal `Reboot()` |
| `DownloadRecords()` | GET/POST | `DownloadRecords` | HTTP endpoint — calls internal `DownloadRecords()` |
| `ListDevicesDB()` | GET/POST | `ListDevicesDB` | Returns list of all known devices from `deviceActivity` |
| `DownloadUsers(string deviceSerial, string user)` *(internal)* | — | — | Queues CHECK command to pull user data from device |
| `DownloadUsers()` | GET/POST | `DownloadUsers` | HTTP endpoint — calls internal `DownloadUsers()` |

---

#### [UserController.cs](file:///d:/downloads/NIthra%20people/AuraClock%20Source/AuraClock/Controllers/UserController.cs)
**Route:** `users/`  
Handles user enrollment, listing, deletion, and cross-device copying.

| Method | HTTP | Route | What it does |
|--------|------|-------|--------------|
| `UpdateLog()` *(static)* | — | — | Writes to daily log file |
| `CopyUserV2()` *(private)* | — | — | Builds and queues DATA UPDATE commands to copy a user + templates to a target device |
| `DeleteUserss()` *(private)* | — | — | Queues DELETE USERINFO and DELETE FINGERTMP commands |
| `DeleteAllUsers()` *(private)* | — | — | Returns "Disabled by Admin" (intentionally locked) |
| `DeleteAllData()` *(private)* | — | — | Returns "Disabled by Admin" (intentionally locked) |
| `SaveUserDB()` | POST | `SaveUserDB` | Accepts JSON body, saves user to DB, then calls `CopyUserV2()` |
| `DeleteUserDB()` | GET/POST | `DeleteUserDB` | Deletes user from DB via `UserInfoAPI.DeleteUser()` |
| `ListUsersDB()` | GET/POST | `ListUsersDB` | Lists users from DB via `UserInfoAPI.ListUsers()` |
| `ListTemplatesDB()` | GET/POST | `ListTemplatesDB` | Lists biometric templates via `BioTemplateAPI.GetTemplatesFromDB()` |
| `CopyUser()` | GET/POST | `CopyUser` | Copies a user with all templates from source to target device |
| `DeleteUser()` | GET/POST | `DeleteUser` | Queues delete commands for a user on a device |
| `DeleteAllUsers()` | GET/POST | `DeleteAllUsers` | HTTP endpoint — returns "Disabled by Admin" |
| `DeleteAllData()` | GET/POST | `DeleteAllData` | HTTP endpoint — returns "Disabled by Admin" |

---

#### [RestrictedDeviceController.cs](file:///d:/downloads/NIthra%20people/AuraClock%20Source/AuraClock/Controllers/RestrictedDeviceController.cs)
**Route:** `api/RestrictedDevice`  
Manages the device block-list (devices whose attendance data is suppressed).

| Method | HTTP | Route | What it does |
|--------|------|-------|--------------|
| `GetDevices()` | GET | `api/RestrictedDevice` | Returns all devices in the Devices table |
| `GetDevice(int id)` | GET | `api/RestrictedDevice/{id}` | Returns a single device by ID |
| `PostDevice(Device device)` | POST | `api/RestrictedDevice` | Adds a new device to the block-list |
| `PutDevice(int id, Device device)` | PUT | `api/RestrictedDevice/{id}` | Updates a device entry |
| `DeleteDevice(int id)` | DELETE | `api/RestrictedDevice/{id}` | Removes a device from the block-list |

---

#### [ZKTPushController.cs](file:///d:/downloads/NIthra%20people/AuraClock%20Source/AuraClock/Controllers/ZKTPushController.cs)
> ⚠️ **Fully commented out** — this is the archived predecessor of `DeviceController.cs`.  
All methods are identical in signature to `DeviceController`; used for historical reference only.

---

### 🔵 Models

---

#### [DBFunctionsMySQL.cs](file:///d:/downloads/NIthra%20people/AuraClock%20Source/AuraClock/Models/DBFunctionsMySQL.cs)
**Class:** `DBFunctionsMySQL`  
The central data-access layer. All MySQL interactions go through here.

| Method | What it does |
|--------|--------------|
| `GetAllDevices()` | Returns all rows from `Devices` table via Dapper |
| `GetDeviceById(int id)` | Returns single device by ID |
| `AddDevice(Device device)` | Inserts a new device record |
| `UpdateDevice(Device device)` | Updates device serial by ID |
| `DeleteDevice(int id)` | Deletes device by ID |
| `UpdateLog(string text)` | Writes to dated log file |
| `GetDeviceActivityBySerial(string deviceSerial)` | Returns last heartbeat for a device serial |
| `Authenticate(string token)` | Validates token against `authentication` table |
| `UpdateDeviceActivity(string deviceSerial, string host, string deviceIP)` | Upserts heartbeat record in `deviceActivity` |
| `UpdateDeviceInfo(string deviceSerial, string deviceVersion, string deviceName)` | Upserts firmware version and device name |
| `UpdateDeviceProtocol(string deviceSerial, string pushVersion)` | Upserts push protocol version |
| `LoadPushVersions()` | Loads all device push versions into in-memory dictionary |
| `GetTimezone(string deviceSerial)` | Returns timezone offset (minutes) for a device |
| `SaveRecordToDB(List<AttRecord> records, string deviceSerial)` | Checks block-list, then POSTs records to AWS Lambda |
| `SaveUsersToDB(List<UserInfo> deviceUsers)` | Upserts users into `deviceUsers` table |
| `SaveTemplatesToDB(List<BioTemplate> deviceTemplates)` | Upserts finger/face templates into `biometrics` table |
| `SaveUserPicToDB(List<UserInfo> users)` | Updates user photo in `deviceUsers` table |
| `SaveCommand(string command, string deviceSerial, string User)` | Inserts a command into `commands` queue |
| `GetCommand(string deviceSerial)` | Fetches next pending (status=0) command for a device |
| `UpdateCommandStatus(int commandID)` | Marks a command as executed (status=1) |
| `ListDevices(string deviceSerial)` | Lists all devices from `deviceActivity` |
| `SendLogsToAPI()` | Reads unsynced logs from DB and sends to Swipebox API (legacy path) |
| `GetRecords()` | Reads unsynced records from `realtimelogs` (legacy path) |
| `UpdateRecordStatus(List<AttRecord> records)` | Marks records as synced in `realtimelogs` |
| `ExecuteRequest(string address, string Data, string Method)` | Generic HTTP POST/GET helper |
| `IgnoreBadCertificates()` | Disables SSL certificate validation |
| `AcceptAllCertifications(...)` | SSL bypass callback (always returns true) |

---

#### [UserInfo.cs](file:///d:/downloads/NIthra%20people/AuraClock%20Source/AuraClock/Models/UserInfo.cs)

**Classes:** `UserInfo` and `UserInfoAPI`

| Class | Method | What it does |
|-------|--------|--------------|
| `UserInfo` | `GetUserFromDB(string EmpID, string deviceSerial)` *(static)* | Fetches a user record from `deviceUsers` table |
| `UserInfoAPI` | `ListUsers(string userid, string deviceSerial)` *(static)* | Lists users matching ID and device filter |
| `UserInfoAPI` | `DeleteUser(string userid, string deviceSerial)` *(static)* | Deletes user from `deviceUsers` and `biometrics` |
| `UserInfoAPI` | `SaveUser(UserInfoAPI userInfo)` *(static)* | Upserts a user record into `deviceUsers` |

---

#### [BioTemplate.cs](file:///d:/downloads/NIthra%20people/AuraClock%20Source/AuraClock/Models/BioTemplate.cs)

**Classes:** `BioTemplate` and `BioTemplateAPI`

| Class | Method | What it does |
|-------|--------|--------------|
| `BioTemplate` | `GetTemplatesFromDB(string deviceSerial, string userIDStr)` *(static)* | Returns full templates (with binary data) for a user |
| `BioTemplateAPI` | `GetTemplatesFromDB(string userIDStr, string deviceSerial)` *(static)* | Returns template metadata only (no binary) for listing |

---

#### [License.cs](file:///d:/downloads/NIthra%20people/AuraClock%20Source/AuraClock/License.cs)

| Method | What it does |
|--------|--------------|
| `isLicenseValid()` *(static internal)* | Decrypts activation key; checks machine ID + date range |
| `GetEndDate()` *(static internal)* | Returns the license expiry date |
| `Decrypt(string cipherText)` *(static public)* | AES-256-CBC decryption using `RijndaelManaged` |

---

#### Data-only Model Files (no methods — properties only)

| File | Class | Key Fields |
|------|-------|-----------|
| [AttRecord.cs](file:///d:/downloads/NIthra%20people/AuraClock%20Source/AuraClock/Models/AttRecord.cs) | `AttRecord` | `user`, `verifyType`, `inoutMode`, `recordTime`, `deviceSerial` |
| [DeviceParameters.cs](file:///d:/downloads/NIthra%20people/AuraClock%20Source/AuraClock/Models/DeviceParameters.cs) | `DeviceParameters` | `ATTLOGStamp`, `OPERLOGStamp`, `USERINFOStamp`, `ATTPHOTOStamp`, plus 20+ command flag booleans |
| [DeviceActivity.cs](file:///d:/downloads/NIthra%20people/AuraClock%20Source/AuraClock/Models/DeviceActivity.cs) | `DeviceActivity` | `deviceSerial`, `lastActivity`, `deviceIP`, `host` |
| [DeviceCmd.cs](file:///d:/downloads/NIthra%20people/AuraClock%20Source/AuraClock/Models/DeviceCmd.cs) | `DeviceCmd` | `id`, `command`, `deviceSerial` |
| [InvalidDevice.cs](file:///d:/downloads/NIthra%20people/AuraClock%20Source/AuraClock/Models/InvalidDevice.cs) | `InvalidDevice` | Device block-list entry |

---
---

## 📁 2. Biometric (Original Bridge)
**Path:** `d:\downloads\NIthra people\Biometric\src\`  
**Type:** ASP.NET Core · EF Core scaffold (early version, no controllers)

---

#### [BiometricDbContext.cs](file:///d:/downloads/NIthra%20people/Biometric/src/BiometricBridge.Core/BiometricDbContext.cs)

| Member | What it does |
|--------|--------------|
| `BiometricDbContext(DbContextOptions options)` | Constructor — passes options to EF Core base |
| `DbSet<AttendanceLog> AttendanceLogs` | EF table for attendance records |
| `DbSet<DeviceUser> Users` | EF table for device users |
| `DbSet<Template> Templates` | EF table for biometric templates |
| `DbSet<DeviceCommand> DeviceCommands` | EF table for device commands |

#### [BiometricDbContextFactory.cs](file:///d:/downloads/NIthra people/Biometric/src/BiometricBridge.Core/BiometricDbContextFactory.cs)

| Method | What it does |
|--------|--------------|
| `CreateDbContext(string[] args)` | Design-time factory — creates DB context for migrations |

> This project is a **scaffold only** — no controller logic. All real logic lives in **AuraClock Source** and **BIOMETRIC_BRIDGE (UPDATED)**.

---
---

## 📁 3. BIOMETRIC_BRIDGE (UPDATED)
**Path:** `d:\downloads\NIthra people\BIOMETRIC_BRIDGE(UPDATED)\BIO\`  
**Type:** ASP.NET Core · EF Core + Pomelo MySQL · XML/JSON formatters · Swagger

---

### 🔵 Controllers

---

#### [CdataController.cs](file:///d:/downloads/NIthra%20people/BIOMETRIC_BRIDGE%28UPDATED%29/BIO/BiometricBridge.Api/Controllers/CdataController.cs)
**Route:** `POST iclock/cdata`

| Method | What it does |
|--------|--------------|
| `PostXmlRequest([FromBody] XmlRequest request)` | Routes device data by `request.Operation`: saves attendance (ATTLOG), users (USERINFO), finger templates (FPTEMPLATES), or face templates (FACETEMPLATES) to DB via EF Core |

---

#### [GetRequestController.cs](file:///d:/downloads/NIthra%20people/BIOMETRIC_BRIDGE%28UPDATED%29/BIO/BiometricBridge.Api/Controllers/GetRequestController.cs)
**Route:** `GET iclock/getrequest`

| Method | What it does |
|--------|--------------|
| `GetRequest([FromQuery] string SN)` | Finds the next unexecuted command for a device; marks it as `Executed=true` and returns it as XML |

---

#### [DeviceCmdController.cs](file:///d:/downloads/NIthra%20people/BIOMETRIC_BRIDGE%28UPDATED%29/BIO/BiometricBridge.Api/Controllers/DeviceCmdController.cs)
**Route:** `POST iclock/devicecmd`

| Method | What it does |
|--------|--------------|
| `Acknowledge([FromBody] DeviceCmdAck request)` | Marks a command as executed; stores the result returned by the device |

---

### 🔵 Core Entities (Data Models)

| File | Class | Key Properties |
|------|-------|---------------|
| [AttendanceLog.cs](file:///d:/downloads/NIthra%20people/BIOMETRIC_BRIDGE%28UPDATED%29/BIO/BiometricBridge.Core/Entities/AttendanceLog.cs) | `AttendanceLog` | `Id`, `DeviceID`, `PIN`, `AttTime`, `Verify`, `Status` |
| [DeviceUser.cs](file:///d:/downloads/NIthra%20people/BIOMETRIC_BRIDGE%28UPDATED%29/BIO/BiometricBridge.Core/Entities/DeviceUser.cs) | `DeviceUser` | `Id`, `PIN`, `Name`, `Privilege`, `Password`, `Card`, `Group`, `Timezone` |
| [Template.cs](file:///d:/downloads/NIthra%20people/BIOMETRIC_BRIDGE%28UPDATED%29/BIO/BiometricBridge.Core/Entities/Template.cs) | `Template` | `Id`, `DeviceID`, `PIN`, `Type`, `FingerFaceId`, `Size`, `Data` |
| [DeviceCommand.cs](file:///d:/downloads/NIthra%20people/BIOMETRIC_BRIDGE%28UPDATED%29/BIO/BiometricBridge.Core/Entities/DeviceCommand.cs) | `DeviceCommand` | `Id`, `CmdId`, `Cmd`, `SN`, `Result`, `PIN`, `Name`, `Password`, `Privilege`, `Group`, `Executed`, `CreatedAt` |
| [XmlRequest.cs](file:///d:/downloads/NIthra%20people/BIOMETRIC_BRIDGE%28UPDATED%29/BIO/BiometricBridge.Core/Entities/XmlRequest.cs) | `XmlRequest` | `Operation`, `DeviceID`, `AttTime`, `PIN`, `Verify`, `Status`, `Name`, `Password`, `Privilege`, `Card`, `Group`, `FingerId`, `FaceId`, `Size`, `Data` |
| [DeviceCmdAck.cs](file:///d:/downloads/NIthra%20people/BIOMETRIC_BRIDGE%28UPDATED%29/BIO/BiometricBridge.Core/Entities/DeviceCmdAck.cs) | `DeviceCmdAck` | `CmdID`, `Cmd`, `DeviceID`, `Result` |
| [XmlResponse.cs](file:///d:/downloads/NIthra%20people/BIOMETRIC_BRIDGE%28UPDATED%29/BIO/BiometricBridge.Core/Entities/XmlResponse.cs) | `XmlResponse` | `Result`, `Message` |

---

#### [BiometricDbContext.cs](file:///d:/downloads/NIthra%20people/BIOMETRIC_BRIDGE%28UPDATED%29/BIO/BiometricBridge.Core/BiometricDbContext.cs)

| Member | What it does |
|--------|--------------|
| `BiometricDbContext(DbContextOptions options)` | DI constructor |
| `DbSet<DeviceUser> Users` | EF table mapping |
| `DbSet<AttendanceLog> AttendanceLogs` | EF table mapping |
| `DbSet<Template> Templates` | EF table mapping |
| `DbSet<DeviceCommand> DeviceCommands` | EF table mapping |

---
---

## 📁 4. NetFrameworkZKTecoAttLogsDemo
**Path:** `d:\downloads\NIthra people\NetFrameworkZKTecoAttLogsDemo-master\`  
**Type:** .NET Framework · Windows Forms · ZKTeco Standalone SDK v6.3.1.37

---

### 🔵 Main Entry

#### [Main.cs](file:///d:/downloads/NIthra%20people/NetFrameworkZKTecoAttLogsDemo-master/Main.cs)
Root form — navigation shell with 6 menu panels.

| Method | What it does |
|--------|--------------|
| `Main()` *(constructor)* | Initialises form, reads SDK version |
| `PnlTop_MouseDown/Move/Up()` | Enables drag-to-move borderless window |
| `firstMenu1_MouseSelected()` | Shows Terminal panel → loads `TerminalForm` |
| `firstMenu2_MouseSelected()` | Shows User panel → loads `UserMngForm` |
| `firstMenu3_MouseSelected()` | Shows Personalize panel → loads `PersonalizeMngForm` |
| `firstMenu4_MouseSelected()` | Shows Data panel → loads `DataMngForm` |
| `firstMenu5_MouseSelected()` | Shows Access panel → loads `AccessMngForm` |
| `firstMenu6_MouseSelected()` | Shows Other panel → loads `OtherMngForm` |
| `PicSmall_MouseClick()` | Minimises window |
| `PicClose_MouseClick()` | Disconnects device; exits application |
| `PicHome_MouseClick()` | Returns to home view |
| `RealTimeEventListBox()` | Returns the real-time event log ListBox |
| `Main_Load()` | Sets up real-time log ListBox in SDK helper |
| `lbSysOutputInfo_DrawItem()` | Custom rendering (errors in red) |
| `ClearInfoMenuItem_Click()` | Clears system output log |
| `ClearInfoMenuItem1_Click()` | Clears real-time output log |

---

### 🔵 Form\TerminalForm.cs
Manages device connection (TCP, RS-232, USB).

| Method | What it does |
|--------|--------------|
| `getDeviceInfo()` | Reads device info (model, serial, firmware) |
| `getCapacityInfo()` | Reads device capacity (max users, templates) |
| `btnTCPConnect_Click()` | Connects via TCP/IP |
| `btnRSConnect_Click()` | Connects via RS-232 serial port |
| `btnUSBConnect_Click()` | Connects via USB |
| `btnGetSystemInfo_Click()` | Fetches system info from connected device |
| `btnGetDataInfo_Click()` | Fetches data counts from device |
| `txtPort_KeyPress()` | Restricts port field to numeric input |
| `txtCommKey1/2/3_KeyPress()` | Restricts comm-key fields |
| `txtDeviceID1/2_KeyPress()` | Restricts device ID fields |

---

### 🔵 Form\UserMngForm.cs
User enrollment, fingerprint, face, and card management.

| Method | What it does |
|--------|--------------|
| `btnDeleteEnrollData_Click()` | Deletes a user's enrollment data |
| `btnDelUserTmp_Click()` | Deletes a user's fingerprint templates |
| `btnSetUserInfo_Click()` | Pushes user info to device |
| `btnStartEnroll_Click()` | Starts fingerprint enrolment on device |
| `btnGetHIDEventCardNumAsStr_Click()` | Reads HID card number as string |
| `btnSetVD_Click()` | Sets virtual device settings |
| `btnGetVD_Click()` | Reads virtual device settings |
| `btGetUserVerifyStyle_Click()` | Gets user's verification method |
| `btSetUserVerifyStyl_Click()` | Sets user's verification method |
| `btnGetAllUserFPInfo_Click()` | Downloads all users' fingerprint data |
| `btnSetAllUserFPInfo_Click()` | Uploads all users' fingerprint data |
| `btnGetAllUserFaceInfo_Click()` | Downloads all users' face template data |
| `btnSetAllUserFaceInfo_Click()` | Uploads all users' face template data |
| `btnGetAllUserPhoto_Click()` | Downloads all user photos |
| `btnUploadAllUserPhoto_Click()` | Uploads all user photos |
| `btnUploadOneUserPhoto_Click()` | Uploads a single user photo |
| `btnDownloadOneUserPhoto_Click()` | Downloads a single user photo |
| `btnDeleteOneUserPhoto_Click()` | Deletes a single user photo |
| `tmUserID_Tick()` | Timer for auto-refreshing user ID field |
| `RefreshUserIDMenuItem_Click()` | Refreshes user ID list |
| Various `txtXxx_KeyPress()` | Input validation for text fields |

---

### 🔵 Form\DataMngForm.cs
Attendance log management and USB disk import/export.

| Method | What it does |
|--------|--------------|
| `btn_readAttLog_Click()` | Downloads attendance logs from device |
| `btn_delAttLog_Click()` | Clears attendance logs from device |
| `btn_readnewlog_Click()` | Downloads only new logs |
| `btn_deloldlog_Click()` | Deletes old logs |
| `btn_GetAllAttPhoto_Click()` | Downloads all attendance photos |
| `btn_GetAllPassPhoto_Click()` | Downloads pass photos |
| `btn_GetAllBadPhoto_Click()` | Downloads rejection photos |
| `btnClearAllAttPhoto_Click()` | Clears all attendance photos |
| `btn_GetOpLog_Click()` | Fetches operation logs |
| `btn_ClearOplog_Click()` | Clears operation logs |
| `btn_clearAdmin_Click()` | Clears admin rights on device |
| `btn_clearAllLogs_Click()` | Clears all logs |
| `btn_clearAllFp_Click()` | Clears all fingerprint templates |
| `btn_clearAllUser_Click()` | Clears all users |
| `btn_clearAllData_Click()` | Clears all data on device |
| `btn_importEmployee_Click()` | Imports employees from file |
| `ByteArrayToTemplate10()` *(private)* | Converts byte array to v10 template struct |
| `ByteArrayToTemplate()` *(private)* | Converts byte array to template struct |
| `IsUSBDisk(string driveInfo)` *(private)* | Checks if a drive is a USB disk |
| `LoadUDiskFile()` *(private)* | Loads data files from USB disk |
| `ImportPunchesFromFile()` *(private)* | Imports punch records from a file |
| `btn_importRecords_Click()` | Triggers record import from USB |
| `btn_ExportEmployee_Click()` | Exports employee data to file |
| `checkBox_timePeriod_CheckedChanged()` | Toggles date-range filter for log download |
| `checkBox_timePeriodPic_CheckedChanged()` | Toggles date-range filter for photo download |
| `btn_attphotopath_Click()` | Sets photo save path |
| `tabControlUDisk_SelectedIndexChanged()` | Handles USB disk tab switching |

---

### 🔵 Helper\SDKHelper.cs
**247 KB** — the comprehensive wrapper over ZKTeco's ZKEMKEEPER COM SDK.  
Covers every SDK function: real-time events, user enrollment, fingerprint/face operations, access control, time zones, SMS, and more. Used by all Form classes.

---

## Quick Reference: Method → File Mapping

| If you need to… | Look in… |
|-----------------|----------|
| Handle device PUSH data (attendance/users/templates) | `DeviceController.cs` → `cdataV2()`, `ProcessAttLogsV2()` |
| Forward attendance to AWS | `DBFunctionsMySQL.SaveRecordToDB()` |
| Queue a command to a device | `DBFunctionsMySQL.SaveCommand()` |
| Fetch/deliver queued commands | `DeviceController.GetRequest()` + `DBFunctionsMySQL.GetCommand()` |
| Enroll/copy users between devices | `UserController.CopyUser()` → `CopyUserV2()` |
| Manage the device block-list | `RestrictedDeviceController.cs` |
| Validate license | `License.isLicenseValid()` (currently bypassed) |
| Authenticate API tokens | `DBFunctionsMySQL.Authenticate()` (currently bypassed) |
| EF Core attendance storage (updated bridge) | `CdataController.PostXmlRequest()` |
| Connect to device directly via SDK | `TerminalForm.btnTCPConnect_Click()` |
| Download logs via SDK | `DataMngForm.btn_readAttLog_Click()` |
