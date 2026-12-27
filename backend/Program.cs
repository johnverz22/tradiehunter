using FixoApi.Data;
using FixoApi.Hubs;
using FixoApi.Models;
using FixoApi.Services;
using FixoApi.Validators;
using FluentValidation;
using FirebaseAdmin;
using Google.Apis.Auth.OAuth2;
using Hangfire;
using Hangfire.Redis.StackExchange;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using StackExchange.Redis;
using System.Text;

var builder = WebApplication.CreateBuilder(args);

// ── Firebase Admin SDK ───────────────────────────────────────────────────────
FirebaseApp.Create(new AppOptions
{
    Credential = GoogleCredential.GetApplicationDefault(),
    ProjectId  = builder.Configuration["Firebase:ProjectId"]
                 ?? Environment.GetEnvironmentVariable("FIREBASE_PROJECT_ID")
                 ?? throw new InvalidOperationException(
                     "Firebase ProjectId is not configured. " +
                     "Set Firebase:ProjectId in appsettings.json or FIREBASE_PROJECT_ID env var.")
});

// ── ASP.NET Core services ────────────────────────────────────────────────────

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddMemoryCache();
builder.Services.AddSingleton<HubConnectionRegistry>();
builder.Services.AddSingleton<ChatRateLimiter>();
builder.Services.AddScoped<JobGroupPruner>();
builder.Services.AddSingleton<UserSessionValidator>();
builder.Services.AddScoped<StaffSignInCodes>(); // P3.4
builder.Services.AddHttpClient<IBreachedPasswordCheck, PwnedPasswordsCheck>(client =>
{
    client.BaseAddress = new Uri("https://api.pwnedpasswords.com/");
    client.Timeout = TimeSpan.FromSeconds(5);
    client.DefaultRequestHeaders.UserAgent.ParseAdd("TradieHunter");
});
builder.Services.AddSwaggerGen();
builder.Services.Configure<FixoApi.Options.AddressResolutionOptions>(builder.Configuration.GetSection("AddressResolution"));
builder.Services.AddHttpClient<LinzAddressResolver>(client =>
{
    client.Timeout = TimeSpan.FromSeconds(10);
    client.MaxResponseContentBufferSize = 1024 * 1024;
}).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false })
  .RemoveAllLoggers();
builder.Services.AddScoped<IAddressResolver>(services =>
    builder.Configuration.GetValue<string>("AddressResolution:Provider", "Linz") switch
    {
        "Linz" => services.GetRequiredService<LinzAddressResolver>(),
        _ => throw new InvalidOperationException("Unsupported address resolution provider.")
    });
builder.Services.AddSingleton<AuthThrottle>();
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.OnRejected = async (context, ct) =>
        await context.HttpContext.Response.WriteAsJsonAsync(
            new { message = "Too many requests. Please wait before trying again." }, ct);

    // BE-07: per caller, per minute. Anonymous auth calls are keyed by IP, uploads by user.
    void AddPerMinute(string policy, string setting, int fallback)
    {
        var permits = Math.Max(1, builder.Configuration.GetValue($"RateLimits:{setting}", fallback));
        options.AddPolicy(policy, context =>
            System.Threading.RateLimiting.RateLimitPartition.GetFixedWindowLimiter(
                context.User.FindFirst("sub")?.Value
                    ?? context.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value
                    ?? context.Connection.RemoteIpAddress?.ToString()
                    ?? "anonymous",
                _ => new System.Threading.RateLimiting.FixedWindowRateLimiterOptions
                {
                    PermitLimit = permits,
                    Window = TimeSpan.FromMinutes(1),
                    QueueLimit = 0
                }));
    }
    AddPerMinute("auth", "AuthPerMinute", 20);
    AddPerMinute("auth-refresh", "RefreshPerMinute", 60);
    AddPerMinute("uploads", "UploadsPerMinute", 20);

    options.AddPolicy("address-search", context =>
        System.Threading.RateLimiting.RateLimitPartition.GetFixedWindowLimiter(
            context.User.FindFirst("sub")?.Value ?? context.Connection.RemoteIpAddress?.ToString() ?? "anonymous",
            _ => new System.Threading.RateLimiting.FixedWindowRateLimiterOptions
            {
                PermitLimit = 30,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0
            }));
});
builder.Services.Configure<LocaleOptions>(builder.Configuration.GetSection("Locale"));
builder.Services.Configure<PaymentOptions>(builder.Configuration.GetSection("PaymentInstructions"));

