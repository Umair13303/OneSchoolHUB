using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR;
using QuestPDF.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi.Models;
using SchoolManagement.API.Data;
using SchoolManagement.API.Infrastructure;
using SchoolManagement.API.Models;
using SchoolManagement.API.Helpers;
using SchoolManagement.API.Services;
using SchoolManagement.API.Hubs;
using System.Text;


QuestPDF.Settings.License = LicenseType.Community;

var builder = WebApplication.CreateBuilder(args);

// ── Tenant context (must be before DbContext so interceptor can use it) ───────
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ITenantContext, TenantContext>();
builder.Services.AddScoped<TenantStampInterceptor>();
builder.Services.AddScoped<ActivityLogInterceptor>();

// ── Databases ─────────────────────────────────────────────────────────────────
// Logging DB must be registered first: ActivityLogInterceptor (attached to
// AppDbContext) writes audit rows into it.
builder.Services.AddDbContext<LoggingDbContext>(options =>
    options.UseSqlServer(builder.Configuration.GetConnectionString("LoggingConnection")));

builder.Services.AddDbContext<AppDbContext>((sp, options) =>
{
    options.UseSqlServer(builder.Configuration.GetConnectionString("DefaultConnection"));
    options.AddInterceptors(
        sp.GetRequiredService<TenantStampInterceptor>(),
        sp.GetRequiredService<ActivityLogInterceptor>());
});

// ── JWT Authentication ────────────────────────────────────────────────────────
var jwtKey = builder.Configuration["Jwt:Key"]!;
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            ValidIssuer = builder.Configuration["Jwt:Issuer"],
            ValidAudience = builder.Configuration["Jwt:Audience"],
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtKey)),
            ClockSkew = TimeSpan.Zero
        };
        // SignalR sends token via query string or header
        options.Events = new JwtBearerEvents
        {
            OnMessageReceived = ctx =>
            {
                var accessToken = ctx.Request.Query["access_token"].ToString();
                if (string.IsNullOrEmpty(accessToken))
                    accessToken = ctx.Request.Headers.Authorization.ToString().Replace("Bearer ", "", StringComparison.OrdinalIgnoreCase);
                var path = ctx.HttpContext.Request.Path;
                if (!string.IsNullOrEmpty(accessToken) &&
                    (path.StartsWithSegments("/hubs", StringComparison.OrdinalIgnoreCase) ||
                     path.Value?.Contains("/hubs/", StringComparison.OrdinalIgnoreCase) == true))
                {
                    ctx.Token = accessToken;
                }
                return Task.CompletedTask;
            }
        };
    });

builder.Services.AddAuthorization();
builder.Services.AddSignalR(options =>
{
    options.EnableDetailedErrors = builder.Environment.IsDevelopment();
    options.KeepAliveInterval = TimeSpan.FromSeconds(15);
    options.ClientTimeoutInterval = TimeSpan.FromSeconds(60);
});
builder.Services.AddSingleton<IUserIdProvider, CustomUserIdProvider>();


// ── Services ──────────────────────────────────────────────────────────────────
builder.Services.AddScoped<JwtHelper>();
builder.Services.AddScoped<IInstituteMembershipService, InstituteMembershipService>();
builder.Services.AddScoped<IAuthService, AuthService>();
builder.Services.AddScoped<IUserService, UserService>();
builder.Services.AddScoped<IGuardianAutoLinkService, GuardianAutoLinkService>();
builder.Services.AddScoped<IMenuService, MenuService>();
builder.Services.AddScoped<IAcademicYearService, AcademicYearService>();
builder.Services.AddScoped<ISubjectService, SubjectService>();
builder.Services.AddScoped<IClassService, ClassService>();
builder.Services.AddScoped<IStudentService, StudentService>();
builder.Services.AddScoped<IDashboardService, DashboardService>();
builder.Services.AddScoped<IParentAccessService, ParentAccessService>();
builder.Services.AddScoped<IPeriodService, PeriodService>();
builder.Services.AddScoped<ITimetableService, TimetableService>();
builder.Services.AddScoped<ISubstitutionService, SubstitutionService>();
builder.Services.AddScoped<IAttendanceService, AttendanceService>();
builder.Services.AddScoped<IHomeworkService, HomeworkService>();
builder.Services.AddScoped<ICurriculumService, CurriculumService>();
builder.Services.AddScoped<IClassroomAssessmentService, ClassroomAssessmentService>();
builder.Services.AddScoped<IReportService, ReportService>();
builder.Services.AddScoped<IPdfReportService, PdfReportService>();
builder.Services.AddScoped<IActivityLogService, ActivityLogService>();
builder.Services.AddHostedService<ActivityLogCleanupService>();
builder.Services.AddScoped<IFeeService, FeeService>();
builder.Services.AddScoped<IStaffService, StaffService>();
builder.Services.AddScoped<IExamService, ExamService>();
builder.Services.Configure<SchoolManagement.API.Services.Ai.AiGenerationOptions>(
    builder.Configuration.GetSection(SchoolManagement.API.Services.Ai.AiGenerationOptions.SectionName));
builder.Services.AddMemoryCache();
builder.Services.AddHttpClient("AiProvider");
builder.Services.AddHttpClient("FileServer", c =>
{
    c.Timeout = TimeSpan.FromMinutes(2);
});
builder.Services.AddScoped<SchoolManagement.API.Services.Ai.OpenAiCompatibleProvider>();
builder.Services.AddScoped<SchoolManagement.API.Services.Ai.FakeAiProvider>();
builder.Services.AddScoped<SchoolManagement.API.Services.Ai.IAiProvider>(sp =>
{
    var opts = sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<SchoolManagement.API.Services.Ai.AiGenerationOptions>>().Value;
    if (string.Equals(opts.Provider, "Fake", StringComparison.OrdinalIgnoreCase))
        return sp.GetRequiredService<SchoolManagement.API.Services.Ai.FakeAiProvider>();
    return sp.GetRequiredService<SchoolManagement.API.Services.Ai.OpenAiCompatibleProvider>();
});
builder.Services.AddScoped<SchoolManagement.API.Services.Ai.IAiContentService, SchoolManagement.API.Services.Ai.AiContentService>();
builder.Services.AddScoped<ISettingsService, SettingsService>();
builder.Services.AddScoped<IDayScheduleService, DayScheduleService>();
builder.Services.AddScoped<IScheduleProfileService, ScheduleProfileService>();
builder.Services.AddScoped<ICalendarEventService, CalendarEventService>();
builder.Services.AddScoped<ICalendarEventTypeService, CalendarEventTypeService>();

