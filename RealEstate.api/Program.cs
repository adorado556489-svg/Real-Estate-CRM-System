using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using RealEstate.api.Auth;
using RealEstate.api.Endpoints;
using RealEstate.api.Seeding;
using RealEstate.api.Services;
using RealEstate.infrastructure.data;
using RealEstate.infrastructure.identity;
using RealEstate.infrastructure.services.documents;
using RealEstate.infrastructure.services.tenancy;

var builder = WebApplication.CreateBuilder(args);

// MasterCRM Database Configuration
builder.Services.AddDbContext<MasterCRMdbContext>(options =>
    options.UseSqlServer(
        builder.Configuration.GetConnectionString("MasterCRM")
    ));

builder.Services.AddDataProtection();
builder.Services.AddHttpContextAccessor();

// Identity, Lockout, SignInManager & Token Providers
builder.Services
    .AddIdentityCore<ApplicationUser>(options =>
    {
        options.User.RequireUniqueEmail = true;

        options.Lockout.AllowedForNewUsers = true;
        options.Lockout.MaxFailedAccessAttempts = 5;
        options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
    })
    .AddRoles<IdentityRole>()
    .AddSignInManager<SignInManager<ApplicationUser>>()
    .AddEntityFrameworkStores<MasterCRMdbContext>()
    .AddDefaultTokenProviders();

// Validated JWT Options & Authentication Services
builder.Services.AddSingleton<IValidateOptions<JwtOptions>, JwtOptionsValidator>();
builder.Services
    .AddOptions<JwtOptions>()
    .Bind(builder.Configuration.GetSection(JwtOptions.SectionName))
    .ValidateOnStart();

builder.Services.AddScoped<IAuthenticatedUserAccessor, HttpContextAuthenticatedUserAccessor>();
builder.Services.AddSingleton<IJwtTokenService, JwtTokenService>();

// Tenant Resolution Services (all TenantCRM contexts are created per-request via ITenantDbContextFactory)
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddScoped<ITenantDatabaseResolver, TenantDatabaseResolver>();
builder.Services.AddScoped<ITenantDbContextFactory, TenantDbContextFactory>();
builder.Services.AddScoped<TenantEndpointHelper>();
builder.Services.AddScoped<CompanyAgentAccessHelper>();
builder.Services.AddScoped<SerializableTransactionExecutor>();
builder.Services.AddScoped<ReportQueryService>();
builder.Services.AddScoped<IAuditLogRecorder, AuditLogRecorder>();
builder.Services.AddScoped<IPlatformAuditLogRecorder, PlatformAuditLogRecorder>();
builder.Services.AddScoped<IPlatformDatabaseConnectionTester, PlatformDatabaseConnectionTester>();
builder.Services.AddScoped<IRecordCodeGenerator, RecordCodeGenerator>();
builder.Services.Configure<DocumentStorageOptions>(
    builder.Configuration.GetSection(DocumentStorageOptions.SectionName));
builder.Services.AddSingleton<IDocumentSecurityScanner, BasicDocumentSecurityScanner>();
builder.Services.AddSingleton<IDocumentPayloadProtector, DataProtectionDocumentPayloadProtector>();
builder.Services.AddSingleton<ITenantDocumentStorageService, LocalTenantDocumentStorageService>();
builder.Services.AddScoped<IDocumentRetentionService, DocumentRetentionService>();
builder.Services.AddScoped<ICustomerLoyaltyEvaluationService, CustomerLoyaltyEvaluationService>();
builder.Services.AddScoped<ICustomerBenefitRedemptionService, CustomerBenefitRedemptionService>();
builder.Services.AddScoped<RealisticTenantSeederService>();
builder.Services.AddScoped<RetentionCohortSeederService>();

// JWT Bearer Authentication & Live MasterCRM Security Stamp / Account Validation
builder.Services
    .AddAuthentication(options =>
    {
        options.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
        options.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
        options.DefaultForbidScheme = JwtBearerDefaults.AuthenticationScheme;
    })
    .AddJwtBearer();