builder.Services.AddDbContext<FixoDbContext>(options =>
{
    var connString = builder.Configuration.GetConnectionString("DefaultConnection");
    options.UseNpgsql(connString, o => o.UseNetTopologySuite());
});

builder.Services.AddIdentity<ApplicationUser, IdentityRole>(options =>
{
    options.SignIn.RequireConfirmedAccount = false;
    options.User.RequireUniqueEmail = true;
    options.Password.RequireDigit = true;
    options.Password.RequiredLength = 8;
    options.Password.RequireNonAlphanumeric = true;
    options.Password.RequireUppercase = true;
    options.Password.RequireLowercase = true;
    options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(5);
    options.Lockout.MaxFailedAccessAttempts = 5;
    options.Lockout.AllowedForNewUsers = true;
})
.AddEntityFrameworkStores<FixoDbContext>()
.AddSignInManager<SignInManager<ApplicationUser>>()
.AddDefaultTokenProviders();

// Q4 (EMAIL-TEMPLATE-REVISION-PLAN §9): staff-invite tokens are valid for
// 24 hours — the invite email's copy states this, so the token must honour it.
builder.Services.Configure<DataProtectionTokenProviderOptions>(options =>
{
    options.TokenLifespan = TimeSpan.FromHours(24);
});

var jwtConfig = builder.Configuration.GetSection("Jwt");
var secret = jwtConfig["Secret"];
if (string.IsNullOrWhiteSpace(secret))
    throw new ArgumentNullException("Jwt:Secret", "JWT Secret must be provided in configuration or environment.");
if (Encoding.UTF8.GetByteCount(secret) < 32 || secret.StartsWith("GOCSPX-", StringComparison.Ordinal))
    throw new InvalidOperationException("Jwt:Secret must be at least 32 bytes and must not use a GOCSPX- OAuth secret.");

// Over plain http (local dev / Playwright e2e) browsers refuse to store a
// `Secure` + `__Host-` prefixed cookie at all, so in Development we fall
// back to a plain name and SameAsRequest. Production keeps the hardened
// cookie. If you rename, update the QA docs that mention __Host-th-admin.
var adminCookieName = builder.Environment.IsDevelopment() ? "th-admin" : "__Host-th-admin";

