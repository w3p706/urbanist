using System.Security.Claims;
using System.Text;
using System.Text.Json;
using EaTool.Api.Contracts;
using EaTool.Api.Data;
using EaTool.Api.Domain;
using EaTool.Api.Hubs;
using EaTool.Api.Services;
using EaTool.Api.Services.Ai;
using EaTool.Api.Services.Analysis;
using EaTool.Api.Services.Dashboard;
using EaTool.Api.Services.Email;
using EaTool.Api.Services.Governance;
using EaTool.Api.Services.Inbox;
using EaTool.Api.Services.Mcp;
using EaTool.Api.Services.Portfolio;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;

var builder = WebApplication.CreateBuilder(args);

var connectionString = builder.Configuration.GetConnectionString("DefaultConnection")
    ?? "Host=localhost;Port=5432;Database=eatool;Username=eatool;Password=eatool";

builder.Services.AddDbContext<EaToolDbContext>(options =>
    options.UseNpgsql(connectionString));

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddScoped<IPasswordHasher<AppUser>, PasswordHasher<AppUser>>();
builder.Services.AddScoped<JwtTokenService>();
builder.Services.AddScoped<ProjectAccessService>();
builder.Services.AddScoped<WorkspaceCatalogService>();
builder.Services.AddScoped<ProjectCreationService>();
builder.Services.AddScoped<TeamInvitationService>();
builder.Services.AddSingleton<PresenceTracker>();
builder.Services.AddScoped<CollaborationNotifier>();
builder.Services.AddScoped<ModelImportService>();
builder.Services.AddScoped<ModelExportService>();
builder.Services.AddScoped<PortfolioService>();
builder.Services.AddScoped<ModelAnalysisService>();
builder.Services.AddScoped<OwnershipService>();
builder.Services.AddScoped<EntityQualityService>();
builder.Services.AddScoped<SynchronizationPointService>();
builder.Services.AddScoped<InboxService>();
builder.Services.AddMemoryCache();
builder.Services.AddScoped<TenantDashboardService>();
builder.Services.AddHostedService<InboxCleanupWorker>();
builder.Services.AddHttpClient();
builder.Services.Configure<AiOptions>(builder.Configuration.GetSection(AiOptions.SectionName));
builder.Services.AddSingleton<AiSecretProtector>();
builder.Services.AddSingleton<IAiModelCatalogService, AiModelCatalogService>();
builder.Services.AddSingleton<IAiChatClientProvider, AiChatClientProvider>();
builder.Services.AddSingleton<AiModelContextBuilder>();
builder.Services.AddSingleton<AiDiagramJobManager>();
builder.Services.AddSingleton<AiModelChatJobManager>();
builder.Services.AddScoped<AiDiagramService>();
builder.Services.AddScoped<AiLayoutService>();
builder.Services.AddScoped<AiModelChatService>();
builder.Services.AddScoped<TenantDashboardBriefingService>();

// Integrated MCP Server (Streamable HTTP + Personal Access Tokens + Live RBAC)
builder.Services.AddSingleton<McpSessionManager>();
builder.Services.AddSingleton<McpViewExportTokenManager>();
builder.Services.AddScoped<McpAuthService>();
builder.Services.AddScoped<ProjectToolDispatcher>();
builder.Services.AddScoped<AiChatCardResolver>();
builder.Services.AddScoped<McpToolCatalogService>();

// Email Outbox + Transport abstraction (Scaleway TEM API or MailKit SMTP for prod, File writer for local dev & tests)
builder.Services.Configure<EmailOptions>(builder.Configuration.GetSection(EmailOptions.SectionName));
builder.Services.AddSingleton<EmailOutboxSignal>();
builder.Services.AddScoped<EmailOutboxService>();
builder.Services.AddScoped<EmailOutboxProcessor>();
builder.Services.AddScoped<CommentNotificationService>();
builder.Services.AddHttpClient(ScalewayApiEmailTransport.HttpClientName, client =>
{
    var timeoutSeconds = builder.Configuration.GetValue("Email:Scaleway:TimeoutSeconds", 30);
    client.Timeout = TimeSpan.FromSeconds(Math.Max(5, timeoutSeconds));
});

var emailTransportMode = builder.Configuration["Email:Transport"] ?? "File";
if (string.Equals(emailTransportMode, "Scaleway", StringComparison.OrdinalIgnoreCase))
{
    builder.Services.AddSingleton<IEmailTransport, ScalewayApiEmailTransport>();
}
else if (string.Equals(emailTransportMode, "Smtp", StringComparison.OrdinalIgnoreCase))
{
    builder.Services.AddSingleton<IEmailTransport, MailKitSmtpEmailTransport>();
}
else
{
    builder.Services.AddSingleton<IEmailTransport, FileEmailTransport>();
}