builder.Services
    .AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
    .Configure<IOptions<JwtOptions>>((bearerOptions, jwtOptionsAccessor) =>
    {
        var jwtOptions = jwtOptionsAccessor.Value;
        var signingKeyBytes = Encoding.UTF8.GetBytes(jwtOptions.SigningKey);

        bearerOptions.MapInboundClaims = false;
        bearerOptions.SaveToken = false;
        bearerOptions.RequireHttpsMetadata = !builder.Environment.IsDevelopment();

        bearerOptions.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = jwtOptions.Issuer,
            ValidateAudience = true,
            ValidAudience = jwtOptions.Audience,
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(signingKeyBytes),
            ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
            ValidateLifetime = true,
            RequireExpirationTime = true,
            RequireSignedTokens = true,
            ClockSkew = TimeSpan.FromMinutes(1),
            NameClaimType = AuthClaimTypes.UserId,
            RoleClaimType = AuthClaimTypes.Role
        };

        bearerOptions.Events = new JwtBearerEvents
        {
            OnTokenValidated = ValidateTokenAgainstMasterCrmAsync,
            OnChallenge = async context =>
            {
                context.HandleResponse();
                if (!context.Response.HasStarted)
                {
                    context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                    context.Response.Headers.WWWAuthenticate = "Bearer";
                    await context.Response.WriteAsJsonAsync(new
                    {
                        message = "Authentication is required or the access token is invalid or expired."
                    });
                }
            },
            OnForbidden = async context =>
            {
                if (!context.Response.HasStarted)
                {
                    context.Response.StatusCode = StatusCodes.Status403Forbidden;
                    await context.Response.WriteAsJsonAsync(new
                    {
                        message = "Forbidden: you do not have permission to perform this action."
                    });
                }
            }
        };
    });

// Authorization Policies (FallbackPolicy, CompanyMember, AdminOnly, AgentOnly)
builder.Services.AddAuthorization(AuthPolicies.ConfigureAuthorization);

// Rate Limiting for POST /auth/login only (partitioned by client remote IP; preserves existing lockout)
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

    options.OnRejected = async (context, cancellationToken) =>
    {
        var response = context.HttpContext.Response;
        if (response.HasStarted)
        {
            return;
        }

        response.StatusCode = StatusCodes.Status429TooManyRequests;
        response.ContentType = "application/json; charset=utf-8";

        var retryAfterSeconds = 60;
        if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
        {
            retryAfterSeconds = Math.Max(1, (int)Math.Ceiling(retryAfter.TotalSeconds));
        }

        response.Headers.RetryAfter = retryAfterSeconds.ToString(CultureInfo.InvariantCulture);

        await response.WriteAsJsonAsync(
            new { message = "Too many login attempts. Please try again later." },
            cancellationToken);
    };

    options.AddPolicy(AuthEndpoints.LoginRateLimitPolicyName, httpContext =>
    {
        var remoteIp = httpContext.Connection.RemoteIpAddress;
        var partitionKey = remoteIp is null
            ? "unknown"
            : (remoteIp.IsIPv4MappedToIPv6 ? remoteIp.MapToIPv4() : remoteIp).ToString();

        return RateLimitPartition.GetFixedWindowLimiter(
            partitionKey,
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 10,
                Window = TimeSpan.FromMinutes(1),
                QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
                QueueLimit = 0,
                AutoReplenishment = true
            });
    });
});

builder.Services.AddOpenApi();

var app = builder.Build();

// Controlled one-time offline CLI bootstrap ("--bootstrap-company"):
// Executes before Kestrel starts and exits immediately without binding any HTTP endpoints.
if (CompanyBootstrapCli.IsBootstrapInvocation(args))
{
    Environment.ExitCode = await CompanyBootstrapCli.RunAsync(args, app.Services);
    return;
}

// Controlled offline SuperAdmin bootstrap ("--bootstrap-superadmin"):
// Executes before Kestrel starts and exits immediately without binding any HTTP endpoints.
if (SuperAdminBootstrapCli.IsBootstrapInvocation(args))
{
    Environment.ExitCode = await SuperAdminBootstrapCli.RunAsync(args, app.Services);
    return;
}