builder.Services.AddAuthentication(options =>
{
    // The default scheme is still JWT Bearer so mobile continues to work
    // without specifying a scheme in the [Authorize] attribute.
    options.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
    options.DefaultChallengeScheme    = JwtBearerDefaults.AuthenticationScheme;
})
.AddCookie("AdminCookie", options =>
{
    var isDev = builder.Environment.IsDevelopment();
    options.Cookie.Name        = adminCookieName;
    options.Cookie.HttpOnly    = true;
    options.Cookie.SecurePolicy = isDev ? CookieSecurePolicy.SameAsRequest
                                        : CookieSecurePolicy.Always;
    options.Cookie.SameSite    = SameSiteMode.Strict;
    options.ExpireTimeSpan     = TimeSpan.FromHours(8);
    options.SlidingExpiration  = true;
    options.Events.OnRedirectToLogin = ctx =>
    {
        ctx.Response.StatusCode = 401;
        return Task.CompletedTask;
    };
    options.Events.OnValidatePrincipal = async ctx =>
    {
        var validator = ctx.HttpContext.RequestServices.GetRequiredService<UserSessionValidator>();
        // P3.4: cookies issued before the emailed code existed are refused too.
        if (!StaffSession.SignedInWithCode(ctx.Principal)
            || !await validator.IsSessionValidAsync(ctx.Principal, ctx.HttpContext.RequestAborted))
        {
            ctx.RejectPrincipal();
            await ctx.HttpContext.SignOutAsync("AdminCookie");
        }
    };
})
.AddJwtBearer(options =>
{
    options.RequireHttpsMetadata = !builder.Environment.IsDevelopment();
    options.SaveToken = true;
    // P9-15: prevent middleware from remapping standard JWT claim names
    // (e.g. "sub" → nameidentifier) so claims are read exactly as issued.
    options.MapInboundClaims = false;
    options.TokenValidationParameters = new TokenValidationParameters
    {
        ValidateIssuer           = true,
        ValidateAudience         = true,
        ValidateLifetime         = true,
        ValidateIssuerSigningKey = true,
        ValidIssuer              = jwtConfig["Issuer"],
        ValidAudience            = jwtConfig["Audience"],
        IssuerSigningKey         = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(secret)),
        // RFC 8725: explicitly require a signature — rejects alg:none regardless
        // of library default behaviour (P9-13).
        RequireSignedTokens      = true,
        // RFC 8725: require exp claim — tokens without exp would be treated as eternal.
        RequireExpirationTime    = true,
        // RFC 8725 / OWASP: reduce clock-skew from the 5-minute default to 30 s.
        // Limits replay of just-expired tokens. OTP codes have a separate
        // 10-minute lifetime and are unaffected by JWT clock skew.
        ClockSkew                = TimeSpan.FromSeconds(30),
        // P9-13: pin the signing algorithm — rejects alg:none and prevents
        // HMAC↔RSA confusion attacks. Migration path: when a dedicated auth server
        // is adopted, switch IssuerSigningKey to a JsonWebKeySet from the issuer's
        // jwks_uri and update ValidAlgorithms to ["RS256"] or ["ES256"].
        // Note: Microsoft.IdentityModel.Tokens does NOT honour jwk/jku/x5u header
        // injection by default — verify this remains true on each library upgrade.
        ValidAlgorithms          = [SecurityAlgorithms.HmacSha256],
        // P9-15: because MapInboundClaims=false the middleware no longer maps
        // the short "role" claim to ClaimTypes.Role. Explicitly declare the
        // role claim type so RequireRole() and User.IsInRole() still work.
        RoleClaimType            = "role",
        NameClaimType            = "unique_name",
    };

    // Allow SignalR to receive the JWT from the query string (WebSocket doesn't support headers).
    options.Events = new JwtBearerEvents
    {
        OnMessageReceived = context =>
        {
            var accessToken = context.Request.Query["access_token"];
            var path = context.HttpContext.Request.Path;
            if (!string.IsNullOrEmpty(accessToken) && path.StartsWithSegments("/hubs"))
                context.Token = accessToken;
            return Task.CompletedTask;
        },
        OnTokenValidated = async context =>
        {
            var validator = context.HttpContext.RequestServices.GetRequiredService<UserSessionValidator>();
            if (!await validator.IsSessionValidAsync(context.Principal, context.HttpContext.RequestAborted))
                context.Fail("Account is inactive, locked, or role has changed.");
            else if (!StaffSession.AllowsApiTokens(builder.Configuration)
                && (context.Principal!.IsInRole("Staff") || context.Principal.IsInRole("Superadmin")))
                context.Fail("Staff accounts sign in on the admin website.");
        }
    };
});

builder.Services.AddAuthorization(options =>
{
    // P0-02: Staff covers support/admin users; Superadmin additionally
    // manages staff invites and platform settings.
    options.AddPolicy("RequireStaffRole", policy => policy
        .AddAuthenticationSchemes("AdminCookie", JwtBearerDefaults.AuthenticationScheme)
        .RequireRole("Staff", "Superadmin"));

    options.AddPolicy("RequireSuperadminRole", policy => policy
        .AddAuthenticationSchemes("AdminCookie", JwtBearerDefaults.AuthenticationScheme)
        .RequireRole("Superadmin"));
});
builder.Services.AddControllers();

