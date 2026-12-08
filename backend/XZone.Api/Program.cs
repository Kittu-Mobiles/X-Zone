using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.FileProviders;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi.Models;
using XZone.Api.Data;
using XZone.Api.Services;

var builder = WebApplication.CreateBuilder(args);
var config = builder.Configuration;

// ---------------------------------------------------------------- database
// SQL Server only: the XZoneDb database from "ConnectionStrings:SqlServer"
builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseSqlServer(config.GetConnectionString("SqlServer")));

// ---------------------------------------------------------------- services
builder.Services.AddScoped<TokenService>();
builder.Services.AddScoped<NotificationService>();
builder.Services.AddScoped<BookingService>();
builder.Services.AddSingleton<FileStorageService>();
builder.Services.AddSingleton<EmailService>();
builder.Services.AddSingleton<PushQueue>();
builder.Services.AddSingleton<FirebaseMessaging>();
builder.Services.AddSingleton<RazorpayService>();
builder.Services.AddScoped<RazorpayPlanPayments>();
builder.Services.AddScoped<RefundService>();
builder.Services.AddSingleton<TwilioService>();
builder.Services.AddSingleton<SmsQueue>();
builder.Services.AddHostedService<SmsSender>();
builder.Services.AddScoped<RazorpayBookingPayments>();
builder.Services.AddHostedService<PushSender>();
builder.Services.AddHostedService<SubscriptionExpiryService>();
builder.Services.AddSingleton<ExchangeRateUpdater>();
builder.Services.AddHostedService<ExchangeRateService>();
builder.Services.AddSingleton<XZone.Api.Services.Xyra>(); // Xyra, the AI voice assistant (XyraController)
builder.Services.AddSingleton<XZone.Api.Services.XyraActions>(); // what Xyra can do for the user (find, book, ...)
builder.Services.AddMemoryCache();
builder.Services.AddSingleton<AccountGuard>();
builder.Services.AddSingleton<AppFlags>();
var jwtKey = JwtSigningKey.Resolve(config, builder.Environment.ContentRootPath);
builder.Services.AddSingleton(jwtKey);

// ---------------------------------------------------------------- rate limits (per client IP)
// "auth": sign-in / sign-up, "reset": forgot / reset password (the 6-digit code must not be guessable)
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.OnRejected = async (ctx, ct) =>
        await ctx.HttpContext.Response.WriteAsJsonAsync(
            new { message = "Too many attempts. Please wait a few minutes and try again." }, ct);
    static string Ip(HttpContext http) => http.Connection.RemoteIpAddress?.ToString() ?? "unknown";
    o.AddPolicy("auth", http => RateLimitPartition.GetFixedWindowLimiter(Ip(http), _ =>
        new FixedWindowRateLimiterOptions { PermitLimit = 10, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
    o.AddPolicy("reset", http => RateLimitPartition.GetFixedWindowLimiter(Ip(http), _ =>
        new FixedWindowRateLimiterOptions { PermitLimit = 10, Window = TimeSpan.FromMinutes(15), QueueLimit = 0 }));
});

builder.Services.AddControllers().AddJsonOptions(o =>
{
    o.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter());
    o.JsonSerializerOptions.ReferenceHandler = ReferenceHandler.IgnoreCycles;
});

// ---------------------------------------------------------------- auth (JWT)
builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(o =>
    {
        o.MapInboundClaims = false;
        o.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            ValidIssuer = config["Jwt:Issuer"],
            ValidAudience = config["Jwt:Audience"],
            IssuerSigningKey = new SymmetricSecurityKey(jwtKey.Bytes),
            NameClaimType = "name",
            RoleClaimType = "role",
            ClockSkew = TimeSpan.FromMinutes(1),
        };
        // A valid signature is not enough: the account must not be blocked and the token must be
        // newer than the last password change / reset / block (TokenVersion).
        o.Events = new JwtBearerEvents
        {
            OnTokenValidated = async ctx =>
            {
                var uid = int.TryParse(ctx.Principal?.FindFirst("uid")?.Value, out var id) ? id : 0;
                var tv = int.TryParse(ctx.Principal?.FindFirst("tv")?.Value, out var v) ? v : 0;
                var services = ctx.HttpContext.RequestServices;
                var state = await services.GetRequiredService<AccountGuard>()
                    .GetAsync(services.GetRequiredService<AppDbContext>(), uid);
                if (state == null || state.IsBlocked || state.TokenVersion != tv)
                {
                    ctx.Fail("This session has ended. Please sign in again.");
                    return;
                }
                if (state.MustChangePassword) ctx.HttpContext.Items["MustChangePassword"] = true;
            },
        };
    });
