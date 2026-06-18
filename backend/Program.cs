using Dapper;
using Serilog;
using backend.Hubs;
using backend.Data;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;
using System.Text;
using System.Text.Json.Serialization;

// ── Configure Serilog before anything else ─── (DB rev: Migration 32: Statutory Master)
Log.Logger = new LoggerConfiguration()
    .MinimumLevel.Information()
    .WriteTo.Console(
        restrictedToMinimumLevel: Serilog.Events.LogEventLevel.Information,
        outputTemplate: "[{Timestamp:HH:mm:ss} {Level:u3}] {Message:lj}{NewLine}{Exception}")
    .WriteTo.File(
        path: "Logs/app-.log",
        rollingInterval: RollingInterval.Day,          // new file each day: app-20260302.log
        retainedFileCountLimit: 30,                    // keep last 30 days
        outputTemplate: "{Timestamp:yyyy-MM-dd HH:mm:ss.fff} [{Level:u3}] {SourceContext} | {Message:lj}{NewLine}{Exception}")
    .Enrich.FromLogContext()
    .CreateLogger();

try
{
    Log.Information("=== ProDesX-HRM Backend Starting (Migrations Rev 5: Explicit Columns) ===");
 
    var builder = WebApplication.CreateBuilder(args);
    var securedConnection = builder.Configuration.GetValue<bool>("SecuredConnection");

    // ── Increase Kestrel's header size limit ──────────────────────────────────
    // Default is 32KB. JWT tokens with many org/role claims can exceed this,
    // causing HTTP 431 "Request Header Fields Too Large" errors.
    builder.WebHost.ConfigureKestrel(kestrel =>
    {
        kestrel.Limits.MaxRequestHeadersTotalSize = 131072; // 128 KB
    });

    // Replace default .NET logger with Serilo
    builder.Host.UseSerilog();

    // Add services to the container
    builder.Services.AddOpenApi();
    // ── HashId Opaque Identifiers ──
    var hashIdService = new backend.Services.HashIdService(builder.Configuration);
    builder.Services.AddSingleton<backend.Services.IHashIdService>(hashIdService);
    
    // Create converters once
    var intConverter = new backend.Services.HashIdJsonConverter(hashIdService);
    var intNullableConverter = new backend.Services.HashIdJsonConverterNullable(hashIdService);
    var listIntConverter = new backend.Services.HashIdJsonConverterList(hashIdService);

    builder.Services.AddControllers(options =>
    {
        // Clever Model Binder for decoding {id} in URLs automatically
        options.ModelBinderProviders.Insert(0, new backend.Services.HashIdModelBinderProvider());
    })
    .AddJsonOptions(options =>
    {
        options.JsonSerializerOptions.PropertyNameCaseInsensitive = true;
        options.JsonSerializerOptions.PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase;
        
        options.JsonSerializerOptions.TypeInfoResolver = new System.Text.Json.Serialization.Metadata.DefaultJsonTypeInfoResolver
        {
            Modifiers = { (jsonTypeInfo) => backend.Services.HashIdJsonConverter.ApplyHashIdConverters(jsonTypeInfo, intConverter, intNullableConverter, listIntConverter) }
        };
    });

    builder.Services.AddEndpointsApiExplorer();
    builder.Services.AddSwaggerGen();
    builder.Services.AddSignalR();
    
    // Register background tasks
    builder.Services.AddHostedService<backend.Services.ShiftScheduleBackgroundService>();
    builder.Services.AddScoped<backend.Services.ExportService>();

    // JWT Authentication Setup
    var jwtSettings = builder.Configuration.GetSection("Jwt");
    var jwtKey = jwtSettings["Key"] ?? throw new Exception("Critical Error: 'Jwt:Key' is missing in appsettings.json");
    var key = Encoding.ASCII.GetBytes(jwtKey);

    builder.Services.AddAuthentication(options =>
    {
        options.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
        options.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
    })
    .AddJwtBearer(options =>
    {
        options.RequireHttpsMetadata = securedConnection;
        options.SaveToken = true;
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(key),
            ValidateIssuer = true,
            ValidIssuer = jwtSettings["Issuer"] ?? throw new Exception("'Jwt:Issuer' is missing in appsettings.json"),
            ValidateAudience = true,
            ValidAudience = jwtSettings["Audience"] ?? throw new Exception("'Jwt:Audience' is missing in appsettings.json"),
            ValidateLifetime = true,
            ClockSkew = TimeSpan.Zero
        };
    });

    builder.Services.AddAuthorization();

    // Enable snake_case to PascalCase mapping for Dapper
    DefaultTypeMap.MatchNamesWithUnderscores = true;

    // Add CORS
    builder.Services.AddCors(options =>
    {
        options.AddPolicy("AllowAll",
            policy =>
            {
                policy.SetIsOriginAllowed(origin => 
                {
                    var host = new Uri(origin).Host;
                    return host == "localhost" || 
                           host == "127.0.0.1" || 
                           host == "https://workdesx.com"||
                           host == "workdesx.com"||
                           host.StartsWith("192.168.") || 
                           host.StartsWith("10.") || 
                           host.StartsWith("172.");
                })
                      .AllowAnyMethod()
                      .AllowAnyHeader()
                      .AllowCredentials();
            });
    });

    // Register DataBaseConnection
    var connectionString = builder.Configuration.GetConnectionString("DefaultConnection") ?? throw new Exception("Critical Error: 'ConnectionStrings:DefaultConnection' is missing in appsettings.json");
    builder.Services.AddSingleton(new DataBaseConnection(connectionString));

    var app = builder.Build();

    // Auto-Initialize Database
    var schemaPath     = Path.Combine(app.Environment.ContentRootPath, "../DBModules/schema.sql");
    var migrationsPath = Path.Combine(app.Environment.ContentRootPath, "../DBModules/migrations.sql");
    var seedFieldsPath = Path.Combine(app.Environment.ContentRootPath, "../DBModules/seed_fields.sql");
    var employeesLookupPath = Path.Combine(app.Environment.ContentRootPath, "../DBModules/Employees_Lookup.sql");
    var leaveTypesPath = Path.Combine(app.Environment.ContentRootPath, "../DBModules/LeaveTypes.sql");
    var attendancePath = Path.Combine(app.Environment.ContentRootPath, "../DBModules/Attendence.sql");
    var orgOtPath      = Path.Combine(app.Environment.ContentRootPath, "../DBModules/OrgOT.sql");
    var professionalTaxPath = Path.Combine(app.Environment.ContentRootPath, "../DBModules/ProfessionalTax.sql");
    var allowancesPath = Path.Combine(app.Environment.ContentRootPath, "../DBModules/Allowances.sql");
    var deductionPath  = Path.Combine(app.Environment.ContentRootPath, "../DBModules/Deduction.sql");
    
    var salaryYearPath  = Path.Combine(app.Environment.ContentRootPath, "../DBModules/SalaryYear.sql");
    var salarySettingsPath = Path.Combine(app.Environment.ContentRootPath, "../DBModules/SalarySettings.sql");
    var salaryPerEmployeePath = Path.Combine(app.Environment.ContentRootPath, "../DBModules/SalaryPerEmployee.sql");
    var weekendPolicyPath     = Path.Combine(app.Environment.ContentRootPath, "../DBModules/WeekendConfig.sql");
    var attendanceImportPath = Path.Combine(app.Environment.ContentRootPath, "../DBModules/EsslAttendanceImport.sql");
    var form16Path            = Path.Combine(app.Environment.ContentRootPath, "../DBModules/Form16.sql");
    var biometricIntegrationPath = Path.Combine(app.Environment.ContentRootPath, "../DBModules/BiometricIntegration.sql");
    var employeePath = Path.Combine(app.Environment.ContentRootPath, "../DBModules/Employee.sql");
    var leaveManagementPath = Path.Combine(app.Environment.ContentRootPath, "../DBModules/LeaveManagement.sql");
    var shiftsPath = Path.Combine(app.Environment.ContentRootPath, "../DBModules/Shifts.sql");
    var adminEmail    = app.Configuration["InitialAdmin:Email"]    ?? throw new Exception("'InitialAdmin:Email' is missing");
    var adminPassword = app.Configuration["InitialAdmin:Password"] ?? throw new Exception("'InitialAdmin:Password' is missing");
    
    DbInitializer.Initialize(connectionString, schemaPath, migrationsPath, seedFieldsPath, employeesLookupPath, leaveTypesPath, attendancePath, orgOtPath, professionalTaxPath, allowancesPath, deductionPath, salaryYearPath, salarySettingsPath, salaryPerEmployeePath, weekendPolicyPath, attendanceImportPath, form16Path, biometricIntegrationPath, employeePath, leaveManagementPath, shiftsPath, adminEmail, adminPassword);

    var backendUrl = securedConnection
        ? (app.Configuration["BackendSecureUrl"] ?? app.Configuration["BackendUrl"])
        : app.Configuration["BackendUrl"];

    if (string.IsNullOrWhiteSpace(backendUrl))
    {
        throw new Exception("Critical Error: backend URL is missing in appsettings.json (expected 'BackendUrl' and optional 'BackendSecureUrl').");
    }

    app.Urls.Add(backendUrl);

    // Serve uploaded files (e.g. employee profile photos) from wwwroot/
    app.UseStaticFiles();

    // Configure the HTTP request pipeline
    app.UseCors("AllowAll");
    app.UseSwagger();
    app.UseSwaggerUI();
    if (securedConnection)
    {
        app.UseHttpsRedirection();
    }
    app.UseAuthentication();
    app.UseAuthorization();

    // Log every HTTP request automatically
    app.UseSerilogRequestLogging(opts =>
    {
        opts.MessageTemplate = "HTTP {RequestMethod} {RequestPath} → {StatusCode} ({Elapsed:0.0}ms)";
    });

    app.MapControllers();
    app.MapHub<LeadsHub>("/hubs/leads");
    app.MapHub<DealsHub>("/dealsHub");
    app.MapHub<UserManagementHub>("/hubs/userManagement");
    app.MapHub<DesignationHub>("/hubs/designations");
    app.MapHub<EmployeesHub>("/hubs/employees");
    app.MapHub<AttendanceHub>("/hubs/attendance");
    app.MapHub<DepartmentHub>("/hubs/departments");
    app.MapHub<MustorRollHub>("/hubs/mustorroll");
    app.MapHub<DangerousOccurrencesHub>("/hubs/dangerousoccurrences");
    app.MapHub<HolidaysHub>("/hubs/holidays");
    app.MapHub<OrganizationActHub>("/hubs/organizationAct");
    app.MapHub<EmpOTHub>("/hubs/empot");
    app.MapHub<ProfessionalTaxHub>("/hubs/professionaltax");
    app.MapHub<AllowancesHub>("/hubs/allowances");
    app.MapHub<StaffAllowanceHub>("/hubs/staffallowances");
    app.MapHub<DeductionsHub>("/hubs/deductions");
    app.MapHub<StaffDeductionHub>("/hubs/staffdeductions");
    app.MapHub<SalaryYearHub>("/hubs/salaryyears");
    app.MapHub<SalarySettingsHub>("/hubs/salarysettings");
    app.MapHub<StaffSalaryHub>("/hubs/staffsalary");
    app.MapHub<EsslAttendanceImportHub>("/hubs/essl-attendance");
    Log.Information("=== Backend running at {Url} (SecuredConnection: {SecuredConnection}) ===", backendUrl, securedConnection);

    app.Run();
}
catch (Exception ex)
{
    Log.Fatal(ex, "Backend terminated unexpectedly");
}
finally
{
    Log.CloseAndFlush(); // ensure all logs are written before process exits - reload trigger
}