// ── CORS (admin web + local dev origins) ─────────────────────────────────────
// Browser clients (Vite dev on :5173, docker web on :3000) call the API
// cross-origin, so preflight must succeed. Origins are configurable via
// Cors:AllowedOrigins (e.g. Cors__AllowedOrigins__0 env var).
var corsOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>()
    ?? ["http://localhost:3000", "http://localhost:5173"];
builder.Services.AddCors(options =>
{
    options.AddPolicy("WebClients", policy =>
    {
        policy.WithOrigins(corsOrigins)
              .AllowAnyHeader()
              .AllowAnyMethod()
              .AllowCredentials(); // required for cookies cross-origin in dev
    });
});

// ── SignalR ──────────────────────────────────────────────────────────────────
builder.Services.AddSignalR();
// Hubs resolve user identity from the JWT "sub" claim — required because
// MapInboundClaims=false leaves ClaimTypes.NameIdentifier unpopulated.
builder.Services.AddSingleton<Microsoft.AspNetCore.SignalR.IUserIdProvider,
    FixoApi.Hubs.SubClaimUserIdProvider>();

// ── Azure Blob / Azurite ─────────────────────────────────────────────────────
// The service builds its own BlobServiceClient from the AzureBlob config
// section (Azurite locally, Azure Blob Storage in production) and creates
// containers lazily on first use — no init container needed. Registered
// below with the other scoped services.

// ── Redis (SignalR backplane + Hangfire storage) ─────────────────────────────
var redisConn = builder.Configuration.GetConnectionString("Redis");
IConnectionMultiplexer? redis = null;
if (!string.IsNullOrEmpty(redisConn))
{
    redis = ConnectionMultiplexer.Connect(redisConn);
    builder.Services.AddSingleton<IConnectionMultiplexer>(redis);
}

// ── Hangfire (M4-09) ─────────────────────────────────────────────────────────
if (redis != null)
{
    builder.Services.AddHangfire(config =>
    {
        config.UseRedisStorage(redis, new RedisStorageOptions
        {
            Prefix = "th:hangfire:",
        });
    });
    builder.Services.AddHangfireServer();
}
else
{
    // Fallback: Hangfire still registered but without persistent storage.
    // Redis is always expected in production (docker-compose.yml).
    builder.Services.AddHangfire(config =>
        config.UseSimpleAssemblyNameTypeSerializer()
              .UseRecommendedSerializerSettings());
    builder.Services.AddHangfireServer();
}

// ── Scoped / singleton services ──────────────────────────────────────────────
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<TokenService>();
builder.Services.AddScoped<IAuditLogService, AuditLogService>();
builder.Services.AddScoped<IProfileService, ProfileService>();
builder.Services.AddScoped<ITradiePresenceService, TradiePresenceService>();
builder.Services.AddScoped<IJobRepository, JobRepository>();
builder.Services.AddScoped<IJobService, JobService>();
builder.Services.AddScoped<IMatchingService, MatchingService>();
builder.Services.AddScoped<IBlobStorageService, AzureBlobStorageService>();
builder.Services.AddScoped<IPhotoUrlSigner, PhotoUrlSigner>(); // §4: signed photo URLs
builder.Services.AddScoped<IChatService, ChatService>();
builder.Services.AddScoped<IJobStatusService, JobStatusService>();
builder.Services.AddScoped<IReviewService, ReviewService>();
builder.Services.AddScoped<IScheduleService, ScheduleService>();
builder.Services.AddScoped<ScheduleReminderService>();
builder.Services.AddScoped<IAdminService, AdminService>();
builder.Services.AddScoped<IApplicationReviewService, ApplicationReviewService>();
builder.Services.AddScoped<IPlatformSettings, PlatformSettings>();
builder.Services.AddScoped<IPaymentSettings, PaymentSettings>();
builder.Services.AddScoped<IVerificationSettings, VerificationSettings>();
builder.Services.AddScoped<ICredentialCheckService, CredentialCheckService>(); // P14 C3.2
builder.Services.AddScoped<ICompletionFeedbackService, CompletionFeedbackService>(); // P14 R4.2
builder.Services.AddScoped<IWarningService, WarningService>(); // P14 W5.3
builder.Services.AddScoped<ICancellationFeeService, CancellationFeeService>();
builder.Services.AddScoped<IDisputeService, DisputeService>();
builder.Services.AddScoped<IAccountFlagService, AccountFlagService>();

