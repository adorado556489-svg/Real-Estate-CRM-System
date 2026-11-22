using Microsoft.EntityFrameworkCore;
using RealEstate.domain.entities;
using RealEstate.infrastructure.data;
using RealEstate.infrastructure.identity;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace RealEstate.infrastructure.services.tenancy
{
    public class TenantDatabaseResolver : ITenantDatabaseResolver
    {
        private readonly MasterCRMdbContext _masterDbContext;
        private readonly IAuthenticatedUserAccessor? _authenticatedUserAccessor;

        public TenantDatabaseResolver(
            MasterCRMdbContext masterDbContext,
            IAuthenticatedUserAccessor? authenticatedUserAccessor = null)
        {
            ArgumentNullException.ThrowIfNull(masterDbContext);
            _masterDbContext = masterDbContext;
            _authenticatedUserAccessor = authenticatedUserAccessor;
        }

        public async Task<TenantDatabaseInfo> ResolveAsync(
            int companyId,
            int? companyDatabaseId = null,
            CancellationToken cancellationToken = default)
        {
            EnsureAuthenticatedCompanyAccess(companyId);

            if (companyId <= 0)
            {
                throw new InvalidOperationException("CompanyId must be a positive integer.");
            }

            var isCompanyActive = await _masterDbContext.Companies
                .AsNoTracking()
                .AnyAsync(c => c.CompanyId == companyId && c.isActive, cancellationToken);

            if (!isCompanyActive)
            {
                throw new InvalidOperationException(
                    $"No active tenant database registration was found for CompanyId {companyId} because the company is inactive or does not exist.");
            }

            CompanyDatabase? companyDatabase;

            if (companyDatabaseId.HasValue)
            {
                companyDatabase = await _masterDbContext.CompanyDatabases
                    .AsNoTracking()
                    .FirstOrDefaultAsync(
                        cd => cd.CompanyId == companyId
                           && cd.Id == companyDatabaseId.Value
                           && cd.IsActive,
                        cancellationToken);

                if (companyDatabase == null)
                {
                    throw new InvalidOperationException(
                        $"No active tenant database registration was found for CompanyId {companyId} and CompanyDatabaseId {companyDatabaseId.Value}.");
                }
            }
            else
            {
                var activeRegistrations = await _masterDbContext.CompanyDatabases
                    .AsNoTracking()
                    .Where(cd => cd.CompanyId == companyId && cd.IsActive)
                    .Take(2)
                    .ToListAsync(cancellationToken);

                if (activeRegistrations.Count == 0)
                {
                    throw new InvalidOperationException(
                        $"No active tenant database registration was found for CompanyId {companyId}.");
                }

                if (activeRegistrations.Count > 1)
                {
                    throw new InvalidOperationException(
                        $"Multiple active tenant database registrations exist for CompanyId {companyId}. Specify an explicit companyDatabaseId to select the target database.");
                }

                companyDatabase = activeRegistrations[0];
            }

            if (string.IsNullOrWhiteSpace(companyDatabase.ServerName))
            {
                throw new TenantConfigurationException(
                    $"ServerName is missing on tenant database registration {companyDatabase.Id} for CompanyId {companyId}.",
                    companyDatabase.Id);
            }

            if (string.IsNullOrWhiteSpace(companyDatabase.DatabaseName))
            {
                throw new TenantConfigurationException(
                    $"DatabaseName is missing on tenant database registration {companyDatabase.Id} for CompanyId {companyId}.",
                    companyDatabase.Id);
            }

            if (string.IsNullOrWhiteSpace(companyDatabase.CredentialKey))
            {
                throw new TenantConfigurationException(
                    $"CredentialKey is missing on tenant database registration {companyDatabase.Id} for CompanyId {companyId}.",
                    companyDatabase.Id);
            }

            if (!TenantCredentialKeyValidator.IsValid(companyDatabase.CredentialKey))
            {
                throw new TenantConfigurationException(
                    $"Valid CredentialKey is missing on tenant database registration {companyDatabase.Id} for CompanyId {companyId}.",
                    companyDatabase.Id);
            }

            return new TenantDatabaseInfo
            {
                CompanyDatabaseId = companyDatabase.Id,
                CompanyId = companyDatabase.CompanyId,
                ServerName = companyDatabase.ServerName.Trim(),
                DatabaseName = companyDatabase.DatabaseName.Trim(),
                CredentialKey = companyDatabase.CredentialKey
            };
        }

        // Supports the pre-JWT login workflow (after credential, user-active, and company-active validation)
        // as well as authenticated profile queries without exposing connection or credential details.
        public async Task<IReadOnlyList<TenantDatabaseSummary>> GetActiveTenantDatabasesAsync(
            int companyId,
            CancellationToken cancellationToken = default)
        {
            if (_authenticatedUserAccessor?.IsAuthenticated == true)
            {
                EnsureAuthenticatedCompanyAccess(companyId);
            }

            if (companyId <= 0)
            {
                return Array.Empty<TenantDatabaseSummary>();
            }

            var isCompanyActive = await _masterDbContext.Companies
                .AsNoTracking()
                .AnyAsync(c => c.CompanyId == companyId && c.isActive, cancellationToken);

            if (!isCompanyActive)
            {
                return Array.Empty<TenantDatabaseSummary>();
            }

            var candidates = await _masterDbContext.CompanyDatabases
                .AsNoTracking()
                .Where(cd => cd.CompanyId == companyId
                          && cd.IsActive
                          && cd.ServerName != null
                          && cd.DatabaseName != null
                          && cd.CredentialKey != null)
                .OrderBy(cd => cd.Id)
                .Select(cd => new
                {
                    cd.Id,
                    cd.CompanyCode,
                    cd.CompanyName,
                    cd.ServerName,
                    cd.DatabaseName,
                    cd.CredentialKey
                })
                .ToListAsync(cancellationToken);

            return candidates
                .Where(cd => !string.IsNullOrWhiteSpace(cd.ServerName)
                          && !string.IsNullOrWhiteSpace(cd.DatabaseName)
                          && TenantCredentialKeyValidator.IsValid(cd.CredentialKey))
                .Select(cd => new TenantDatabaseSummary
                {
                    CompanyDatabaseId = cd.Id,
                    CompanyCode = cd.CompanyCode.Trim(),
                    CompanyName = cd.CompanyName.Trim()
                })
                .ToList();
        }

        private void EnsureAuthenticatedCompanyAccess(int requestedCompanyId)
        {
            if (_authenticatedUserAccessor is null
                || !_authenticatedUserAccessor.IsAuthenticated
                || string.IsNullOrWhiteSpace(_authenticatedUserAccessor.UserId)
                || !_authenticatedUserAccessor.CompanyId.HasValue)
            {
                throw new TenantAuthenticationRequiredException();
            }

            if (_authenticatedUserAccessor.CompanyId.Value != requestedCompanyId)
            {
                throw new TenantAccessForbiddenException(
                    requestedCompanyId,
                    _authenticatedUserAccessor.CompanyId.Value);
            }
        }
    }
}
