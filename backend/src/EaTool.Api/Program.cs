using System.Net;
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
using EaTool.Api.Services.Security;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;

var builder = WebApplication.CreateBuilder(args);

var connectionString = builder.Configuration.GetConnectionString("DefaultConnection")
    ?? "Host=localhost;Port=5432;Database=eatool;Username=eatool;Password=eatool";

builder.Services.AddDbContext<EaToolDbContext>(options =>
    options.UseNpgsql(connectionString));

builder.Services.AddSingleton<TimeProvider>(TimeProvider.System);
builder.Services.AddScoped<ViewpointService>();
builder.Services.AddScoped<IPasswordHasher<AppUser>, PasswordHasher<AppUser>>();
builder.Services.AddScoped<JwtTokenService>();
builder.Services.AddSingleton<SignalRTicketManager>();
builder.Services.AddScoped<AuthSessionService>();
builder.Services.AddScoped<ProjectAccessService>();
builder.Services.AddScoped<WorkspaceCatalogService>();
builder.Services.AddScoped<ProjectCreationService>();
builder.Services.AddScoped<TeamInvitationService>();
builder.Services.AddSingleton<PresenceTracker>();
builder.Services.AddScoped<CollaborationNotifier>();
builder.Services.AddScoped<ModelImportService>();
builder.Services.AddScoped<ModelExportService>();
builder.Services.AddScoped<ViewExportService>();
builder.Services.AddScoped<ViewImportService>();
builder.Services.AddScoped<TenantExportService>();
builder.Services.AddScoped<TenantImportService>();
builder.Services.AddScoped<ArchiMateExchangeExportService>();
builder.Services.AddScoped<ArchiMateExchangeImportService>();
builder.Services.AddScoped<PortfolioService>();
builder.Services.AddScoped<ModelAnalysisService>();
builder.Services.AddScoped<InformationFlowService>();
builder.Services.AddScoped<OwnershipService>();
builder.Services.AddScoped<EntityQualityService>();
builder.Services.AddScoped<DataPortfolioService>();
builder.Services.AddScoped<SynchronizationPointService>();
builder.Services.AddScoped<InboxService>();
builder.Services.AddMemoryCache();
builder.Services.AddScoped<TenantDashboardService>();
builder.Services.AddHostedService<InboxCleanupWorker>();
builder.Services.AddHttpClient();
builder.Services.Configure<AiOptions>(builder.Configuration.GetSection(AiOptions.SectionName));
builder.Services.Configure<AuthRateLimitOptions>(builder.Configuration.GetSection(AuthRateLimitOptions.SectionName));
builder.Services.AddSingleton<AuthRateLimiter>();
builder.Services.AddSingleton<AiJobConcurrencyLimiter>();
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    options.ForwardLimit = 1;
    options.KnownProxies.Clear();
    options.KnownIPNetworks.Clear();
    options.KnownProxies.Add(IPAddress.Loopback);
    options.KnownProxies.Add(IPAddress.IPv6Loopback);
    options.KnownIPNetworks.Add(System.Net.IPNetwork.Parse("127.0.0.0/8"));
    options.KnownIPNetworks.Add(System.Net.IPNetwork.Parse("10.0.0.0/8"));
    options.KnownIPNetworks.Add(System.Net.IPNetwork.Parse("172.16.0.0/12"));
    options.KnownIPNetworks.Add(System.Net.IPNetwork.Parse("192.168.0.0/16"));
    options.KnownIPNetworks.Add(System.Net.IPNetwork.Parse("::1/128"));
    options.KnownIPNetworks.Add(System.Net.IPNetwork.Parse("fc00::/7"));
});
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

var jwtSecret = StartupSecretsValidator.ValidateAndResolveJwtSecret(builder.Configuration, builder.Environment);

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
                var path = context.HttpContext.Request.Path;
                if (path.StartsWithSegments("/hubs/collaboration"))
                {
                    var tickets = context.HttpContext.RequestServices.GetRequiredService<SignalRTicketManager>();
                    var queryToken = context.Request.Query["access_token"].ToString();
                    if (!string.IsNullOrEmpty(queryToken))
                    {
                        if (tickets.TryConsumeQueryTicket(queryToken, out var resolvedQueryJwt) && !string.IsNullOrEmpty(resolvedQueryJwt))
                        {
                            context.Token = resolvedQueryJwt;
                        }
                        else
                        {
                            context.Fail("Invalid or expired SignalR hub ticket.");
                        }

                        return Task.CompletedTask;
                    }

                    var authHeader = context.Request.Headers.Authorization.ToString();
                    if (authHeader.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
                    {
                        var bearerValue = authHeader["Bearer ".Length..].Trim();
                        if (bearerValue.StartsWith(SignalRTicketManager.TicketPrefix, StringComparison.Ordinal))
                        {
                            if (tickets.TryResolveHeaderTicket(bearerValue, out var resolvedHeaderJwt) && !string.IsNullOrEmpty(resolvedHeaderJwt))
                            {
                                context.Token = resolvedHeaderJwt;
                            }
                            else
                            {
                                context.Fail("Invalid or expired SignalR hub ticket.");
                            }
                        }
                    }
                }

                return Task.CompletedTask;
            },
            OnTokenValidated = async context =>
            {
                var db = context.HttpContext.RequestServices.GetRequiredService<EaToolDbContext>();
                var timeProvider = context.HttpContext.RequestServices.GetRequiredService<TimeProvider>();
                var sessionCheck = await AuthSessionService.ValidateActivePrincipalSessionAsync(
                    db,
                    timeProvider,
                    context.Principal,
                    context.HttpContext.RequestAborted);

                if (!sessionCheck.IsValid)
                {
                    context.Fail("Session or user credentials are no longer valid.");
                    return;
                }

                if (context.Principal?.Identity is ClaimsIdentity identity)
                {
                    var existingSuperAdminClaims = identity.FindAll("isSuperAdmin").ToList();
                    foreach (var claim in existingSuperAdminClaims)
                    {
                        identity.RemoveClaim(claim);
                    }

                    identity.AddClaim(new Claim("isSuperAdmin", sessionCheck.IsSuperAdmin ? "true" : "false"));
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
            .WithExposedHeaders(
                "Content-Disposition",
                "Mcp-Session-Id",
                "X-Export-Skipped-Elements",
                "X-Export-Skipped-Relationships",
                "X-Export-Skipped-Views");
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
        options.JsonSerializerOptions.Converters.Add(new PatchDataGovernanceRequestConverter());
        options.JsonSerializerOptions.Converters.Add(new PatchElementReviewRequestConverter());
        options.JsonSerializerOptions.Converters.Add(new PatchCapabilityPortfolioRequestConverter());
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

app.UseForwardedHeaders();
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