// ── v1.7 (P12-27): job-flow feature flag — 1 = legacy, 2 = pay-at-completion ──
builder.Services.Configure<FixoApi.Options.JobFlowOptions>(builder.Configuration.GetSection("JobFlow"));

// v1.7 (P12-08): direct requests to a chosen tradie, with rate snapshot.
builder.Services.AddScoped<FixoApi.Services.OfferService>();

// v1.7 (P12-17): on-demand price adjustments.
builder.Services.AddScoped<FixoApi.Services.AdjustmentService>();

// v1.7 (P12-23): project quotes.
builder.Services.AddScoped<FixoApi.Services.QuoteService>();
// Plan 10 (Q7.4): tradie available-jobs board.
builder.Services.AddScoped<FixoApi.Services.AvailableJobsService>();

// ── Email templates & sending (EMAIL-TEMPLATE-REVISION-PLAN §4/§5) ───────────
builder.Services.Configure<FixoApi.Options.EmailSenderOptions>(builder.Configuration.GetSection("EmailSender"));
builder.Services.AddSingleton<FixoApi.Email.EmailTemplateRenderer>();
builder.Services.AddSingleton<FixoApi.Email.IEmailMetrics, FixoApi.Email.EmailMetrics>();
builder.Services.AddScoped<SmtpEmailSender>();
builder.Services.AddScoped<IEmailSender>(sp =>
    sp.GetRequiredService<IOptions<FixoApi.Options.EmailSenderOptions>>().Value.OtpOnly
        ? new OtpOnlyEmailSender(
            sp.GetRequiredService<SmtpEmailSender>(),
            sp.GetRequiredService<ILogger<OtpOnlyEmailSender>>())
        : sp.GetRequiredService<SmtpEmailSender>());
builder.Services.AddScoped<INotificationService, NotificationService>();
builder.Services.AddScoped<IStaffRecipientResolver, StaffRecipientResolver>();
builder.Services.AddSingleton<INotificationDeduplicator, InMemoryNotificationDeduplicator>();

// ── Payments (P4-02, P4-03, P10-03) ──────────────────────────────────────────
// The provider is the seam a real gateway drops into later; swapping
// ManualReceiptProvider for a PSP implementation is the only change needed.
builder.Services.AddScoped<IPaymentProvider, ManualReceiptProvider>();
builder.Services.AddScoped<IPaymentService, PaymentService>();
builder.Services.AddScoped<IDirectPaymentService, DirectPaymentService>(); // P13 R3.2
builder.Services.AddScoped<IAdminOpenItemsService, AdminOpenItemsService>(); // P13 W7.3
builder.Services.AddScoped<IFeeStatementService, FeeStatementService>(); // P13 F5.2 to F5.5

builder.Services.Configure<FixoApi.Options.PayoutOptions>(builder.Configuration.GetSection("PayoutOptions"));
builder.Services.Configure<FixoApi.Options.BrandOptions>(builder.Configuration.GetSection("Brand"));
builder.Services.AddScoped<FixoApi.Services.Payout.IPayoutService, FixoApi.Services.Payout.PayoutService>();
builder.Services.AddScoped<FixoApi.Services.Payout.TradieEarningsService>();