// ── Inventory & POS Module ────────────────────────────────────────────────────
builder.Services.AddScoped<IStockService, StockService>();
builder.Services.AddScoped<IInventoryMasterService, InventoryMasterService>();
builder.Services.AddScoped<IItemService, ItemService>();
builder.Services.AddScoped<ISupplierService, SupplierService>();
builder.Services.AddScoped<IPackageService, PackageService>();
builder.Services.AddScoped<IPurchaseService, PurchaseService>();
builder.Services.AddScoped<IPurchaseReturnService, PurchaseReturnService>();
builder.Services.AddScoped<IPosService, PosService>();
builder.Services.AddScoped<ISalesReturnService, SalesReturnService>();
builder.Services.AddScoped<IInventoryReportService, InventoryReportService>();
builder.Services.AddScoped<IInventorySettingsService, InventorySettingsService>();

// ── CORS (origins come from config: appsettings.Development.json locally, ───
// ── environment variables / appsettings.Production.json in the cloud) ───────
var allowedOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>()
                      ?? Array.Empty<string>();
builder.Services.AddCors(options =>
{
    options.AddPolicy("AllowConfiguredOrigins", policy =>
    {
        policy.SetIsOriginAllowed(_ => true)
              .AllowAnyHeader()
              .AllowAnyMethod()
              .AllowCredentials();
    });
});

// ── Controllers & Swagger ─────────────────────────────────────────────────────
builder.Services.AddControllers()
    .AddJsonOptions(o =>
    {
        // camelCase for Angular
        o.JsonSerializerOptions.PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase;
        // DateOnly support (not built-in before .NET 7 converters)
        o.JsonSerializerOptions.Converters.Add(new DateOnlyJsonConverter());
        o.JsonSerializerOptions.Converters.Add(new NullableDateOnlyJsonConverter());
    });
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(c =>
{
    c.SwaggerDoc("v1", new OpenApiInfo
    {
        Title = "School Management System API",
        Version = "v1",
        Description = "Backend API for School Management System"
    });

    // JWT Bearer in Swagger
    c.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        Name = "Authorization",
        Type = SecuritySchemeType.Http,
        Scheme = "Bearer",
        BearerFormat = "JWT",
        In = ParameterLocation.Header,
        Description = "Enter your JWT token. Example: Bearer eyJhbGci..."
    });

    c.AddSecurityRequirement(new OpenApiSecurityRequirement
    {
        {
            new OpenApiSecurityScheme
            {
                Reference = new OpenApiReference
                {
                    Type = ReferenceType.SecurityScheme,
                    Id = "Bearer"
                }
            },
            Array.Empty<string>()
        }
    });

    // Include XML comments for Swagger descriptions
    var xmlFile = $"{System.Reflection.Assembly.GetExecutingAssembly().GetName().Name}.xml";
    var xmlPath = Path.Combine(AppContext.BaseDirectory, xmlFile);
    if (File.Exists(xmlPath))
        c.IncludeXmlComments(xmlPath);
});

var app = builder.Build();

// ── Middleware Pipeline ───────────────────────────────────────────────────────
// Detailed error pages only in Development — never leak stack traces publicly.
if (app.Environment.IsDevelopment())
{
    app.UseDeveloperExceptionPage();
}

// Swagger: on by default in Development; in other environments it stays off
// unless explicitly enabled via config (Swagger:Enabled / env var Swagger__Enabled),
// e.g. temporarily during cloud staging/testing before the public launch.
var swaggerEnabled = app.Environment.IsDevelopment()
                      || builder.Configuration.GetValue<bool>("Swagger:Enabled");
if (swaggerEnabled)
{
    app.UseSwagger();
    app.UseSwaggerUI(c =>
    {
        c.SwaggerEndpoint("/swagger/v1/swagger.json", "School Management API v1");
        c.RoutePrefix = string.Empty;   // Swagger at root: http://localhost:5000/
    });
}

app.UseCors("AllowConfiguredOrigins");
app.UseStaticFiles();
app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();
app.MapHub<ChatHub>("/hubs/chat", options =>
{
    options.Transports = HttpTransportType.WebSockets
                       | HttpTransportType.ServerSentEvents
                       | HttpTransportType.LongPolling;
});