builder.Services.AddHostedService<EmailOutboxWorker>();

const string DevJwtSecretFallback = "collaborative-ea-tool-super-secret-jwt-signing-key-2026-min-32-bytes!";
const string DockerDevJwtSecretFallback = "collaborative-ea-tool-docker-jwt-signing-secret-2026-min-32-chars!";

var jwtSecret = builder.Configuration["Jwt:Secret"] ?? DevJwtSecretFallback;
if (builder.Environment.IsProduction())
{
    var isInsecureJwtSecret = string.IsNullOrWhiteSpace(jwtSecret)
        || Encoding.UTF8.GetByteCount(jwtSecret) < 32
        || string.Equals(jwtSecret, DevJwtSecretFallback, StringComparison.Ordinal)
        || string.Equals(jwtSecret, DockerDevJwtSecretFallback, StringComparison.Ordinal)
        || jwtSecret.StartsWith("CHANGE_ME", StringComparison.OrdinalIgnoreCase);

    if (isInsecureJwtSecret)
    {
        throw new InvalidOperationException(
            "In Production, Jwt:Secret (env: Jwt__Secret / JWT_SECRET) must be explicitly configured to a strong random value of at least 32 bytes and must not use a development or placeholder default.");
    }

    var configuredAdminPassword = builder.Configuration["Admin:Password"];
    if (!string.IsNullOrWhiteSpace(configuredAdminPassword)
        && (string.Equals(configuredAdminPassword, "Admin1234!", StringComparison.Ordinal)
            || configuredAdminPassword.StartsWith("CHANGE_ME", StringComparison.OrdinalIgnoreCase)))
    {
        throw new InvalidOperationException(
            "In Production, Admin:Password (env: Admin__Password / ADMIN_PASSWORD) must not use the default development password or a placeholder value.");
    }
}

var jwtIssuer = builder.Configuration["Jwt:Issuer"] ?? "EaTool.Api";
var jwtAudience = builder.Configuration["Jwt:Audience"] ?? "EaTool.Client";

builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            ValidIssuer = jwtIssuer,
            ValidAudience = jwtAudience,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtSecret)),
            ClockSkew = TimeSpan.FromMinutes(1)
        };

        options.Events = new JwtBearerEvents
        {
            OnMessageReceived = context =>
            {
                var accessToken = context.Request.Query["access_token"];
                var path = context.HttpContext.Request.Path;
                if (!string.IsNullOrEmpty(accessToken) && path.StartsWithSegments("/hubs/collaboration"))
                {
                    context.Token = accessToken;
                }

                return Task.CompletedTask;
            },
            OnTokenValidated = async context =>
            {
                var userIdStr = context.Principal?.FindFirstValue(ClaimTypes.NameIdentifier)
                    ?? context.Principal?.FindFirstValue("sub");

                if (!Guid.TryParse(userIdStr, out var userId))
                {
                    context.Fail("Invalid user identifier claim.");
                    return;
                }

                var db = context.HttpContext.RequestServices.GetRequiredService<EaToolDbContext>();
                var userState = await db.Users
                    .AsNoTracking()
                    .Where(u => u.Id == userId)
                    .Select(u => new { u.IsActive, u.IsSuperAdmin })
                    .SingleOrDefaultAsync(context.HttpContext.RequestAborted);

                if (userState is null || !userState.IsActive)
                {
                    context.Fail("User account is inactive or no longer exists.");
                    return;
                }

                if (context.Principal?.Identity is ClaimsIdentity identity)
                {
                    var existingSuperAdminClaims = identity.FindAll("isSuperAdmin").ToList();
                    foreach (var claim in existingSuperAdminClaims)
                    {
                        identity.RemoveClaim(claim);
                    }

                    identity.AddClaim(new Claim("isSuperAdmin", userState.IsSuperAdmin ? "true" : "false"));
                }
            }
        };
    });

builder.Services
    .AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
    .Configure<TimeProvider>((options, timeProvider) =>
    {
        options.TimeProvider = timeProvider;
        options.TokenValidationParameters.LifetimeValidator = (notBefore, expires, _, validationParameters) =>
        {
            var now = timeProvider.GetUtcNow().UtcDateTime;
            var skew = validationParameters.ClockSkew;
            if (notBefore.HasValue && now + skew < notBefore.Value)
            {
                return false;
            }

            if (expires.HasValue && now - skew >= expires.Value)
            {
                return false;
            }

            return true;
        };
    });