// P3-04: Hangfire offer-timeout job. Registered as scoped so Hangfire's
// DI activator can resolve FixoDbContext + IMatchingService per invocation.
builder.Services.AddScoped<FixoApi.Jobs.OfferTimeoutJob>();

// P3-03: starts the sequential matching run in its own scope (a scoped
// DbContext cannot outlive the request that would have triggered it inline).
builder.Services.AddScoped<FixoApi.Jobs.SendOfferJob>();
builder.Services.AddScoped<FixoApi.Jobs.MatchingHoldExpiryJob>(); // 13b R3

// P4-06: expires a job whose manual payment was never verified. Armed by
// IJobStatusService whenever a job enters AwaitingPayment.
builder.Services.AddScoped<FixoApi.Jobs.PaymentExpiryJob>();
builder.Services.AddScoped<FixoApi.Jobs.PaymentReminderJob>();

builder.Services.AddScoped<FixoApi.Jobs.PayoutBatchJob>();
builder.Services.AddScoped<FixoApi.Jobs.RevealReviewsJob>();
builder.Services.AddScoped<FixoApi.Jobs.PaymentSlaJob>();
builder.Services.Configure<FixoApi.Options.DataRetentionOptions>(builder.Configuration.GetSection("DataRetention"));
builder.Services.AddScoped<FixoApi.Jobs.DataRetentionJob>(); // P11
builder.Services.AddScoped<FixoApi.Jobs.DirectReceiptAutoConfirmJob>(); // P13 R3.7
builder.Services.AddScoped<FixoApi.Jobs.FeeStatementJob>(); // P13 F5.2
builder.Services.AddScoped<FixoApi.Jobs.FeeReminderJob>(); // P13 Z6.1
builder.Services.AddScoped<FixoApi.Jobs.LicenceExpiryJob>(); // 13b A6
builder.Services.AddScoped<FixoApi.Jobs.CredentialCheckReminderJob>(); // P14 C3.5

// v1.7 (P12-18): expires stale pending price adjustments.
builder.Services.AddScoped<FixoApi.Jobs.AdjustmentExpiryJob>();
builder.Services.AddScoped<FixoApi.Jobs.AdjustmentReminderJob>();
builder.Services.AddScoped<FixoApi.Jobs.EmailBounceReportJob>();

// Admin seed — creates the default admin user on first startup if it doesn't exist.
builder.Services.AddHostedService<FixoApi.Services.BankAccountEncryptionStartup>(); // BE-18
builder.Services.AddHostedService<AdminSeedService>();
builder.Services.AddHostedService<DeclaredVerificationStartup>(); // P14 E2.4

// P8-05: expires Requested jobs left untouched past the threshold.
builder.Services.AddHostedService<ExpirationWorker>();

// Demo seed — creates homeowner@tradiehunter.nz + tradie@tradiehunter.nz with rich dummy data for UI demos.
// Controlled by DemoSeed:Enabled in appsettings.json (auto-enabled in Development).
builder.Services.AddHostedService<DemoSeedService>();

// PushNotificationService is a thin wrapper around FirebaseMessaging.DefaultInstance —
// safe as singleton because FirebaseMessaging is thread-safe.
builder.Services.AddSingleton<PushNotificationService>();
builder.Services.AddSingleton<IPushSender>(sp => sp.GetRequiredService<PushNotificationService>());

builder.Services.AddValidatorsFromAssemblyContaining<RegisterRequestValidator>();

// ── Proxy, host and key hardening (BE-15) ────────────────────────────────────
// Forwarded headers are read only from the proxies named in configuration.
var knownProxies = builder.Configuration.GetSection("ForwardedHeaders:KnownProxies").Get<string[]>() ?? [];
var knownNetworks = builder.Configuration.GetSection("ForwardedHeaders:KnownNetworks").Get<string[]>() ?? [];
var trustProxy = knownProxies.Length > 0 || knownNetworks.Length > 0;
if (trustProxy)
{
    builder.Services.Configure<ForwardedHeadersOptions>(options =>
    {
        options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
        options.KnownProxies.Clear();
        options.KnownIPNetworks.Clear();
        foreach (var proxy in knownProxies)
            options.KnownProxies.Add(System.Net.IPAddress.Parse(proxy));
        foreach (var network in knownNetworks)
            options.KnownIPNetworks.Add(System.Net.IPNetwork.Parse(network));
    });
}