builder.Services.AddAuthorization();

// ---------------------------------------------------------------- CORS for Angular
// The production site is always allowed, even if a server copy of appsettings.json is missing it.
var origins = (config.GetSection("Cors:Origins").Get<string[]>() ?? Array.Empty<string>())
    .Concat(new[] { "https://xzone.cortracker360.com", "http://xzone.cortracker360.com", "http://localhost:4200" })
    .Select(o => o.Trim().TrimEnd('/'))
    .Where(o => o.Length > 0)
    .Distinct(StringComparer.OrdinalIgnoreCase)
    .ToArray();
builder.Services.AddCors(o => o.AddPolicy("frontend", p => p
    .WithOrigins(origins)
    .AllowAnyHeader()
    .AllowAnyMethod()
    .SetPreflightMaxAge(TimeSpan.FromHours(1))));

// ---------------------------------------------------------------- swagger
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(c =>
{
    c.SwaggerDoc("v1", new OpenApiInfo { Title = "X-Zone API", Version = "v1" });
    c.CustomSchemaIds(t => t.FullName);
    c.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        Name = "Authorization",
        Type = SecuritySchemeType.Http,
        Scheme = "bearer",
        BearerFormat = "JWT",
        In = ParameterLocation.Header,
        Description = "Paste the token from /api/auth/login",
    });
    c.AddSecurityRequirement(new OpenApiSecurityRequirement
    {
        {
            new OpenApiSecurityScheme { Reference = new OpenApiReference { Type = ReferenceType.SecurityScheme, Id = "Bearer" } },
            Array.Empty<string>()
        }
    });
});

var app = builder.Build();

// CORS first, so every response (preflight, uploads, errors) carries the CORS headers
app.UseCors("frontend");

// Unhandled errors return JSON 500 instead of a bare 500; the CORS headers above are still
// applied, so the browser shows the real server error rather than a misleading CORS error.
app.Use(async (ctx, next) =>
{
    try
    {
        await next();
    }
    catch (Exception ex) when (!ctx.Response.HasStarted)
    {
        ctx.RequestServices.GetRequiredService<ILoggerFactory>()
            .CreateLogger("UnhandledException")
            .LogError(ex, "Unhandled exception for {Method} {Path}", ctx.Request.Method, ctx.Request.Path);
        ctx.Response.StatusCode = StatusCodes.Status500InternalServerError;
        await ctx.Response.WriteAsJsonAsync(new { message = "Server error, please try again later." });
    }
});