// Controlled offline Development tenant data seeder ("--seed-dev-tenant"):
// Executes before Kestrel starts and exits immediately without binding any HTTP endpoints.
if (DevTenantDataSeederCli.IsSeedInvocation(args))
{
    Environment.ExitCode = await DevTenantDataSeederCli.RunAsync(args, app.Services, app.Environment);
    return;
}

// Controlled offline Development realistic CRM data seeder ("--seed-realistic-crm"):
// Executes before Kestrel starts and exits immediately without binding any HTTP endpoints.
if (RealisticTenantSeederCli.IsSeedInvocation(args))
{
    Environment.ExitCode = await RealisticTenantSeederCli.RunAsync(args, app.Services, app.Environment);
    return;
}

// Controlled offline Development retention cohort CRM seeder ("--seed-retention-cohort"):
// Executes before Kestrel starts and exits immediately without binding any HTTP endpoints.
if (RetentionCohortSeederCli.IsSeedInvocation(args))
{
    Environment.ExitCode = await RetentionCohortSeederCli.RunAsync(args, app.Services, app.Environment);
    return;
}

if (!EF.IsDesignTime)
{
    await IdentityRoleSeeder.SeedRolesAsync(app.Services);
}

var exceptionLogger = app.Services
    .GetRequiredService<ILoggerFactory>()
    .CreateLogger("RealEstate.api.GlobalExceptionHandler");

// Global sanitized exception handler registered before routing/auth/endpoints
// (and inner to Development's outer DeveloperExceptionPageMiddleware) so internal details never leak.
app.Use(async (context, next) =>
{
    try
    {
        await next(context);
    }
    catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
    {
        throw;
    }
    catch (Exception ex)
    {
        exceptionLogger.LogError(
            ex,
            "Unhandled server exception while processing {Method} {Path}.",
            context.Request.Method,
            context.Request.Path);

        if (context.Response.HasStarted)
        {
            return;
        }

        context.Response.Clear();
        context.Response.StatusCode = StatusCodes.Status500InternalServerError;
        context.Response.ContentType = "application/json; charset=utf-8";

        await context.Response.WriteAsJsonAsync(
            new { message = "An unexpected server error occurred." },
            CancellationToken.None);
    }
});

// Configure the HTTP request pipeline (Routing -> RateLimiter -> Authentication -> Authorization).
if (app.Environment.IsDevelopment())
{
    app.MapOpenApi().AllowAnonymous();
}
else
{
    app.UseHttpsRedirection();
}
app.UseRouting();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

// Authentication & MasterCRM User Administration Endpoints
app.MapAuthEndpoints();
app.MapUserEndpoints();
app.MapPlatformEndpoints();

// TenantCRM Business Endpoints
app.MapPropertyEndpoints();
app.MapLeadEndpoints();
app.MapCustomerEndpoints();
app.MapCustomerLoyaltyEndpoints();
app.MapLoyaltyBenefitsAndPromotionsEndpoints();
app.MapCustomerDocumentEndpoints();
app.MapCustomerPaymentEndpoints();
app.MapBuyerInquiryEndpoints();
app.MapPropertySubmissionEndpoints();
app.MapCustomerInteractionEndpoints();
app.MapFollowUpActivityEndpoints();
app.MapViewingAppointmentEndpoints();
app.MapSalesOpportunityEndpoints();
app.MapOfferEndpoints();
app.MapDashboardEndpoints();
app.MapReportEndpoints();
app.MapCommissionEndpoints();
app.MapArchivedRecordsEndpoints();
app.MapAuditLogEndpoints();