builder.Services.AddHsts(options => options.MaxAge = TimeSpan.FromDays(365));

// Without a persisted key ring a restart invalidates admin cookies and invite tokens.
var keysPath = builder.Configuration["DataProtection:KeysPath"];
var dataProtection = builder.Services.AddDataProtection().SetApplicationName("TradieHunter");
if (!string.IsNullOrWhiteSpace(keysPath))
    dataProtection.PersistKeysToFileSystem(new DirectoryInfo(keysPath));

if (!builder.Environment.IsDevelopment())
{
    var allowedHosts = builder.Configuration["AllowedHosts"];
    if (string.IsNullOrWhiteSpace(allowedHosts) || allowedHosts.Split(';').Contains("*"))
        throw new InvalidOperationException("Set AllowedHosts to the real host names outside Development.");
    if (string.IsNullOrWhiteSpace(keysPath))
        throw new InvalidOperationException("Set DataProtection:KeysPath to a persistent directory outside Development.");
}

// ── Middleware pipeline ──────────────────────────────────────────────────────
// Credentials not yet linked to a service keep counting by licence board while this is on.
LicenceRules.LegacyFallbackEnabled = builder.Configuration.GetValue("Matching:LegacyLicenceFallback", true);

var app = builder.Build();

// BE-18: both must be set before anything reads the database or issues a code.
FixoApi.Data.BankAccountCipher.Configure(
    app.Services.GetRequiredService<IDataProtectionProvider>(), app.Logger);
OtpHasher.Configure(app.Configuration["Security:OtpPepper"], secret);

if (!app.Environment.IsDevelopment() && builder.Configuration.GetValue<bool>("DemoSeed:Enabled"))
    throw new InvalidOperationException("DemoSeed:Enabled cannot be true outside Development.");
if (!app.Environment.IsDevelopment() && StaffSession.AllowsApiTokens(builder.Configuration))
    throw new InvalidOperationException("StaffSignIn:AllowApiTokens cannot be true outside Development.");

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

if (trustProxy)
    app.UseForwardedHeaders();

if (!app.Environment.IsDevelopment())
    app.UseHsts();

app.Use(async (context, next) =>
{
    var headers = context.Response.Headers;
    // API responses load nothing. Swagger, Hangfire and the email preview are pages and need more.
    var path = context.Request.Path;
    headers.ContentSecurityPolicy =
        path.StartsWithSegments("/api") && !path.StartsWithSegments("/api/admin/email-preview")
            ? "default-src 'none'; frame-ancestors 'none'"
            : "default-src 'self'; script-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' blob: data:; connect-src 'self' wss:; frame-ancestors 'none';";
    headers.XContentTypeOptions = "nosniff";
    headers.XFrameOptions = "DENY";
    headers["Referrer-Policy"] = "no-referrer";
    headers["Permissions-Policy"] = "camera=(), microphone=(), geolocation=()";
    await next();
});

app.UseHttpsRedirection();
app.UseCors("WebClients");
app.UseAuthentication();
app.UseAuthorization();
app.UseMiddleware<FixoApi.Middleware.CookieCsrfMiddleware>(adminCookieName);
app.UseMiddleware<FixoApi.Middleware.HubOriginMiddleware>((object)corsOrigins);
app.UseRateLimiter();
app.UseMiddleware<FixoApi.Middleware.ConcurrencyConflictMiddleware>();
app.MapControllers();

// Dev convenience: serve the email header mark over HTTP so Brand:EmailLogoUrl
// can point mail clients (and the MailHog HTML preview, which cannot parse
// nested multipart/related) at it instead of the cid:th-mark attachment.
app.MapGet("/email-assets/th-mark.png", () =>
    Results.File(FixoApi.Email.EmailAssets.Mark, "image/png"));