// ---------------------------------------------------------------- create DB + seed demo data
// A database problem must not stop the API from starting: it is logged, the API still answers
// (with CORS headers), and /api/health shows whether the database is reachable.
try
{
    using var scope = app.Services.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    db.Database.EnsureCreated();
    // EnsureCreated never alters an existing database, so add columns introduced later here
    db.Database.ExecuteSqlRaw(
        "IF COL_LENGTH('Users', 'ResetCodeHash') IS NULL " +
        "ALTER TABLE Users ADD ResetCodeHash nvarchar(max) NULL, ResetCodeExpiresAt datetime2 NULL, " +
        "ResetCodeAttempts int NOT NULL CONSTRAINT DF_Users_ResetCodeAttempts DEFAULT 0;");
    db.Database.ExecuteSqlRaw(
        "IF COL_LENGTH('Bookings', 'Guests') IS NULL ALTER TABLE Bookings ADD Guests int NULL; " +
        "IF COL_LENGTH('Categories', 'AsksGuestCount') IS NULL BEGIN " +
        "ALTER TABLE Categories ADD AsksGuestCount bit NOT NULL CONSTRAINT DF_Categories_AsksGuestCount DEFAULT 0; " +
        "EXEC('UPDATE Categories SET AsksGuestCount = 1 WHERE Name = ''Pub / Bar'''); END");
    db.Database.ExecuteSqlRaw(
        "IF COL_LENGTH('Users', 'DateOfBirth') IS NULL ALTER TABLE Users ADD DateOfBirth date NULL; " +
        "IF COL_LENGTH('Categories', 'MinimumAge') IS NULL BEGIN " +
        "ALTER TABLE Categories ADD MinimumAge int NULL; " +
        "EXEC('UPDATE Categories SET MinimumAge = 21 WHERE Name = ''Pub / Bar'''); END");
    db.Database.ExecuteSqlRaw(
        "IF COL_LENGTH('Users', 'ProfileImageUrl') IS NULL ALTER TABLE Users ADD ProfileImageUrl nvarchar(500) NULL;");
    db.Database.ExecuteSqlRaw( // Zia voice assistant keys (Admin > Integrations)
        "IF COL_LENGTH('PlatformSettings', 'ZiaGeminiKey') IS NULL " +
        "ALTER TABLE PlatformSettings ADD ZiaGeminiKey nvarchar(500) NULL, ZiaAnthropicKey nvarchar(500) NULL, " +
        "ZiaEnabled bit NOT NULL CONSTRAINT DF_PlatformSettings_ZiaEnabled DEFAULT 1;");
    db.Database.ExecuteSqlRaw(
        "IF COL_LENGTH('Users', 'TokenVersion') IS NULL " +
        "ALTER TABLE Users ADD TokenVersion int NOT NULL CONSTRAINT DF_Users_TokenVersion DEFAULT 0, " +
        "MustChangePassword bit NOT NULL CONSTRAINT DF_Users_MustChangePassword DEFAULT 0, " +
        "FailedLoginCount int NOT NULL CONSTRAINT DF_Users_FailedLoginCount DEFAULT 0, " +
        "LockoutUntil datetime2 NULL; " +
        "IF COL_LENGTH('Providers', 'RequestedPlanId') IS NULL " +
        "ALTER TABLE Providers ADD RequestedPlanId int NULL, PlanRequestedAt datetime2 NULL;");
    // Super Admin location control: on/off per state / city / area, and per service per place
    db.Database.ExecuteSqlRaw(
        "IF COL_LENGTH('States', 'IsActive') IS NULL ALTER TABLE States ADD IsActive bit NOT NULL CONSTRAINT DF_States_IsActive DEFAULT 1; " +
        "IF COL_LENGTH('Cities', 'IsActive') IS NULL ALTER TABLE Cities ADD IsActive bit NOT NULL CONSTRAINT DF_Cities_IsActive DEFAULT 1; " +
        "IF COL_LENGTH('Areas', 'IsActive') IS NULL ALTER TABLE Areas ADD IsActive bit NOT NULL CONSTRAINT DF_Areas_IsActive DEFAULT 1; " +
        "IF OBJECT_ID('CategoryLocationRules') IS NULL BEGIN " +
        "CREATE TABLE CategoryLocationRules (" +
        "Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_CategoryLocationRules PRIMARY KEY, " +
        "CategoryId int NOT NULL, CountryId int NOT NULL, StateId int NULL, CityId int NULL, " +
        "IsEnabled bit NOT NULL, UpdatedAt datetime2 NOT NULL); " +
        "CREATE UNIQUE INDEX IX_CategoryLocationRules_CategoryId_CountryId_StateId_CityId " +
        "ON CategoryLocationRules(CategoryId, CountryId, StateId, CityId); END");
    // Plans for providers and customers, priced per country
    db.Database.ExecuteSqlRaw(
        "IF COL_LENGTH('SubscriptionPlans', 'Audience') IS NULL " +
        "ALTER TABLE SubscriptionPlans ADD Audience int NOT NULL CONSTRAINT DF_SubscriptionPlans_Audience DEFAULT 0, " +
        "BookingDiscountPercent decimal(18,2) NOT NULL CONSTRAINT DF_SubscriptionPlans_BookingDiscountPercent DEFAULT 0, " +
        "BookAheadDays int NOT NULL CONSTRAINT DF_SubscriptionPlans_BookAheadDays DEFAULT 0, " +
        "FreeLateCancellation bit NOT NULL CONSTRAINT DF_SubscriptionPlans_FreeLateCancellation DEFAULT 0; " +
        "IF OBJECT_ID('PlanPrices') IS NULL BEGIN " +
        "CREATE TABLE PlanPrices (" +
        "Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_PlanPrices PRIMARY KEY, " +
        "SubscriptionPlanId int NOT NULL CONSTRAINT FK_PlanPrices_SubscriptionPlans_SubscriptionPlanId " +
        "REFERENCES SubscriptionPlans(Id) ON DELETE CASCADE, " +
        "CountryId int NOT NULL, MonthlyPrice decimal(18,2) NOT NULL); " +
        "CREATE UNIQUE INDEX IX_PlanPrices_SubscriptionPlanId_CountryId ON PlanPrices(SubscriptionPlanId, CountryId); END; " +
        "IF COL_LENGTH('Users', 'CountryId') IS NULL " +
        "ALTER TABLE Users ADD CountryId int NULL, SubscriptionPlanId int NULL, SubscriptionValidTo datetime2 NULL, " +
        "RequestedPlanId int NULL, PlanRequestedAt datetime2 NULL;");
    // How long each plan stays active: provider free trial 14 days, customer free trial 3 days, paid 30 days
    db.Database.ExecuteSqlRaw(
        "IF COL_LENGTH('SubscriptionPlans', 'ActiveDays') IS NULL BEGIN " +
        "ALTER TABLE SubscriptionPlans ADD ActiveDays int NOT NULL CONSTRAINT DF_SubscriptionPlans_ActiveDays DEFAULT 0; " +
        "EXEC('UPDATE SubscriptionPlans SET ActiveDays = CASE WHEN MonthlyPrice > 0 THEN 30 WHEN Audience = 1 THEN 3 ELSE 14 END'); " +
        // once: a free 3-day customer membership, so new customers get a trial (benefits are edited under Plans)
        "EXEC('IF NOT EXISTS (SELECT 1 FROM SubscriptionPlans WHERE Audience = 1 AND MonthlyPrice = 0) " +
        "INSERT INTO SubscriptionPlans (Name, Audience, MonthlyPrice, CurrencyCode, MaxFacilities, CommissionPercent, " +
        "BookingDiscountPercent, BookAheadDays, FreeLateCancellation, Features, IsActive, ActiveDays) " +
        "VALUES (''Free'', 1, 0, ''INR'', 0, 0, 0, 0, 0, ''Free 3-day trial'', 1, 3)'); END; " +
        "IF COL_LENGTH('Providers', 'TrialUsed') IS NULL " +
        "ALTER TABLE Providers ADD TrialUsed bit NOT NULL CONSTRAINT DF_Providers_TrialUsed DEFAULT 0; " +
        "IF COL_LENGTH('Users', 'TrialUsed') IS NULL " +
        "ALTER TABLE Users ADD TrialUsed bit NOT NULL CONSTRAINT DF_Users_TrialUsed DEFAULT 0;");
    // (Users.BackgroundImageUrl from the removed background-picture feature is no longer used; old rows keep it.)
    // Plan payments: the platform's UPI / bank details, and each submitted payment with its receipt
    db.Database.ExecuteSqlRaw(
        "IF COL_LENGTH('PlatformSettings', 'UpiId') IS NULL " +
        "ALTER TABLE PlatformSettings ADD PayeeName nvarchar(max) NULL, UpiId nvarchar(max) NULL, BankName nvarchar(max) NULL, " +
        "AccountHolderName nvarchar(max) NULL, AccountNumber nvarchar(max) NULL, IfscCode nvarchar(max) NULL, " +
        "BranchName nvarchar(max) NULL, SwiftCode nvarchar(max) NULL, PaymentInstructions nvarchar(max) NULL; " +
        "IF OBJECT_ID('PlanPayments') IS NULL BEGIN " +
        "CREATE TABLE PlanPayments (" +
        "Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_PlanPayments PRIMARY KEY, " +
        "UserId int NOT NULL, ProviderId int NULL, Audience int NOT NULL, SubscriptionPlanId int NOT NULL, " +
        "PlanName nvarchar(100) NOT NULL, Amount decimal(18,2) NOT NULL, CurrencyCode nvarchar(10) NOT NULL, " +
        "Reference nvarchar(100) NOT NULL, ProofFileName nvarchar(260) NULL, ProofContentType nvarchar(100) NULL, " +
        "ProofData varbinary(max) NULL, Status int NOT NULL, RejectReason nvarchar(max) NULL, " +
        "SubmittedAt datetime2 NOT NULL, ReviewedAt datetime2 NULL, ReviewedByUserId int NULL); " +
        "CREATE INDEX IX_PlanPayments_Status_SubmittedAt ON PlanPayments(Status, SubmittedAt); " +
        "CREATE INDEX IX_PlanPayments_UserId ON PlanPayments(UserId); END");
    // Razorpay plan payments: the gateway and its order id (one order activates a plan once)
    db.Database.ExecuteSqlRaw(
        "IF COL_LENGTH('PlanPayments', 'Gateway') IS NULL ALTER TABLE PlanPayments ADD Gateway nvarchar(20) NULL, GatewayOrderId nvarchar(50) NULL; " +
        "IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_PlanPayments_GatewayOrderId') " +
        "EXEC('CREATE UNIQUE INDEX IX_PlanPayments_GatewayOrderId ON PlanPayments(GatewayOrderId) WHERE GatewayOrderId IS NOT NULL');");
    // Razorpay keys entered by the Super Admin on the website (Admin > Plan payments)
    db.Database.ExecuteSqlRaw(
        "IF COL_LENGTH('PlatformSettings', 'RazorpayKeyId') IS NULL " +
        "ALTER TABLE PlatformSettings ADD RazorpayKeyId nvarchar(100) NULL, RazorpayKeySecret nvarchar(200) NULL, RazorpayWebhookSecret nvarchar(200) NULL;");
    // Plans are priced in rupees and converted with each country's exchange rate
    db.Database.ExecuteSqlRaw(
        "IF COL_LENGTH('Countries', 'InrPerUnit') IS NULL ALTER TABLE Countries ADD InrPerUnit decimal(18,6) NULL; " +
        "IF COL_LENGTH('Countries', 'AutoInrPerUnit') IS NULL ALTER TABLE Countries ADD AutoInrPerUnit decimal(18,6) NULL, AutoRateUpdatedAt datetime2 NULL;");
    db.Database.ExecuteSqlRaw(
        "UPDATE Countries SET InrPerUnit = 1 WHERE CurrencyCode = 'INR' AND (InrPerUnit IS NULL OR InrPerUnit <> 1); " +
        // a plan from before rupee pricing that already has an India price takes it as its rupee price
        "UPDATE p SET p.MonthlyPrice = pp.MonthlyPrice, p.CurrencyCode = 'INR' FROM SubscriptionPlans p " +
        "JOIN PlanPrices pp ON pp.SubscriptionPlanId = p.Id JOIN Countries c ON c.Id = pp.CountryId " +
        "WHERE c.CurrencyCode = 'INR' AND p.CurrencyCode <> 'INR' AND p.MonthlyPrice > 0; " +
        // the India price is the rupee price itself, so a separate India custom price is not kept
        "DELETE pp FROM PlanPrices pp JOIN Countries c ON c.Id = pp.CountryId " +
        "JOIN SubscriptionPlans p ON p.Id = pp.SubscriptionPlanId WHERE c.CurrencyCode = 'INR' AND p.CurrencyCode = 'INR';");
    db.Database.ExecuteSqlRaw(
        "IF OBJECT_ID('PushSubscriptions') IS NULL CREATE TABLE PushSubscriptions (" +
        "Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_PushSubscriptions PRIMARY KEY, " +
        "UserId int NOT NULL CONSTRAINT FK_PushSubscriptions_Users_UserId REFERENCES Users(Id), " +
        "Endpoint nvarchar(1000) NOT NULL, P256dh nvarchar(max) NOT NULL, Auth nvarchar(max) NOT NULL, " +
        "CreatedAt datetime2 NOT NULL);");
    // Firebase Cloud Messaging: one row per app install / browser token
    db.Database.ExecuteSqlRaw(
        "IF OBJECT_ID('FcmTokens') IS NULL BEGIN " +
        "CREATE TABLE FcmTokens (" +
        "Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_FcmTokens PRIMARY KEY, " +
        "UserId int NOT NULL CONSTRAINT FK_FcmTokens_Users_UserId REFERENCES Users(Id), " +
        "Token nvarchar(500) NOT NULL, Platform nvarchar(20) NOT NULL, " +
        "CreatedAt datetime2 NOT NULL, UpdatedAt datetime2 NOT NULL); " +
        "CREATE UNIQUE INDEX IX_FcmTokens_Token ON FcmTokens(Token); " +
        "CREATE INDEX IX_FcmTokens_UserId ON FcmTokens(UserId); END");
    // Expo push tokens (from Expo Go testing) can never be delivered by Firebase: drop them on every start
    db.Database.ExecuteSqlRaw(
        "DELETE FROM FcmTokens WHERE Token LIKE 'ExponentPushToken%' OR Token LIKE 'ExpoPushToken%' OR LEN(Token) < 50;");
    db.Database.ExecuteSqlRaw(
        "IF OBJECT_ID('PaymentProofs') IS NULL BEGIN " +
        "CREATE TABLE PaymentProofs (" +
        "Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_PaymentProofs PRIMARY KEY, " +
        "BookingId int NOT NULL CONSTRAINT FK_PaymentProofs_Bookings_BookingId REFERENCES Bookings(Id), " +
        "FileName nvarchar(260) NOT NULL, ContentType nvarchar(100) NOT NULL, Data varbinary(max) NOT NULL, " +
        "UploadedAt datetime2 NOT NULL); " +
        "CREATE UNIQUE INDEX IX_PaymentProofs_BookingId ON PaymentProofs(BookingId); END");
    // Email (SMTP) and Twilio SMS / WhatsApp settings entered by the Super Admin (Admin > Integrations)
    db.Database.ExecuteSqlRaw(
        "IF COL_LENGTH('PlatformSettings', 'SmtpHost') IS NULL ALTER TABLE PlatformSettings ADD " +
        "SmtpHost nvarchar(200) NULL, SmtpPort int NULL, SmtpEnableSsl bit NULL, SmtpUser nvarchar(200) NULL, " +
        "SmtpPassword nvarchar(500) NULL, SmtpFrom nvarchar(200) NULL;");
    db.Database.ExecuteSqlRaw(
        "IF COL_LENGTH('PlatformSettings', 'TwilioAccountSid') IS NULL ALTER TABLE PlatformSettings ADD " +
        "TwilioAccountSid nvarchar(64) NULL, TwilioAuthToken nvarchar(200) NULL, TwilioSmsFrom nvarchar(32) NULL, " +
        "TwilioWhatsAppFrom nvarchar(32) NULL, TwilioChannel nvarchar(16) NULL, TwilioDefaultDialCode nvarchar(8) NULL, " +
        "TwilioBookingToCustomer bit NOT NULL CONSTRAINT DF_PlatformSettings_TwilioBookingToCustomer DEFAULT 0, " +
        "TwilioBookingToVenue bit NOT NULL CONSTRAINT DF_PlatformSettings_TwilioBookingToVenue DEFAULT 0, " +
        "TwilioPasswordReset bit NOT NULL CONSTRAINT DF_PlatformSettings_TwilioPasswordReset DEFAULT 0, " +
        "TwilioTemplates nvarchar(max) NULL;");
    // Razorpay booking payments: the order id on each online payment (one order is recorded once)
    db.Database.ExecuteSqlRaw(
        "IF COL_LENGTH('Payments', 'GatewayOrderId') IS NULL ALTER TABLE Payments ADD GatewayOrderId nvarchar(50) NULL; " +
        "IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_Payments_GatewayOrderId') " +
        "EXEC('CREATE UNIQUE INDEX IX_Payments_GatewayOrderId ON Payments(GatewayOrderId) WHERE GatewayOrderId IS NOT NULL');");
    // what Razorpay charged when it was another currency than the booking's (rupees when a foreign currency is refused)
    db.Database.ExecuteSqlRaw(
        "IF COL_LENGTH('Payments', 'GatewayAmount') IS NULL ALTER TABLE Payments ADD GatewayAmount decimal(18,2) NULL, GatewayCurrency nvarchar(10) NULL;");
    // Venue cancellation policy (customer cancellations): full refund / partial refund windows
    db.Database.ExecuteSqlRaw(
        "IF COL_LENGTH('Providers', 'FullRefundHours') IS NULL ALTER TABLE Providers ADD " +
        "FullRefundHours int NOT NULL CONSTRAINT DF_Providers_FullRefundHours DEFAULT 24, " +
        "PartialRefundHours int NOT NULL CONSTRAINT DF_Providers_PartialRefundHours DEFAULT 6, " +
        "PartialRefundPercent decimal(18,2) NOT NULL CONSTRAINT DF_Providers_PartialRefundPercent DEFAULT 50;");
    // Refund history (customer, venue and Super Admin all see it)
    db.Database.ExecuteSqlRaw(
        "IF OBJECT_ID('Refunds') IS NULL BEGIN " +
        "CREATE TABLE Refunds (" +
        "Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_Refunds PRIMARY KEY, " +
        "BookingId int NOT NULL CONSTRAINT FK_Refunds_Bookings_BookingId REFERENCES Bookings(Id), " +
        "PaymentId int NULL CONSTRAINT FK_Refunds_Payments_PaymentId REFERENCES Payments(Id), " +
        "Amount decimal(18,2) NOT NULL, CurrencyCode nvarchar(10) NOT NULL, [Percent] decimal(18,2) NOT NULL, " +
        "Status nvarchar(20) NOT NULL, InitiatedBy nvarchar(20) NOT NULL, InitiatedByUserId int NULL, " +
        "Reason nvarchar(500) NOT NULL, GatewayRefundId nvarchar(50) NULL, FailureReason nvarchar(500) NULL, " +
        "CreatedAt datetime2 NOT NULL, ProcessedAt datetime2 NULL); " +
        "CREATE INDEX IX_Refunds_BookingId ON Refunds(BookingId); " +
        "CREATE INDEX IX_Refunds_PaymentId ON Refunds(PaymentId); " +
        "CREATE INDEX IX_Refunds_GatewayRefundId ON Refunds(GatewayRefundId); END");
    // Payouts from X-Zone to venues of their share of the online booking money
    db.Database.ExecuteSqlRaw(
        "IF OBJECT_ID('ProviderSettlements') IS NULL BEGIN " +
        "CREATE TABLE ProviderSettlements (" +
        "Id int IDENTITY(1,1) NOT NULL CONSTRAINT PK_ProviderSettlements PRIMARY KEY, " +
        "ProviderId int NOT NULL CONSTRAINT FK_ProviderSettlements_Providers_ProviderId REFERENCES Providers(Id), " +
        "Amount decimal(18,2) NOT NULL, CurrencyCode nvarchar(10) NOT NULL, Reference nvarchar(100) NOT NULL, " +
        "Note nvarchar(500) NULL, PaidAt datetime2 NOT NULL, CreatedByUserId int NULL); " +
        "CREATE INDEX IX_ProviderSettlements_ProviderId ON ProviderSettlements(ProviderId); END");
    // Demo accounts, venues and bookings only on a developer machine; the live site gets master data + one admin
    DbSeeder.Seed(db, app.Environment.ContentRootPath, includeDemoData: app.Environment.IsDevelopment());
    // Razorpay keys saved on the website win over the settings file
    if (db.PlatformSettings.AsNoTracking().FirstOrDefault() is { } ps)
    {
        app.Services.GetRequiredService<RazorpayService>().UseSaved(ps.RazorpayKeyId, ps.RazorpayKeySecret, ps.RazorpayWebhookSecret);
        // email and SMS / WhatsApp settings saved under Admin > Integrations win over the settings file too
        app.Services.GetRequiredService<EmailService>().UseSaved(ps);
        app.Services.GetRequiredService<TwilioService>().UseSaved(ps);
    }
}
catch (Exception ex)
{
    app.Logger.LogCritical(
        ex,
        "Database initialisation failed - check ConnectionStrings:SqlServer in appsettings.Production.json");
}