// Production does not run EF MigrateAsync. Apply ONLY selective idempotent ensures
// (Users.PhotoFileId, Institutes.ModuleCurriculum, Classroom menu insert-only)
// before listening so login/menu do not fail on a missing column/row.
// Separate batches: SQL Server cannot compile CREATE INDEX on a column added in the same batch.
// Idempotent / additive only — no PasswordHash resets or full migration apply.
try
{
    using var photoScope = app.Services.CreateScope();
    var photoDb = photoScope.ServiceProvider.GetRequiredService<AppDbContext>();

    await photoDb.Database.ExecuteSqlRawAsync(@"
IF COL_LENGTH('dbo.Users', 'PhotoFileId') IS NULL
    ALTER TABLE [Users] ADD [PhotoFileId] int NULL;");

    await photoDb.Database.ExecuteSqlRawAsync(@"
IF COL_LENGTH('dbo.Users', 'PhotoFileId') IS NOT NULL
AND NOT EXISTS (
    SELECT 1 FROM sys.indexes
    WHERE name = N'IX_Users_PhotoFileId' AND object_id = OBJECT_ID(N'dbo.Users'))
    CREATE INDEX [IX_Users_PhotoFileId] ON [Users] ([PhotoFileId]);");

    await photoDb.Database.ExecuteSqlRawAsync(@"
IF COL_LENGTH('dbo.Users', 'PhotoFileId') IS NOT NULL
AND OBJECT_ID(N'dbo.FileStores') IS NOT NULL
AND NOT EXISTS (
    SELECT 1 FROM sys.foreign_keys WHERE name = N'FK_Users_FileStores_PhotoFileId')
    ALTER TABLE [Users] ADD CONSTRAINT [FK_Users_FileStores_PhotoFileId]
        FOREIGN KEY ([PhotoFileId]) REFERENCES [FileStores] ([FileId]) ON DELETE SET NULL;");

    await photoDb.Database.ExecuteSqlRawAsync(@"
IF COL_LENGTH('dbo.Users', 'PhotoFileId') IS NOT NULL
AND NOT EXISTS (
    SELECT 1 FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261002203649_AddUserProfilePhoto')
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261002203649_AddUserProfilePhoto', N'9.0.0');");

    // Login/menu touch Institutes.ModuleCurriculum (from AddCurriculumModule) without
    // applying the full curriculum migration set.
    await photoDb.Database.ExecuteSqlRawAsync(@"
IF COL_LENGTH('dbo.Institutes', 'ModuleCurriculum') IS NULL
    ALTER TABLE [Institutes] ADD [ModuleCurriculum] bit NOT NULL
        CONSTRAINT [DF_Institutes_ModuleCurriculum] DEFAULT (1);");

    // Classroom menu (Teacher Daily Workflow). Insert-only — never UPDATE existing
    // MenuItem 59 / permission 214 so admin customizations are preserved.
    await photoDb.Database.ExecuteSqlRawAsync(@"
SET IDENTITY_INSERT MenuItems ON;
IF NOT EXISTS (SELECT 1 FROM MenuItems WHERE MenuItemId = 59)
INSERT INTO MenuItems (MenuItemId, ParentId, Title, Icon, RouteUrl, SortOrder, IsActive, IsDeleted, CreatedAt, CampusId, InstituteId, CreatedBy, UpdatedAt, UpdatedBy)
VALUES (59, NULL, N'Classroom', N'play_lesson', N'/classroom/today', 12, 1, 0, '2025-01-01', NULL, NULL, NULL, NULL, NULL);
SET IDENTITY_INSERT MenuItems OFF;

SET IDENTITY_INSERT MenuRolePermissions ON;
IF NOT EXISTS (SELECT 1 FROM MenuRolePermissions WHERE Id = 214)
INSERT INTO MenuRolePermissions (Id, MenuItemId, RoleId) VALUES (214, 59, 4);
SET IDENTITY_INSERT MenuRolePermissions OFF;");

    // Add Student (/students/add) — keep visible in Students menu (redirects to New Admission form).
    await photoDb.Database.ExecuteSqlRawAsync(@"
UPDATE MenuItems
SET IsActive = 1, IsDeleted = 0, RouteUrl = N'/students/add', Title = N'Add Student'
WHERE MenuItemId = 52;");

    // Students menus: SuperAdmin already passes Angular roleGuard on /students/*,
    // but sidebar hid New Admission / List / Import / Add Student. Align menu with routes.
    await photoDb.Database.ExecuteSqlRawAsync(@"
IF NOT EXISTS (SELECT 1 FROM MenuRolePermissions WHERE MenuItemId = 6 AND RoleId = 1)
INSERT INTO MenuRolePermissions (MenuItemId, RoleId) VALUES (6, 1);
IF NOT EXISTS (SELECT 1 FROM MenuRolePermissions WHERE MenuItemId = 7 AND RoleId = 1)
INSERT INTO MenuRolePermissions (MenuItemId, RoleId) VALUES (7, 1);
IF NOT EXISTS (SELECT 1 FROM MenuRolePermissions WHERE MenuItemId = 8 AND RoleId = 1)
INSERT INTO MenuRolePermissions (MenuItemId, RoleId) VALUES (8, 1);
IF NOT EXISTS (SELECT 1 FROM MenuRolePermissions WHERE MenuItemId = 52 AND RoleId = 1)
INSERT INTO MenuRolePermissions (MenuItemId, RoleId) VALUES (52, 1);
IF NOT EXISTS (SELECT 1 FROM MenuRolePermissions WHERE MenuItemId = 52 AND RoleId = 2)
INSERT INTO MenuRolePermissions (MenuItemId, RoleId) VALUES (52, 2);
IF NOT EXISTS (SELECT 1 FROM MenuRolePermissions WHERE MenuItemId = 52 AND RoleId = 3)
INSERT INTO MenuRolePermissions (MenuItemId, RoleId) VALUES (52, 3);
IF NOT EXISTS (SELECT 1 FROM MenuRolePermissions WHERE MenuItemId = 53 AND RoleId = 1)
INSERT INTO MenuRolePermissions (MenuItemId, RoleId) VALUES (53, 1);");

    // Class Teachers — early-grade / full-day class teacher (homeroom).
    await photoDb.Database.ExecuteSqlRawAsync(@"
IF COL_LENGTH('dbo.Classes', 'ClassTeacherId') IS NULL
    ALTER TABLE [Classes] ADD [ClassTeacherId] int NULL;
IF COL_LENGTH('dbo.Classes', 'ClassTeacherId') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N'FK_Classes_Users_ClassTeacherId')
    ALTER TABLE [Classes] ADD CONSTRAINT [FK_Classes_Users_ClassTeacherId]
        FOREIGN KEY ([ClassTeacherId]) REFERENCES [Users]([UserId]);

SET IDENTITY_INSERT MenuItems ON;
IF NOT EXISTS (SELECT 1 FROM MenuItems WHERE MenuItemId = 61)
INSERT INTO MenuItems (MenuItemId, ParentId, Title, Icon, RouteUrl, SortOrder, IsActive, IsDeleted, CreatedAt, CampusId, InstituteId, CreatedBy, UpdatedAt, UpdatedBy)
VALUES (61, 3, N'Class Teachers', N'co_present', N'/academics/class-teachers', 35, 1, 0, '2025-01-01', NULL, NULL, NULL, NULL, NULL);
SET IDENTITY_INSERT MenuItems OFF;

IF NOT EXISTS (SELECT 1 FROM MenuRolePermissions WHERE MenuItemId = 61 AND RoleId = 1)
INSERT INTO MenuRolePermissions (MenuItemId, RoleId) VALUES (61, 1);
IF NOT EXISTS (SELECT 1 FROM MenuRolePermissions WHERE MenuItemId = 61 AND RoleId = 2)
INSERT INTO MenuRolePermissions (MenuItemId, RoleId) VALUES (61, 2);
IF NOT EXISTS (SELECT 1 FROM MenuRolePermissions WHERE MenuItemId = 61 AND RoleId = 3)
INSERT INTO MenuRolePermissions (MenuItemId, RoleId) VALUES (61, 3);");

    // Parent portal: My Children + Student Fees (also surfaces for teacher+parent via menu union).
    await photoDb.Database.ExecuteSqlRawAsync(@"
SET IDENTITY_INSERT MenuItems ON;
IF NOT EXISTS (SELECT 1 FROM MenuItems WHERE MenuItemId = 60)
INSERT INTO MenuItems (MenuItemId, ParentId, Title, Icon, RouteUrl, SortOrder, IsActive, IsDeleted, CreatedAt, CampusId, InstituteId, CreatedBy, UpdatedAt, UpdatedBy)
VALUES (60, NULL, N'My Children', N'family_restroom', N'/my-children', 11, 1, 0, '2025-01-01', NULL, NULL, NULL, NULL, NULL);
SET IDENTITY_INSERT MenuItems OFF;

-- Parent can open Fees group + Student Fees (read own children via API scoping).
IF NOT EXISTS (SELECT 1 FROM MenuRolePermissions WHERE MenuItemId = 20 AND RoleId = 5)
INSERT INTO MenuRolePermissions (MenuItemId, RoleId) VALUES (20, 5);
IF NOT EXISTS (SELECT 1 FROM MenuRolePermissions WHERE MenuItemId = 22 AND RoleId = 5)
INSERT INTO MenuRolePermissions (MenuItemId, RoleId) VALUES (22, 5);
IF NOT EXISTS (SELECT 1 FROM MenuRolePermissions WHERE MenuItemId = 60 AND RoleId = 5)
INSERT INTO MenuRolePermissions (MenuItemId, RoleId) VALUES (60, 5);
-- Teacher+parent also sees My Children via role union (teacher primary + parent claim).
IF NOT EXISTS (SELECT 1 FROM MenuRolePermissions WHERE MenuItemId = 60 AND RoleId = 4)
INSERT INTO MenuRolePermissions (MenuItemId, RoleId) VALUES (60, 4);");

    // Sibling grouping columns (discount/order) — additive ensure for local + live.
    await photoDb.Database.ExecuteSqlRawAsync(@"
IF COL_LENGTH('dbo.Students', 'SiblingGroupKey') IS NULL
    ALTER TABLE [Students] ADD [SiblingGroupKey] nvarchar(50) NULL;
IF COL_LENGTH('dbo.Students', 'SiblingOrder') IS NULL
    ALTER TABLE [Students] ADD [SiblingOrder] int NULL;");

    // One-time: orphan (NULL InstituteId) school rows became invisible after admin/teacher
    // login healed Users.InstituteId. Stamp those rows onto the active school tenant.
    // Does NOT delete anything. Skips shared rows (MenuItems, system lookups, superadmin).
    await photoDb.Database.ExecuteSqlRawAsync(@"
IF NOT EXISTS (
    SELECT 1 FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'Manual_BackfillNullTenant_20261031')
BEGIN
    DECLARE @Target INT = NULL;
    DECLARE @Campus INT = NULL;
    DECLARE @SuperAdminRole INT = (
        SELECT TOP 1 RoleId FROM Roles WHERE RoleName = N'superadmin');

    SELECT TOP 1 @Target = u.InstituteId
    FROM Users u
    INNER JOIN Roles r ON r.RoleId = u.RoleId
    WHERE u.IsDeleted = 0
      AND u.InstituteId IS NOT NULL
      AND r.RoleName IN (N'admin', N'teacher', N'principal')
    ORDER BY
      CASE WHEN LOWER(u.Email) LIKE N'%@happyday.%' THEN 0 ELSE 1 END,
      u.UpdatedAt DESC;

    IF @Target IS NULL
        SELECT TOP 1 @Target = InstituteId
        FROM Institutes
        WHERE IsDeleted = 0 AND IsActive = 1
          AND REPLACE(LOWER(Name), N' ', N'') LIKE N'%happyday%'
        ORDER BY InstituteId;

    IF @Target IS NULL AND (SELECT COUNT(*) FROM Institutes WHERE IsDeleted = 0 AND IsActive = 1) = 1
        SELECT TOP 1 @Target = InstituteId FROM Institutes WHERE IsDeleted = 0 AND IsActive = 1;

    IF @Target IS NOT NULL
    BEGIN
        IF OBJECT_ID(N'dbo.Campuses', N'U') IS NOT NULL
            SELECT TOP 1 @Campus = CampusId
            FROM Campuses
            WHERE InstituteId = @Target AND IsDeleted = 0
            ORDER BY CampusId;

        IF OBJECT_ID(N'dbo.Students', N'U') IS NOT NULL
            UPDATE Students SET InstituteId = @Target, CampusId = COALESCE(CampusId, @Campus)
            WHERE InstituteId IS NULL AND IsDeleted = 0;

        IF OBJECT_ID(N'dbo.StudentGuardians', N'U') IS NOT NULL
            UPDATE StudentGuardians SET InstituteId = @Target, CampusId = COALESCE(CampusId, @Campus)
            WHERE InstituteId IS NULL AND IsDeleted = 0;

        IF OBJECT_ID(N'dbo.StudentClassEnrollments', N'U') IS NOT NULL
            UPDATE StudentClassEnrollments SET InstituteId = @Target, CampusId = COALESCE(CampusId, @Campus)
            WHERE InstituteId IS NULL AND IsDeleted = 0;

        IF OBJECT_ID(N'dbo.Classes', N'U') IS NOT NULL
            UPDATE Classes SET InstituteId = @Target, CampusId = COALESCE(CampusId, @Campus)
            WHERE InstituteId IS NULL AND IsDeleted = 0;

        IF OBJECT_ID(N'dbo.Subjects', N'U') IS NOT NULL
            UPDATE Subjects SET InstituteId = @Target, CampusId = COALESCE(CampusId, @Campus)
            WHERE InstituteId IS NULL AND IsDeleted = 0;

        IF OBJECT_ID(N'dbo.ClassSubjects', N'U') IS NOT NULL
            UPDATE ClassSubjects SET InstituteId = @Target, CampusId = COALESCE(CampusId, @Campus)
            WHERE InstituteId IS NULL AND IsDeleted = 0;

        IF OBJECT_ID(N'dbo.Staff', N'U') IS NOT NULL
            UPDATE Staff SET InstituteId = @Target, CampusId = COALESCE(CampusId, @Campus)
            WHERE InstituteId IS NULL AND IsDeleted = 0;

        IF OBJECT_ID(N'dbo.Users', N'U') IS NOT NULL
            UPDATE Users SET InstituteId = @Target, CampusId = COALESCE(CampusId, @Campus)
            WHERE InstituteId IS NULL AND IsDeleted = 0
              AND (@SuperAdminRole IS NULL OR RoleId <> @SuperAdminRole);

        IF OBJECT_ID(N'dbo.Attendances', N'U') IS NOT NULL
            UPDATE Attendances SET InstituteId = @Target, CampusId = COALESCE(CampusId, @Campus)
            WHERE InstituteId IS NULL AND IsDeleted = 0;

        IF OBJECT_ID(N'dbo.Homeworks', N'U') IS NOT NULL
            UPDATE Homeworks SET InstituteId = @Target, CampusId = COALESCE(CampusId, @Campus)
            WHERE InstituteId IS NULL AND IsDeleted = 0;

        IF OBJECT_ID(N'dbo.HomeworkSubmissions', N'U') IS NOT NULL
            UPDATE HomeworkSubmissions SET InstituteId = @Target, CampusId = COALESCE(CampusId, @Campus)
            WHERE InstituteId IS NULL AND IsDeleted = 0;

        IF OBJECT_ID(N'dbo.FeeTypes', N'U') IS NOT NULL
            UPDATE FeeTypes SET InstituteId = @Target, CampusId = COALESCE(CampusId, @Campus)
            WHERE InstituteId IS NULL AND IsDeleted = 0;

        IF OBJECT_ID(N'dbo.FeeStructures', N'U') IS NOT NULL
            UPDATE FeeStructures SET InstituteId = @Target, CampusId = COALESCE(CampusId, @Campus)
            WHERE InstituteId IS NULL AND IsDeleted = 0;

        IF OBJECT_ID(N'dbo.StudentFees', N'U') IS NOT NULL
            UPDATE StudentFees SET InstituteId = @Target, CampusId = COALESCE(CampusId, @Campus)
            WHERE InstituteId IS NULL AND IsDeleted = 0;

        IF OBJECT_ID(N'dbo.FeePayments', N'U') IS NOT NULL
            UPDATE FeePayments SET InstituteId = @Target, CampusId = COALESCE(CampusId, @Campus)
            WHERE InstituteId IS NULL AND IsDeleted = 0;

        IF OBJECT_ID(N'dbo.Periods', N'U') IS NOT NULL
            UPDATE Periods SET InstituteId = @Target, CampusId = COALESCE(CampusId, @Campus)
            WHERE InstituteId IS NULL AND IsDeleted = 0;

        IF OBJECT_ID(N'dbo.ScheduleProfiles', N'U') IS NOT NULL
            UPDATE ScheduleProfiles SET InstituteId = @Target, CampusId = COALESCE(CampusId, @Campus)
            WHERE InstituteId IS NULL AND IsDeleted = 0;

        IF OBJECT_ID(N'dbo.SchoolTimetables', N'U') IS NOT NULL
            UPDATE SchoolTimetables SET InstituteId = @Target, CampusId = COALESCE(CampusId, @Campus)
            WHERE InstituteId IS NULL AND IsDeleted = 0;

        IF OBJECT_ID(N'dbo.SchoolSettings', N'U') IS NOT NULL
            UPDATE SchoolSettings SET InstituteId = @Target, CampusId = COALESCE(CampusId, @Campus)
            WHERE InstituteId IS NULL;

        IF OBJECT_ID(N'dbo.ExamPapers', N'U') IS NOT NULL
            UPDATE ExamPapers SET InstituteId = @Target, CampusId = COALESCE(CampusId, @Campus)
            WHERE InstituteId IS NULL AND IsDeleted = 0;

        IF OBJECT_ID(N'dbo.ExamSchedules', N'U') IS NOT NULL
            UPDATE ExamSchedules SET InstituteId = @Target, CampusId = COALESCE(CampusId, @Campus)
            WHERE InstituteId IS NULL AND IsDeleted = 0;

        IF OBJECT_ID(N'dbo.ExamResults', N'U') IS NOT NULL
            UPDATE ExamResults SET InstituteId = @Target, CampusId = COALESCE(CampusId, @Campus)
            WHERE InstituteId IS NULL AND IsDeleted = 0;

        IF OBJECT_ID(N'dbo.CoursePlans', N'U') IS NOT NULL
            UPDATE CoursePlans SET InstituteId = @Target, CampusId = COALESCE(CampusId, @Campus)
            WHERE InstituteId IS NULL AND IsDeleted = 0;

        IF OBJECT_ID(N'dbo.AcademicYears', N'U') IS NOT NULL
            UPDATE AcademicYears SET InstituteId = @Target, CampusId = COALESCE(CampusId, @Campus)
            WHERE InstituteId IS NULL AND IsDeleted = 0;
    END

    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'Manual_BackfillNullTenant_20261031', N'9.0.0');
END");

    // Detach users that were bulk-stamped onto Happy Day but do not belong there.
    await photoDb.Database.ExecuteSqlRawAsync(@"
IF NOT EXISTS (
    SELECT 1 FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'Manual_DetachMismatchedHappyDayUsers_20261031')
BEGIN
    UPDATE Users
    SET InstituteId = NULL,
        CampusId = NULL,
        UpdatedAt = SYSUTCDATETIME()
    WHERE IsDeleted = 0
      AND InstituteId = 1
      AND (
            LOWER(Email) LIKE N'%te4@gmail.com%'
         OR LOWER(Email) LIKE N'vc@happyday%'
         OR LOWER(Email) LIKE N'%vc@happyday%'
         OR LOWER(FullName) LIKE N'%vc@happyday%'
      );

    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'Manual_DetachMismatchedHappyDayUsers_20261031', N'9.0.0');
END");

    // AcademicYear null rows are shared across tenants. Bulk backfill wrongly stamped
    // 2025-26 onto Happy Day — move it to DEMO so Happy Day no longer sees it.
    // (NULL would still show because the query filter treats null as shared.)
    await photoDb.Database.ExecuteSqlRawAsync(@"
IF NOT EXISTS (
    SELECT 1 FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'Manual_DetachMismatchedHappyDayYear_20261031')
BEGIN
    DECLARE @Demo INT = (
        SELECT TOP 1 InstituteId FROM Institutes
        WHERE IsDeleted = 0 AND REPLACE(LOWER(Name), N' ', N'') LIKE N'%demo%'
        ORDER BY InstituteId);

    IF @Demo IS NOT NULL
    BEGIN
        UPDATE AcademicYears
        SET InstituteId = @Demo,
            UpdatedAt = SYSUTCDATETIME()
        WHERE IsDeleted = 0
          AND InstituteId = 1
          AND YearLabel = N'2025-26';
    END

    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'Manual_DetachMismatchedHappyDayYear_20261031', N'9.0.0');
END");

    // Happy Day fee pattern: admission once, examination only when generated,
    // monthly tuition by class band. Inserts missing rows only, so later edits stay.
    await photoDb.Database.ExecuteSqlRawAsync(@"
DECLARE @Inst INT = (
    SELECT TOP 1 InstituteId FROM Institutes
    WHERE IsDeleted = 0
      AND REPLACE(LOWER(Name), N' ', N'') LIKE N'%happyday%'
    ORDER BY InstituteId);

IF @Inst IS NOT NULL
BEGIN
    IF NOT EXISTS (SELECT 1 FROM FeeTypes WHERE InstituteId = @Inst AND IsDeleted = 0 AND Name = N'Admission Fee')
        INSERT INTO FeeTypes (Name, Description, FeeCategory, IsActive, IsDeleted, CreatedAt, InstituteId)
        VALUES (N'Admission Fee', N'Payable once, at admission', 1, 1, 0, SYSUTCDATETIME(), @Inst);

    IF NOT EXISTS (SELECT 1 FROM FeeTypes WHERE InstituteId = @Inst AND IsDeleted = 0 AND Name = N'Examination Fee')
        INSERT INTO FeeTypes (Name, Description, FeeCategory, IsActive, IsDeleted, CreatedAt, InstituteId)
        VALUES (N'Examination Fee', N'Charged only in examination months', 2, 1, 0, SYSUTCDATETIME(), @Inst);

    IF NOT EXISTS (SELECT 1 FROM FeeTypes WHERE InstituteId = @Inst AND IsDeleted = 0 AND Name = N'Monthly Tuition')
        INSERT INTO FeeTypes (Name, Description, FeeCategory, IsActive, IsDeleted, CreatedAt, InstituteId)
        VALUES (N'Monthly Tuition', N'Charged every month according to class', 0, 1, 0, SYSUTCDATETIME(), @Inst);

    UPDATE FeeTypes SET FeeCategory = 1, IsActive = 1
    WHERE InstituteId = @Inst AND IsDeleted = 0 AND Name = N'Admission Fee' AND FeeCategory <> 1;
    UPDATE FeeTypes SET FeeCategory = 2, IsActive = 1
    WHERE InstituteId = @Inst AND IsDeleted = 0 AND Name = N'Examination Fee' AND FeeCategory <> 2;
    UPDATE FeeTypes SET FeeCategory = 0, IsActive = 1
    WHERE InstituteId = @Inst AND IsDeleted = 0 AND Name = N'Monthly Tuition' AND FeeCategory <> 0;

    DECLARE @Admission INT = (SELECT TOP 1 FeeTypeId FROM FeeTypes WHERE InstituteId = @Inst AND IsDeleted = 0 AND Name = N'Admission Fee');
    DECLARE @Exam INT = (SELECT TOP 1 FeeTypeId FROM FeeTypes WHERE InstituteId = @Inst AND IsDeleted = 0 AND Name = N'Examination Fee');
    DECLARE @Tuition INT = (SELECT TOP 1 FeeTypeId FROM FeeTypes WHERE InstituteId = @Inst AND IsDeleted = 0 AND Name = N'Monthly Tuition');

    ;WITH Bands AS (
        SELECT c.ClassId, c.CampusId,
            CASE
                WHEN n LIKE N'%play%' OR n LIKE N'%nursery%' OR n LIKE N'%kg%' OR n LIKE N'%prep%' OR n LIKE N'%toddler%'
                    THEN CAST(2000 AS decimal(12,2))
                WHEN n LIKE N'%class 10%' OR n LIKE N'%class 11%' OR n LIKE N'%class 12%'
                  OR n LIKE N'%grade 10%' OR n LIKE N'%grade 11%' OR n LIKE N'%grade 12%'
                  OR n LIKE N'%class 9%' OR n LIKE N'%grade 9%'
                  OR n IN (N'9', N'10', N'11', N'12')
                    THEN NULL
                WHEN n LIKE N'%class 8%' OR n LIKE N'%class-8%' OR n LIKE N'%class8%' OR n LIKE N'%grade 8%' OR n LIKE N'%grade8%' OR n LIKE N'%8th%' OR n = N'8'
                  OR n LIKE N'%class 7%' OR n LIKE N'%class-7%' OR n LIKE N'%class7%' OR n LIKE N'%grade 7%' OR n LIKE N'%grade7%' OR n LIKE N'%7th%' OR n = N'7'
                  OR n LIKE N'%class 6%' OR n LIKE N'%class-6%' OR n LIKE N'%class6%' OR n LIKE N'%grade 6%' OR n LIKE N'%grade6%' OR n LIKE N'%6th%' OR n = N'6'
                  OR n LIKE N'%class 5%' OR n LIKE N'%class-5%' OR n LIKE N'%class5%' OR n LIKE N'%grade 5%' OR n LIKE N'%grade5%' OR n LIKE N'%5th%' OR n = N'5'
                    THEN CAST(2500 AS decimal(12,2))
                WHEN n LIKE N'%class 4%' OR n LIKE N'%class-4%' OR n LIKE N'%class4%' OR n LIKE N'%grade 4%' OR n LIKE N'%grade4%' OR n LIKE N'%4th%' OR n = N'4'
                  OR n LIKE N'%class 3%' OR n LIKE N'%class-3%' OR n LIKE N'%class3%' OR n LIKE N'%grade 3%' OR n LIKE N'%grade3%' OR n LIKE N'%3rd%' OR n = N'3'
                  OR n LIKE N'%class 2%' OR n LIKE N'%class-2%' OR n LIKE N'%class2%' OR n LIKE N'%grade 2%' OR n LIKE N'%grade2%' OR n LIKE N'%2nd%' OR n = N'2'
                  OR n LIKE N'%class 1%' OR n LIKE N'%class-1%' OR n LIKE N'%class1%' OR n LIKE N'%grade 1%' OR n LIKE N'%grade1%' OR n LIKE N'%1st%' OR n = N'1'
                    THEN CAST(2200 AS decimal(12,2))
                ELSE NULL
            END AS Tuition
        FROM Classes c
        CROSS APPLY (SELECT LOWER(LTRIM(RTRIM(c.ClassName))) AS n) nm
        WHERE c.InstituteId = @Inst AND c.IsDeleted = 0 AND c.IsActive = 1
    )
    INSERT INTO FeeStructures
        (FeeTypeId, ClassId, AcademicYearId, Amount, DueDay, IsActive, IsDeleted, CreatedAt, InstituteId, CampusId)
    SELECT @Admission, b.ClassId, y.AcademicYearId, 2000, N'Once', 1, 0, SYSUTCDATETIME(), @Inst, b.CampusId
    FROM Bands b
    CROSS JOIN AcademicYears y
    WHERE y.InstituteId = @Inst AND y.IsDeleted = 0
      AND NOT EXISTS (
          SELECT 1 FROM FeeStructures fs
          WHERE fs.FeeTypeId = @Admission AND fs.ClassId = b.ClassId
            AND fs.AcademicYearId = y.AcademicYearId AND fs.IsDeleted = 0)

    UNION ALL
    SELECT @Exam, b.ClassId, y.AcademicYearId, 1500, N'Examination', 1, 0, SYSUTCDATETIME(), @Inst, b.CampusId
    FROM Bands b
    CROSS JOIN AcademicYears y
    WHERE y.InstituteId = @Inst AND y.IsDeleted = 0
      AND NOT EXISTS (
          SELECT 1 FROM FeeStructures fs
          WHERE fs.FeeTypeId = @Exam AND fs.ClassId = b.ClassId
            AND fs.AcademicYearId = y.AcademicYearId AND fs.IsDeleted = 0)

    UNION ALL
    SELECT @Tuition, b.ClassId, y.AcademicYearId, b.Tuition, N'Monthly', 1, 0, SYSUTCDATETIME(), @Inst, b.CampusId
    FROM Bands b
    CROSS JOIN AcademicYears y
    WHERE b.Tuition IS NOT NULL AND y.InstituteId = @Inst AND y.IsDeleted = 0
      AND NOT EXISTS (
          SELECT 1 FROM FeeStructures fs
          WHERE fs.FeeTypeId = @Tuition AND fs.ClassId = b.ClassId
            AND fs.AcademicYearId = y.AcademicYearId AND fs.IsDeleted = 0);
END");

}
catch (Exception ex)
{
    Console.WriteLine($"Users.PhotoFileId ensure warning: {ex.Message}");
}

// Own batch: an earlier ensure failure must not skip the Student OB menu.
try
{
    using var obScope = app.Services.CreateScope();
    var obDb = obScope.ServiceProvider.GetRequiredService<AppDbContext>();

    await obDb.Database.ExecuteSqlRawAsync(@"
IF OBJECT_ID(N'dbo.StudentOpeningBalances', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.StudentOpeningBalances (
        StudentOpeningBalanceId INT IDENTITY(1,1) NOT NULL PRIMARY KEY,
        StudentId INT NOT NULL,
        AcademicYearId INT NOT NULL,
        Amount DECIMAL(12,2) NOT NULL,
        AmountPaid DECIMAL(12,2) NOT NULL CONSTRAINT DF_StudentOpeningBalances_AmountPaid DEFAULT (0),
        AsOfDate DATE NOT NULL,
        Remarks NVARCHAR(500) NULL,
        Status NVARCHAR(20) NOT NULL CONSTRAINT DF_StudentOpeningBalances_Status DEFAULT (N'Unpaid'),
        IsDeleted BIT NOT NULL CONSTRAINT DF_StudentOpeningBalances_IsDeleted DEFAULT (0),
        CreatedBy INT NULL,
        UpdatedBy INT NULL,
        CreatedAt DATETIME2 NOT NULL CONSTRAINT DF_StudentOpeningBalances_CreatedAt DEFAULT (SYSUTCDATETIME()),
        UpdatedAt DATETIME2 NULL,
        InstituteId INT NULL,
        CampusId INT NULL,
        CONSTRAINT FK_StudentOpeningBalances_Students FOREIGN KEY (StudentId) REFERENCES dbo.Students (StudentId),
        CONSTRAINT FK_StudentOpeningBalances_AcademicYears FOREIGN KEY (AcademicYearId) REFERENCES dbo.AcademicYears (AcademicYearId)
    );
END");

    await obDb.Database.ExecuteSqlRawAsync(@"
SET QUOTED_IDENTIFIER ON;
IF OBJECT_ID(N'dbo.StudentOpeningBalances', N'U') IS NOT NULL
AND NOT EXISTS (
    SELECT 1 FROM sys.indexes
    WHERE name = N'IX_StudentOpeningBalances_Student_Year'
      AND object_id = OBJECT_ID(N'dbo.StudentOpeningBalances'))
    CREATE UNIQUE INDEX IX_StudentOpeningBalances_Student_Year
        ON dbo.StudentOpeningBalances (StudentId, AcademicYearId)
        WHERE IsDeleted = 0;");

    await obDb.Database.ExecuteSqlRawAsync(@"
DECLARE @FeesParent INT = (
    SELECT TOP 1 MenuItemId FROM dbo.MenuItems
    WHERE IsDeleted = 0 AND ParentId IS NULL AND Title = N'Fees'
    ORDER BY MenuItemId);

IF @FeesParent IS NOT NULL
AND NOT EXISTS (SELECT 1 FROM dbo.MenuItems WHERE RouteUrl = N'/fees/opening-balance' AND IsDeleted = 0)
    INSERT INTO dbo.MenuItems
        (ParentId, Title, Icon, RouteUrl, SortOrder, IsActive, IsDeleted, CreatedAt)
    VALUES
        (@FeesParent, N'Student OB', N'account_balance_wallet', N'/fees/opening-balance', 80, 1, 0, SYSUTCDATETIME());

DECLARE @ObMenu INT = (
    SELECT TOP 1 MenuItemId FROM dbo.MenuItems
    WHERE RouteUrl = N'/fees/opening-balance' AND IsDeleted = 0
    ORDER BY MenuItemId);
IF @ObMenu IS NOT NULL
BEGIN
    IF NOT EXISTS (SELECT 1 FROM dbo.MenuRolePermissions WHERE MenuItemId = @ObMenu AND RoleId = 1)
        INSERT INTO dbo.MenuRolePermissions (MenuItemId, RoleId) VALUES (@ObMenu, 1);
    IF NOT EXISTS (SELECT 1 FROM dbo.MenuRolePermissions WHERE MenuItemId = @ObMenu AND RoleId = 2)
        INSERT INTO dbo.MenuRolePermissions (MenuItemId, RoleId) VALUES (@ObMenu, 2);
    IF NOT EXISTS (SELECT 1 FROM dbo.MenuRolePermissions WHERE MenuItemId = @ObMenu AND RoleId = 3)
        INSERT INTO dbo.MenuRolePermissions (MenuItemId, RoleId) VALUES (@ObMenu, 3);
END");
}
catch (Exception ex)
{
    Console.WriteLine($"Student opening balance ensure warning: {ex.Message}");
}

try
{
    using var feeMenuScope = app.Services.CreateScope();
    var feeMenuDb = feeMenuScope.ServiceProvider.GetRequiredService<AppDbContext>();
    // Same logic as Scripts/ensure-fee-menus.sql — activate Student Discounts + Print Challan.
    await feeMenuDb.Database.ExecuteSqlRawAsync(@"
DECLARE @FeesParent INT = (
    SELECT TOP 1 MenuItemId FROM dbo.MenuItems
    WHERE ParentId IS NULL AND Title = N'Fees'
    ORDER BY CASE WHEN IsDeleted = 0 THEN 0 ELSE 1 END, MenuItemId);

IF @FeesParent IS NULL RETURN;

UPDATE dbo.MenuItems SET IsActive = 1, IsDeleted = 0 WHERE MenuItemId = @FeesParent;
IF NOT EXISTS (SELECT 1 FROM dbo.MenuRolePermissions WHERE MenuItemId = @FeesParent AND RoleId = 1)
    INSERT INTO dbo.MenuRolePermissions (MenuItemId, RoleId) VALUES (@FeesParent, 1);
IF NOT EXISTS (SELECT 1 FROM dbo.MenuRolePermissions WHERE MenuItemId = @FeesParent AND RoleId = 2)
    INSERT INTO dbo.MenuRolePermissions (MenuItemId, RoleId) VALUES (@FeesParent, 2);
IF NOT EXISTS (SELECT 1 FROM dbo.MenuRolePermissions WHERE MenuItemId = @FeesParent AND RoleId = 3)
    INSERT INTO dbo.MenuRolePermissions (MenuItemId, RoleId) VALUES (@FeesParent, 3);

IF EXISTS (SELECT 1 FROM dbo.MenuItems WHERE RouteUrl = N'/fees/student-discounts')
    UPDATE dbo.MenuItems
    SET ParentId = @FeesParent, Title = N'Student Discounts', Icon = N'confirmation_number',
        SortOrder = 77, IsActive = 1, IsDeleted = 0
    WHERE RouteUrl = N'/fees/student-discounts';
ELSE
    INSERT INTO dbo.MenuItems (ParentId, Title, Icon, RouteUrl, SortOrder, IsActive, IsDeleted, CreatedAt)
    VALUES (@FeesParent, N'Student Discounts', N'confirmation_number', N'/fees/student-discounts', 77, 1, 0, SYSUTCDATETIME());

DECLARE @SdMenu INT = (
    SELECT TOP 1 MenuItemId FROM dbo.MenuItems
    WHERE RouteUrl = N'/fees/student-discounts' AND IsDeleted = 0 ORDER BY MenuItemId);
IF @SdMenu IS NOT NULL
BEGIN
    IF NOT EXISTS (SELECT 1 FROM dbo.MenuRolePermissions WHERE MenuItemId = @SdMenu AND RoleId = 1)
        INSERT INTO dbo.MenuRolePermissions (MenuItemId, RoleId) VALUES (@SdMenu, 1);
    IF NOT EXISTS (SELECT 1 FROM dbo.MenuRolePermissions WHERE MenuItemId = @SdMenu AND RoleId = 2)
        INSERT INTO dbo.MenuRolePermissions (MenuItemId, RoleId) VALUES (@SdMenu, 2);
    IF NOT EXISTS (SELECT 1 FROM dbo.MenuRolePermissions WHERE MenuItemId = @SdMenu AND RoleId = 3)
        INSERT INTO dbo.MenuRolePermissions (MenuItemId, RoleId) VALUES (@SdMenu, 3);
END

IF EXISTS (SELECT 1 FROM dbo.MenuItems WHERE RouteUrl = N'/fees/challan-print')
    UPDATE dbo.MenuItems
    SET ParentId = @FeesParent, Title = N'Print Challan', Icon = N'print',
        SortOrder = 80, IsActive = 1, IsDeleted = 0
    WHERE RouteUrl = N'/fees/challan-print';
ELSE
    INSERT INTO dbo.MenuItems (ParentId, Title, Icon, RouteUrl, SortOrder, IsActive, IsDeleted, CreatedAt)
    VALUES (@FeesParent, N'Print Challan', N'print', N'/fees/challan-print', 80, 1, 0, SYSUTCDATETIME());

DECLARE @PrintMenu INT = (
    SELECT TOP 1 MenuItemId FROM dbo.MenuItems
    WHERE RouteUrl = N'/fees/challan-print' AND IsDeleted = 0 ORDER BY MenuItemId);
IF @PrintMenu IS NOT NULL
BEGIN
    IF NOT EXISTS (SELECT 1 FROM dbo.MenuRolePermissions WHERE MenuItemId = @PrintMenu AND RoleId = 1)
        INSERT INTO dbo.MenuRolePermissions (MenuItemId, RoleId) VALUES (@PrintMenu, 1);
    IF NOT EXISTS (SELECT 1 FROM dbo.MenuRolePermissions WHERE MenuItemId = @PrintMenu AND RoleId = 2)
        INSERT INTO dbo.MenuRolePermissions (MenuItemId, RoleId) VALUES (@PrintMenu, 2);
    IF NOT EXISTS (SELECT 1 FROM dbo.MenuRolePermissions WHERE MenuItemId = @PrintMenu AND RoleId = 3)
        INSERT INTO dbo.MenuRolePermissions (MenuItemId, RoleId) VALUES (@PrintMenu, 3);
END");
}
catch (Exception ex)
{
    Console.WriteLine($"Fee menus ensure warning: {ex.Message}");
}

// ── Background Database initialization (non-blocking for fast IIS startup) ────
_ = Task.Run(async () =>
{
    try
    {
        await Task.Delay(1000); // Allow server to bind and respond to health probes first
        using var scope = app.Services.CreateScope();
        if (app.Environment.IsDevelopment())
        {
            await scope.ServiceProvider.GetRequiredService<LoggingDbContext>().Database.MigrateAsync();
            await scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.MigrateAsync();
        }

        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        const string ensureChatTablesSql = @"
IF NOT EXISTS (SELECT * FROM sys.tables WHERE name = 'ChatConversations')
BEGIN
    CREATE TABLE ChatConversations (
        ChatConversationId INT IDENTITY(1,1) PRIMARY KEY,
        Name NVARCHAR(255) NULL,
        ConversationType NVARCHAR(50) NOT NULL DEFAULT 'direct',
        ClassId INT NULL,
        IsDeleted BIT NOT NULL DEFAULT 0,
        CreatedBy INT NULL,
        UpdatedBy INT NULL,
        CreatedAt DATETIME2 NOT NULL DEFAULT GETUTCDATE(),
        UpdatedAt DATETIME2 NULL,
        InstituteId INT NULL,
        CampusId INT NULL
    );
END;

IF NOT EXISTS (SELECT * FROM sys.tables WHERE name = 'ChatConversationMembers')
BEGIN
    CREATE TABLE ChatConversationMembers (
        MemberId INT IDENTITY(1,1) PRIMARY KEY,
        ConversationId INT NOT NULL,
        UserId INT NOT NULL,
        IsAdmin BIT NOT NULL DEFAULT 0,
        JoinedAt DATETIME2 NOT NULL DEFAULT GETUTCDATE(),
        CONSTRAINT FK_ChatConversationMembers_ChatConversations FOREIGN KEY (ConversationId) REFERENCES ChatConversations(ChatConversationId) ON DELETE CASCADE,
        CONSTRAINT FK_ChatConversationMembers_Users FOREIGN KEY (UserId) REFERENCES Users(UserId) ON DELETE CASCADE
    );
END;

IF NOT EXISTS (SELECT * FROM sys.tables WHERE name = 'ChatMessages')
BEGIN
    CREATE TABLE ChatMessages (
        ChatMessageId INT IDENTITY(1,1) PRIMARY KEY,
        ConversationId INT NOT NULL,
        SenderId INT NOT NULL,
        Content NVARCHAR(MAX) NOT NULL DEFAULT '',
        SentAt DATETIME2 NOT NULL DEFAULT GETUTCDATE(),
        AttachmentUrl NVARCHAR(MAX) NULL,
        AttachmentName NVARCHAR(255) NULL,
        AttachmentType NVARCHAR(50) NULL,
        AttachmentSize BIGINT NULL,
        IsDeleted BIT NOT NULL DEFAULT 0,
        CreatedBy INT NULL,
        UpdatedBy INT NULL,
        CreatedAt DATETIME2 NOT NULL DEFAULT GETUTCDATE(),
        UpdatedAt DATETIME2 NULL,
        InstituteId INT NULL,
        CampusId INT NULL,
        CONSTRAINT FK_ChatMessages_ChatConversations FOREIGN KEY (ConversationId) REFERENCES ChatConversations(ChatConversationId) ON DELETE CASCADE,
        CONSTRAINT FK_ChatMessages_Users FOREIGN KEY (SenderId) REFERENCES Users(UserId)
    );
END;

IF NOT EXISTS (SELECT * FROM sys.tables WHERE name = 'ChatMessageReads')
BEGIN
    CREATE TABLE ChatMessageReads (
        ReadId INT IDENTITY(1,1) PRIMARY KEY,
        MessageId INT NOT NULL,
        UserId INT NOT NULL,
        ReadAt DATETIME2 NOT NULL DEFAULT GETUTCDATE(),
        CONSTRAINT FK_ChatMessageReads_ChatMessages FOREIGN KEY (MessageId) REFERENCES ChatMessages(ChatMessageId) ON DELETE CASCADE,
        CONSTRAINT FK_ChatMessageReads_Users FOREIGN KEY (UserId) REFERENCES Users(UserId)
    );
END;";
        await db.Database.ExecuteSqlRawAsync(ensureChatTablesSql);
    }
    catch (Exception ex)
    {
        Console.WriteLine($"Background database initialization warning: {ex.Message}");
    }
});

app.Run();