// SignalR hub endpoints.
app.MapHub<JobHub>("/hubs/jobs");
app.MapHub<ChatHub>("/hubs/chat");

// Hangfire dashboard — requires Superadmin auth in all environments (P9-09).
app.UseHangfireDashboard("/hangfire", new DashboardOptions
{
    // Empty replaces the default local-requests-only filter.
    Authorization = [],
    AsyncAuthorization = [new FixoApi.Filters.HangfireDashboardAuthorizationFilter()]
});

// ── Recurring Hangfire jobs ──────────────────────────────────────────────────
// Must be registered AFTER builder.Build() so JobStorage.Current is initialized.
var payoutOptions = app.Services.GetRequiredService<IConfiguration>()
    .GetSection("PayoutOptions").Get<FixoApi.Options.PayoutOptions>() ?? new FixoApi.Options.PayoutOptions();

RecurringJob.AddOrUpdate<FixoApi.Jobs.PayoutBatchJob>(
    "payout-batch-job",
    j => j.ExecuteAsync(),
    payoutOptions.PayoutBatchCron);

RecurringJob.AddOrUpdate<FixoApi.Jobs.RevealReviewsJob>(
    "reveal-reviews-job",
    j => j.ExecuteAsync(),
    "*/5 * * * *"); // Every 5 minutes

RecurringJob.AddOrUpdate<FixoApi.Jobs.PaymentSlaJob>(
    "payment-sla-job",
    j => j.ExecuteAsync(),
    "*/15 * * * *"); // Every 15 minutes

RecurringJob.AddOrUpdate<FixoApi.Jobs.DirectReceiptAutoConfirmJob>(
    "direct-receipt-auto-confirm-job",
    j => j.ExecuteAsync(),
    "*/15 * * * *"); // P13 R3.7: every 15 minutes; a no-op while no Direct receipts are waiting

RecurringJob.AddOrUpdate<FixoApi.Jobs.FeeStatementJob>(
    "fee-statement-job",
    j => j.ExecuteAsync(),
    "0 2 * * *"); // P13 F5.2: daily at 02:00 UTC; it only closes a period on Fees.PeriodDay, and always sweeps overdue

RecurringJob.AddOrUpdate<FixoApi.Jobs.FeeReminderJob>(
    "fee-reminder-job",
    j => j.ExecuteAsync(),
    "30 * * * *"); // P13 Z6.1: hourly; a no-op while nothing is due

RecurringJob.AddOrUpdate<FixoApi.Jobs.DataRetentionJob>(
    "data-retention-purge-job",
    j => j.PurgeAsync(CancellationToken.None),
    "0 15 * * *"); // P11: daily; a dry run until DataRetention:Enabled is true

RecurringJob.AddOrUpdate<FixoApi.Jobs.DataRetentionJob>(
    "data-retention-inactive-review-job",
    j => j.ReviewInactiveAccountsAsync(CancellationToken.None),
    "30 15 1 * *"); // P11: monthly

RecurringJob.AddOrUpdate<FixoApi.Jobs.LicenceExpiryJob>(
    "licence-expiry-job",
    j => j.ExecuteAsync(CancellationToken.None),
    "0 19 * * *"); // Daily at 19:00 UTC (early morning in NZ)

RecurringJob.AddOrUpdate<FixoApi.Jobs.CredentialCheckReminderJob>(
    "credential-check-reminder-job",
    j => j.ExecuteAsync(CancellationToken.None),
    "*/15 * * * *"); // P14 C3.5: the interval itself is the Verification.CheckReminderHours setting

RecurringJob.AddOrUpdate<FixoApi.Jobs.EmailBounceReportJob>(
    "email-bounce-report-job",
    j => j.ExecuteAsync(CancellationToken.None),
    "0 6 * * 1"); // Every Monday at 06:00

app.Run();