if (jwtKey.Note != null) app.Logger.LogWarning("{Note}", jwtKey.Note);

// Swagger lists every endpoint, so the live site only shows it when "Swagger:Enabled" is true
var swaggerOn = app.Environment.IsDevelopment() || config.GetValue<bool>("Swagger:Enabled");
if (swaggerOn)
{
    app.UseSwagger();
    app.UseSwaggerUI(c => c.SwaggerEndpoint("/swagger/v1/swagger.json", "X-Zone API v1"));
}

app.UseRateLimiter();

// Verification documents are private: only the provider and admins open them, through the API
app.Use(async (ctx, next) =>
{
    if (ctx.Request.Path.StartsWithSegments("/uploads/documents"))
    {
        ctx.Response.StatusCode = StatusCodes.Status404NotFound;
        return;
    }
    await next();
});

// Serve uploaded photos / videos from wwwroot/uploads
var uploadsPath = Path.Combine(app.Environment.ContentRootPath, "wwwroot", "uploads");
Directory.CreateDirectory(uploadsPath);
app.UseStaticFiles(new StaticFileOptions
{
    FileProvider = new PhysicalFileProvider(uploadsPath),
    RequestPath = "/uploads",
    // browsers must not guess a different file type (e.g. run an "image" as a page)
    OnPrepareResponse = c => c.Context.Response.Headers["X-Content-Type-Options"] = "nosniff",
});