builder.Services.AddAuthorization(options =>
{
    options.AddPolicy(AuthorizationPolicies.SuperAdmin, policy =>
        policy.RequireAuthenticatedUser()
              .RequireClaim("isSuperAdmin", "true"));
});

var configuredOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>()
    ?? ["http://localhost:5173", "http://localhost:3000", "http://localhost:8080"];

builder.Services.AddCors(options =>
{
    options.AddPolicy("FrontendPolicy", policy =>
    {
        policy
            .SetIsOriginAllowed(origin =>
            {
                if (configuredOrigins.Contains(origin, StringComparer.OrdinalIgnoreCase))
                {
                    return true;
                }

                if (Uri.TryCreate(origin, UriKind.Absolute, out var uri))
                {
                    return uri.IsLoopback;
                }

                return false;
            })
            .AllowAnyHeader()
            .AllowAnyMethod()
            .AllowCredentials()
            .WithExposedHeaders("Content-Disposition", "Mcp-Session-Id");
    });
});

builder.Services
    .AddControllers()
    .AddJsonOptions(options =>
    {
        options.JsonSerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
        options.JsonSerializerOptions.DictionaryKeyPolicy = JsonNamingPolicy.CamelCase;
        options.JsonSerializerOptions.Converters.Add(new PatchProjectRequestConverter());
        options.JsonSerializerOptions.Converters.Add(new PatchPackageRequestConverter());
        options.JsonSerializerOptions.Converters.Add(new PatchElementRequestConverter());
        options.JsonSerializerOptions.Converters.Add(new PatchViewRequestConverter());
        options.JsonSerializerOptions.Converters.Add(new PatchSynchronizationPointCriterionRequestConverter());
        options.JsonSerializerOptions.Converters.Add(new PatchViewNodePositionRequestConverter());
        options.JsonSerializerOptions.Converters.Add(new PatchViewEdgeRequestConverter());
        options.JsonSerializerOptions.Converters.Add(new PatchRelationshipRequestConverter());
        options.JsonSerializerOptions.Converters.Add(new PatchPortfolioMetadataRequestConverter());
        options.JsonSerializerOptions.Converters.Add(new PatchApplicationExceptionRequestConverter());
        options.JsonSerializerOptions.Converters.Add(new PatchApplicationSuccessionRequestConverter());
        options.JsonSerializerOptions.Converters.Add(new PatchTechnologyGovernanceRequestConverter());
        options.JsonSerializerOptions.Converters.Add(new PatchElementReviewRequestConverter());
    });

builder.Services
    .AddSignalR()
    .AddJsonProtocol(options =>
    {
        options.PayloadSerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
        options.PayloadSerializerOptions.DictionaryKeyPolicy = JsonNamingPolicy.CamelCase;
    });

var app = builder.Build();

await DatabaseInitializer.InitializeAsync(app);

app.UseCors("FrontendPolicy");
app.UseAuthentication();
app.UseAuthorization();
app.Use(async (context, next) =>
{
    var path = context.Request.Path;
    // The inbox spans all tenants of a person; its endpoints take the tenant explicitly and check membership themselves.
    var needsTenant = path.StartsWithSegments("/api/projects")
        || (path.StartsWithSegments("/api/me") && !path.StartsWithSegments("/api/me/inbox"))
        || path.StartsWithSegments("/api/mcp/tokens");
    if (needsTenant && Guid.TryParse(context.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value, out var userId))
    {
        var db = context.RequestServices.GetRequiredService<EaToolDbContext>();
        var memberships = db.ActiveTenantMemberships.Where(m => m.UserId == userId);
        var header = context.Request.Headers["X-Tenant-Id"];
        if (header.Count > 0)
        {
            if (!Guid.TryParse(header, out var id) || !await memberships.AnyAsync(m => m.TenantId == id, context.RequestAborted))
            {
                context.Response.StatusCode = 404;
                return;
            }
            db.ActiveTenantId = id;
        }
        else
        {
            var ids = await memberships.Select(m => m.TenantId).Take(2).ToListAsync(context.RequestAborted);
            if (ids.Count > 1)
            {
                context.Response.StatusCode = 400;
                await context.Response.WriteAsJsonAsync(new { message = "Bitte einen Mandanten auswählen." });
                return;
            }
            db.ActiveTenantId = ids.FirstOrDefault();
        }
    }
    await next();
});

app.MapControllers();
app.MapHub<CollaborationHub>("/hubs/collaboration");

app.Run();

public partial class Program
{
}
