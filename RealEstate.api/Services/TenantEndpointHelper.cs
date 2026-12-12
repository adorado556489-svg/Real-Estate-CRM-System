using Microsoft.AspNetCore.Http;
using RealEstate.infrastructure.data;
using RealEstate.infrastructure.services.tenancy;

namespace RealEstate.api.Services;

/// <summary>
/// Centralizes tenant DbContext creation and exception-to-HTTP error translation for Minimal API endpoints.
/// Preserves per-request authentication, company membership, and tenant resolution boundaries enforced by
/// <see cref="ITenantDbContextFactory"/>.
/// </summary>
internal sealed class TenantEndpointHelper
{
    private readonly ITenantDbContextFactory _tenantDbContextFactory;

    public TenantEndpointHelper(ITenantDbContextFactory tenantDbContextFactory)
    {
        _tenantDbContextFactory = tenantDbContextFactory
            ?? throw new ArgumentNullException(nameof(tenantDbContextFactory));
    }

    public Task<(TenantCRMdbContext? TenantDb, IResult? Error)> CreateTenantDbAsync(
        int companyId,
        int companyDatabaseId,
        CancellationToken cancellationToken = default) =>
        CreateTenantDbAsync(_tenantDbContextFactory, companyId, companyDatabaseId, cancellationToken);

    public static async Task<(TenantCRMdbContext? TenantDb, IResult? Error)> CreateTenantDbAsync(
        ITenantDbContextFactory tenantDbContextFactory,
        int companyId,
        int companyDatabaseId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(tenantDbContextFactory);

        try
        {
            var tenantDb = await tenantDbContextFactory.CreateDbContextAsync(
                companyId,
                companyDatabaseId,
                cancellationToken);

            return (tenantDb, null);
        }
        catch (TenantAuthenticationRequiredException)
        {
            return (null, Results.Unauthorized());
        }
        catch (TenantAccessForbiddenException)
        {
            return (null, Results.Json(
                new { message = "Forbidden: you do not have permission to access resources belonging to another company." },
                statusCode: StatusCodes.Status403Forbidden));
        }
        catch (InvalidOperationException ex) when (ex.Message.StartsWith("No active tenant database registration", StringComparison.Ordinal))
        {
            return (null, Results.NotFound(new
            {
                message = "The requested tenant database registration does not exist or is inactive."
            }));
        }
        catch (InvalidOperationException ex) when (ex.Message.StartsWith("Multiple active tenant database registrations", StringComparison.Ordinal))
        {
            return (null, Results.BadRequest(new
            {
                message = "Multiple active tenant database registrations exist for this company. Specify an explicit companyDatabaseId."
            }));
        }
        catch (TenantConfigurationException)
        {
            return (null, Results.Json(
                new { message = "Tenant database configuration is incomplete or unavailable." },
                statusCode: StatusCodes.Status500InternalServerError));
        }
        catch (InvalidOperationException ex) when (ex.Message.Contains("is not configured under", StringComparison.Ordinal) ||
                                                   ex.Message.Contains("is missing on tenant database registration", StringComparison.Ordinal))
        {
            return (null, Results.Json(
                new { message = "Tenant database configuration is incomplete or unavailable." },
                statusCode: StatusCodes.Status500InternalServerError));
        }
        catch (InvalidOperationException)
        {
            return (null, Results.BadRequest(new
            {
                message = "Unable to resolve the target tenant database request."
            }));
        }
    }
}