app.UseAuthentication();

// An account still on a published demo password may only set a new password (and read its notifications)
app.Use(async (ctx, next) =>
{
    if (ctx.Items.ContainsKey("MustChangePassword"))
    {
        var path = ctx.Request.Path;
        var allowed = path.StartsWithSegments("/api/auth") || path.StartsWithSegments("/api/push") ||
                      (HttpMethods.IsGet(ctx.Request.Method) && path.StartsWithSegments("/api/notifications"));
        if (!allowed)
        {
            ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
            await ctx.Response.WriteAsJsonAsync(new
            {
                message = "Please set a new password first. Your account still uses a demo password.",
                code = "PASSWORD_CHANGE_REQUIRED",
            });
            return;
        }
    }
    await next();
});

app.UseAuthorization();
app.MapControllers();
app.MapGet("/", () => swaggerOn ? Results.Redirect("/swagger") : Results.Ok(new { status = "X-Zone API is running" }));

// Public switches the web app needs before sign-in (e.g. whether the demo card payment is offered)
// cardPayments: the old demo card form is gone (bookings are paid with Razorpay); kept false for older app versions
app.MapGet("/api/config", (RazorpayService rzp) => Results.Ok(new { cardPayments = false, razorpay = rzp.Enabled }));

// Deployment check: open https://<api-host>/api/health in a browser
app.MapGet("/api/health", async (AppDbContext db, CancellationToken ct) =>
{
    bool dbOk;
    try { dbOk = await db.Database.CanConnectAsync(ct); }
    catch { dbOk = false; }
    return Results.Ok(new { status = "running", database = dbOk ? "connected" : "NOT reachable", time = DateTime.UtcNow });
});


// Razorpay (plan payments): say in the log whether it is on and whether the keys work
{
    var rzp = app.Services.GetRequiredService<RazorpayService>();
    var rzpLog = app.Services.GetRequiredService<ILogger<RazorpayService>>();
    if (!rzp.Enabled) rzpLog.LogWarning("Razorpay is OFF: Super Admin > Plan payments > Razorpay: enter the Key ID and Key Secret (or set Razorpay:KeyId / KeySecret in appsettings.Production.json). Plans are paid by UPI / bank transfer with a receipt.");
    else _ = Task.Run(async () =>
    {
        if (await rzp.CheckKeysAsync(CancellationToken.None))
            rzpLog.LogInformation("Razorpay is on ({Mode} key from the {Source}), webhook {Webhook}.", rzp.IsLive ? "LIVE" : "TEST", rzp.KeySource, rzp.WebhookEnabled ? "on" : "off (set Razorpay:WebhookSecret)");
    });
}

app.Run();