// Authenticated tenant connectivity check required by RealEstate.desktop SettingsView (returns sanitized status only)
app.MapGet("/test-tenant-connection/{companyId:int}/{companyDatabaseId:int}", async (
    int companyId,
    int companyDatabaseId,
    IAuthenticatedUserAccessor currentUser,
    ITenantDbContextFactory tenantDbContextFactory,
    CancellationToken cancellationToken) =>
{
    if (!currentUser.IsAuthenticated ||
        string.IsNullOrWhiteSpace(currentUser.UserId) ||
        !currentUser.CompanyId.HasValue)
    {
        return Results.Unauthorized();
    }

    if (currentUser.CompanyId.Value != companyId)
    {
        return Results.Json(
            new
            {
                companyId,
                companyDatabaseId,
                databaseConnected = false,
                message = "Forbidden: you do not have permission to access resources belonging to another company."
            },
            statusCode: StatusCodes.Status403Forbidden);
    }

    if (companyId <= 0 || companyDatabaseId <= 0)
    {
        return Results.BadRequest(new
        {
            companyId,
            companyDatabaseId,
            databaseConnected = false,
            message = "companyId and companyDatabaseId must be positive integers."
        });
    }

    try
    {
        await using var tenantDb = await tenantDbContextFactory.CreateDbContextAsync(
            companyId,
            companyDatabaseId,
            cancellationToken);

        var databaseConnected = await tenantDb.Database.CanConnectAsync(cancellationToken);

        if (!databaseConnected)
        {
            return Results.Json(
                new
                {
                    companyId,
                    companyDatabaseId,
                    databaseConnected = false,
                    message = "Unable to connect to the target tenant database."
                },
                statusCode: StatusCodes.Status503ServiceUnavailable);
        }

        return Results.Ok(new
        {
            companyId,
            companyDatabaseId,
            databaseConnected = true,
            message = "Successfully connected to the target tenant database."
        });
    }
    catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
    {
        throw;
    }
    catch (TenantAuthenticationRequiredException)
    {
        return Results.Unauthorized();
    }
    catch (TenantAccessForbiddenException)
    {
        return Results.Json(
            new
            {
                companyId,
                companyDatabaseId,
                databaseConnected = false,
                message = "Forbidden: you do not have permission to access resources belonging to another company."
            },
            statusCode: StatusCodes.Status403Forbidden);
    }
    catch (InvalidOperationException ex) when (ex.Message.StartsWith("No active tenant database registration", StringComparison.Ordinal))
    {
        return Results.NotFound(new
        {
            companyId,
            companyDatabaseId,
            databaseConnected = false,
            message = "The requested tenant database registration does not exist or is inactive."
        });
    }
    catch (InvalidOperationException ex) when (ex.Message.StartsWith("Multiple active tenant database registrations", StringComparison.Ordinal))
    {
        return Results.BadRequest(new
        {
            companyId,
            companyDatabaseId,
            databaseConnected = false,
            message = "Multiple active tenant database registrations exist for this company. Specify an explicit companyDatabaseId."
        });
    }
    catch (InvalidOperationException ex) when (ex.Message.Contains("is not configured under", StringComparison.Ordinal) ||
                                               ex.Message.Contains("is missing on tenant database registration", StringComparison.Ordinal))
    {
        return Results.Json(
            new
            {
                companyId,
                companyDatabaseId,
                databaseConnected = false,
                message = "Tenant database configuration is incomplete or unavailable."
            },
            statusCode: StatusCodes.Status500InternalServerError);
    }
    catch (InvalidOperationException)
    {
        return Results.BadRequest(new
        {
            companyId,
            companyDatabaseId,
            databaseConnected = false,
            message = "Unable to resolve the target tenant database request."
        });
    }
    catch (Exception)
    {
        return Results.Json(
            new
            {
                companyId,
                companyDatabaseId,
                databaseConnected = false,
                message = "An error occurred while attempting to connect to the target tenant database."
            },
            statusCode: StatusCodes.Status503ServiceUnavailable);
    }
})
.RequireAuthorization(AuthPolicies.CompanyMember)
.RequireCompanyRouteMatch();

app.Run();

static async Task ValidateTokenAgainstMasterCrmAsync(TokenValidatedContext context)
{
    var principal = context.Principal;
    if (!HttpContextAuthenticatedUserAccessor.TryValidatePrincipal(
            principal,
            out var tokenUserId,
            out var tokenCompanyId,
            out var tokenRole))
    {
        context.Fail("Invalid or incomplete token claims.");
        return;
    }

    var tokenSecurityStamp = principal!.FindFirst(AuthClaimTypes.SecurityStamp)?.Value?.Trim();
    if (string.IsNullOrEmpty(tokenSecurityStamp))
    {
        context.Fail("Missing security stamp claim.");
        return;
    }

    var cancellationToken = context.HttpContext.RequestAborted;

    try
    {
        var masterDb = context.HttpContext.RequestServices.GetRequiredService<MasterCRMdbContext>();

        var accountState = await (
            from u in masterDb.Users.AsNoTracking()
            where u.Id == tokenUserId
            join c in masterDb.Companies.AsNoTracking() on u.CompanyId equals c.CompanyId into companyGroup
            from c in companyGroup.DefaultIfEmpty()
            select new
            {
                u.Id,
                u.CompanyId,
                u.IsActive,
                u.SecurityStamp,
                u.LockoutEnabled,
                u.LockoutEnd,
                CompanyExists = c != null,
                CompanyIsActive = c != null && c.isActive
            }
        ).FirstOrDefaultAsync(cancellationToken);

        // 1. User exists and is active
        if (accountState is null || !accountState.IsActive)
        {
            context.Fail("User account does not exist or is inactive.");
            return;
        }

        // 2. User is not locked out
        if (accountState.LockoutEnabled &&
            accountState.LockoutEnd.HasValue &&
            accountState.LockoutEnd.Value > DateTimeOffset.UtcNow)
        {
            context.Fail("User account is currently locked out.");
            return;
        }

        // 3. Company membership vs platform SuperAdmin isolation checks
        var isTokenSuperAdmin = string.Equals(tokenRole, AppRoles.SuperAdmin, StringComparison.Ordinal);
        if (isTokenSuperAdmin)
        {
            if (tokenCompanyId.HasValue || accountState.CompanyId.HasValue)
            {
                context.Fail("SuperAdmin accounts cannot belong to a company.");
                return;
            }
        }
        else
        {
            if (!accountState.CompanyExists || !accountState.CompanyIsActive)
            {
                context.Fail("Company does not exist or is inactive.");
                return;
            }

            if (!tokenCompanyId.HasValue || accountState.CompanyId != tokenCompanyId.Value)
            {
                context.Fail("Token company claim does not match current account membership.");
                return;
            }
        }

        // 4. SecurityStamp matches using constant-time comparison
        if (!ConstantTimeSecurityStampEquals(accountState.SecurityStamp, tokenSecurityStamp))
        {
            context.Fail("Security stamp mismatch.");
            return;
        }

        // 5. Exactly one supported role exists and matches the token role
        var roleNames = await (
            from ur in masterDb.UserRoles.AsNoTracking()
            join r in masterDb.Roles.AsNoTracking() on ur.RoleId equals r.Id
            where ur.UserId == accountState.Id
            select r.Name
        ).ToListAsync(cancellationToken);

        if (!TryResolveSingleSupportedRole(roleNames, out var currentDbRole) ||
            !string.Equals(currentDbRole, tokenRole, StringComparison.Ordinal))
        {
            context.Fail("User role assignment is invalid or has changed.");
            return;
        }
    }
    catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
    {
        throw;
    }
    catch (Exception)
    {
        context.Fail("Unable to validate token state.");
    }
}

static bool ConstantTimeSecurityStampEquals(string? storedStamp, string? tokenStamp)
{
    if (string.IsNullOrWhiteSpace(storedStamp) || string.IsNullOrWhiteSpace(tokenStamp))
    {
        return false;
    }

    var storedHash = SHA256.HashData(Encoding.UTF8.GetBytes(storedStamp.Trim()));
    var tokenHash = SHA256.HashData(Encoding.UTF8.GetBytes(tokenStamp.Trim()));

    return CryptographicOperations.FixedTimeEquals(storedHash, tokenHash);
}

static bool TryResolveSingleSupportedRole(
    IReadOnlyList<string?> roleNames,
    out string canonicalRole)
{
    canonicalRole = string.Empty;
    if (roleNames is null || roleNames.Count != 1)
    {
        return false;
    }

    var rawRole = roleNames[0]?.Trim();
    if (string.IsNullOrEmpty(rawRole))
    {
        return false;
    }

    var matched = AppRoles.All.FirstOrDefault(r =>
        string.Equals(r, rawRole, StringComparison.OrdinalIgnoreCase));

    if (matched is null)
    {
        return false;
    }

    canonicalRole = matched;
    return true;
}

public partial class Program { }
