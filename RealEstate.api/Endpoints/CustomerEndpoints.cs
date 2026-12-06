using Microsoft.EntityFrameworkCore;
using RealEstate.api.Auth;
using RealEstate.api.Services;
using RealEstate.domain.entities;
using RealEstate.infrastructure.data;
using RealEstate.infrastructure.identity;
using RealEstate.infrastructure.services.tenancy;

namespace RealEstate.api.Endpoints;

public static class CustomerEndpoints
{
    private const int MaxSearchLength = 200;

    public sealed class CustomerResponse
    {
        public required int CustomerId { get; init; }
        public required string CustomerCode { get; init; }
        public required int LeadId { get; init; }
        public required string CustomerType { get; init; }
        public required string FirstName { get; init; }
        public string? MiddleName { get; init; }
        public required string LastName { get; init; }
        public string? Email { get; init; }
        public string? PhoneNumber { get; init; }
        public string? Notes { get; init; }
        public required string AssignedAgentUserId { get; init; }
        public required string ConvertedByUserId { get; init; }
        public required DateTime ConvertedAt { get; init; }
        public required string Status { get; init; }
        public required DateTime CreatedAt { get; init; }
        public DateTime? UpdatedAt { get; init; }

        // Originating Lead metadata
        public required string LeadCode { get; init; }
        public required string LeadType { get; init; }
        public required string LeadStatus { get; init; }
        public string? LeadSource { get; init; }
        public required bool LeadIsActive { get; init; }
        public required DateTime LeadCreatedAt { get; init; }
    }

    public sealed class PaginatedCustomersResponse
    {
        public required IReadOnlyList<CustomerResponse> Items { get; init; }
        public required int Page { get; init; }
        public required int PageSize { get; init; }
        public required int TotalCount { get; init; }
        public required int TotalPages { get; init; }
    }

    private sealed class CustomerListProjection
    {
        public required Customer Customer { get; init; }
        public required Lead Lead { get; init; }
    }

    public static IEndpointRouteBuilder MapCustomerEndpoints(this IEndpointRouteBuilder app)
    {
        var customers = app.MapGroup("/companies/{companyId:int}/databases/{companyDatabaseId:int}/customers")
            .RequireAuthorization(AuthPolicies.CompanyMember)
            .RequireCompanyRouteMatch();

        // 1. Retrieve paginated customers (Admin: all company customers; Agent: own assigned leads' customers only)
        customers.MapGet("/", async (
            int companyId,
            int companyDatabaseId,
            string? search,
            string? customerType,
            string? status,
            string? assignedAgentUserId,
            int? page,
            int? pageSize,
            IAuthenticatedUserAccessor currentUser,
            ITenantDbContextFactory tenantDbContextFactory,
            CancellationToken cancellationToken) =>
        {
            var accessDecision = LeadConversionRules.AuthorizeCompanyMember(currentUser, companyId);
            if (!accessDecision.IsAllowed)
            {
                return LeadConversionRules.ToHttpResult(accessDecision);
            }

            if (companyId <= 0 || companyDatabaseId <= 0)
            {
                return Results.BadRequest(new
                {
                    message = "companyId and companyDatabaseId must be positive integers."
                });
            }

            var filterAccessDecision = LeadConversionRules.EvaluateCustomerListAgentFilter(
                currentUser,
                companyId,
                assignedAgentUserId);

            if (!filterAccessDecision.IsAllowed)
            {
                return LeadConversionRules.ToHttpResult(filterAccessDecision);
            }

            var errors = new Dictionary<string, string>();

            var trimmedSearch = TrimOrNull(search);
            if (trimmedSearch is not null && trimmedSearch.Length > MaxSearchLength)
            {
                errors["search"] = $"search cannot exceed {MaxSearchLength} characters.";
            }

            var trimmedType = TrimOrNull(customerType);
            string? matchedType = null;
            if (trimmedType is not null)
            {
                matchedType = CustomerTypes.All.FirstOrDefault(t =>
                    string.Equals(t, trimmedType, StringComparison.OrdinalIgnoreCase));

                if (matchedType is null)
                {
                    errors["customerType"] = $"customerType must be one of: {string.Join(", ", CustomerTypes.All)}.";
                }
            }

            var trimmedStatus = TrimOrNull(status);
            string? matchedStatus = null;
            if (trimmedStatus is not null)
            {
                matchedStatus = CustomerStatuses.All.FirstOrDefault(s =>
                    string.Equals(s, trimmedStatus, StringComparison.OrdinalIgnoreCase));

                if (matchedStatus is null)
                {
                    errors["status"] = $"status must be one of: {string.Join(", ", CustomerStatuses.All)}.";
                }
            }

            var trimmedAssignedAgentUserId = TrimOrNull(assignedAgentUserId);
            if (trimmedAssignedAgentUserId is not null && trimmedAssignedAgentUserId.Length > 450)
            {
                errors["assignedAgentUserId"] = "assignedAgentUserId cannot exceed 450 characters.";
            }

            FollowUpActivityEndpoints.TryValidateAgendaPagination(
                page,
                pageSize,
                out var effectivePage,
                out var effectivePageSize,
                out var skipCount,
                errors);

            if (errors.Count > 0)
            {
                return Results.BadRequest(new
                {
                    message = "Validation failed.",
                    errors
                });
            }

            var (tenantDb, tenantError) = await CreateTenantDbAsync(
                tenantDbContextFactory, companyId, companyDatabaseId, cancellationToken);

            if (tenantError is not null)
            {
                return tenantError;
            }

            await using var db = tenantDb!;

            var query = db.Customers
                .AsNoTracking()
                .AsQueryable();

            if (currentUser.IsAgent)
            {
                var agentUserId = currentUser.UserId!;
                query = query.Where(c => c.Lead.AssignedAgentUserId == agentUserId);
            }
            else if (trimmedAssignedAgentUserId is not null)
            {
                query = query.Where(c =>
                    c.Lead.AssignedAgentUserId == trimmedAssignedAgentUserId ||
                    c.AssignedAgentUserId == trimmedAssignedAgentUserId);
            }

            if (matchedType is not null)
            {
                query = query.Where(c => c.CustomerType == matchedType);
            }

            if (matchedStatus is not null)
            {
                query = query.Where(c => c.Status == matchedStatus);
            }

            if (trimmedSearch is not null)
            {
                var pattern = $"%{UserEndpoints.EscapeLikePattern(trimmedSearch)}%";
                query = query.Where(c =>
                    EF.Functions.Like(c.CustomerCode, pattern, "\\") ||
                    EF.Functions.Like(c.FirstName, pattern, "\\") ||
                    (c.MiddleName != null && EF.Functions.Like(c.MiddleName, pattern, "\\")) ||
                    EF.Functions.Like(c.LastName, pattern, "\\") ||
                    EF.Functions.Like(c.FirstName + " " + c.LastName, pattern, "\\") ||
                    (c.MiddleName != null && EF.Functions.Like(c.FirstName + " " + c.MiddleName + " " + c.LastName, pattern, "\\")) ||
                    (c.Email != null && EF.Functions.Like(c.Email, pattern, "\\")) ||
                    (c.PhoneNumber != null && EF.Functions.Like(c.PhoneNumber, pattern, "\\")) ||
                    (c.Notes != null && EF.Functions.Like(c.Notes, pattern, "\\")) ||
                    EF.Functions.Like(c.Lead.LeadCode, pattern, "\\"));
            }

            var totalCount = await query.CountAsync(cancellationToken);
            var totalPages = FollowUpActivityEndpoints.CalculateTotalPages(totalCount, effectivePageSize);

            if (totalCount == 0 || skipCount >= totalCount)
            {
                return Results.Ok(new PaginatedCustomersResponse
                {
                    Items = Array.Empty<CustomerResponse>(),
                    Page = effectivePage,
                    PageSize = effectivePageSize,
                    TotalCount = totalCount,
                    TotalPages = totalPages
                });
            }

            var rows = await query
                .OrderByDescending(c => c.ConvertedAt)
                .ThenByDescending(c => c.CustomerId)
                .Skip(skipCount)
                .Take(effectivePageSize)
                .Select(c => new CustomerListProjection
                {
                    Customer = c,
                    Lead = c.Lead
                })
                .ToListAsync(cancellationToken);

            return Results.Ok(new PaginatedCustomersResponse
            {
                Items = rows.Select(r => ToResponse(r.Customer, r.Lead)).ToList(),
                Page = effectivePage,
                PageSize = effectivePageSize,
                TotalCount = totalCount,
                TotalPages = totalPages
            });
        });

        // 2. Retrieve a single customer by ID (Admin: any company customer; Agent: own assigned lead's customer only)
        customers.MapGet("/{customerId:int}", async (
            int companyId,
            int companyDatabaseId,
            int customerId,
            IAuthenticatedUserAccessor currentUser,
            ITenantDbContextFactory tenantDbContextFactory,
            CancellationToken cancellationToken) =>
        {
            var accessDecision = LeadConversionRules.AuthorizeCompanyMember(currentUser, companyId);
            if (!accessDecision.IsAllowed)
            {
                return LeadConversionRules.ToHttpResult(accessDecision);
            }

            if (companyId <= 0 || companyDatabaseId <= 0 || customerId <= 0)
            {
                return Results.BadRequest(new
                {
                    message = "companyId, companyDatabaseId and customerId must be positive integers."
                });
            }

            var (tenantDb, tenantError) = await CreateTenantDbAsync(
                tenantDbContextFactory, companyId, companyDatabaseId, cancellationToken);

            if (tenantError is not null)
            {
                return tenantError;
            }

            await using var db = tenantDb!;

            var customer = await db.Customers
                .AsNoTracking()
                .Include(c => c.Lead)
                .FirstOrDefaultAsync(c => c.CustomerId == customerId, cancellationToken);

            var readDecision = LeadConversionRules.EvaluateCustomerReadAccess(
                currentUser,
                companyId,
                customer,
                customer?.Lead?.AssignedAgentUserId);

            if (!readDecision.IsAllowed)
            {
                return LeadConversionRules.ToHttpResult(readDecision);
            }

            return Results.Ok(ToResponse(customer!, customer!.Lead));
        });

        // 3. Retrieve a customer by originating LeadId (Admin: any company lead; Agent: own assigned lead only)
        customers.MapGet("/by-lead/{leadId:int}", async (
            int companyId,
            int companyDatabaseId,
            int leadId,
            IAuthenticatedUserAccessor currentUser,
            ITenantDbContextFactory tenantDbContextFactory,
            CancellationToken cancellationToken) =>
        {
            var accessDecision = LeadConversionRules.AuthorizeCompanyMember(currentUser, companyId);
            if (!accessDecision.IsAllowed)
            {
                return LeadConversionRules.ToHttpResult(accessDecision);
            }

            if (companyId <= 0 || companyDatabaseId <= 0 || leadId <= 0)
            {
                return Results.BadRequest(new
                {
                    message = "companyId, companyDatabaseId and leadId must be positive integers."
                });
            }

            var (tenantDb, tenantError) = await CreateTenantDbAsync(
                tenantDbContextFactory, companyId, companyDatabaseId, cancellationToken);

            if (tenantError is not null)
            {
                return tenantError;
            }

            await using var db = tenantDb!;

            var lead = await db.Leads
                .AsNoTracking()
                .Include(l => l.Customer)
                .FirstOrDefaultAsync(l => l.LeadId == leadId, cancellationToken);

            if (lead is null)
            {
                return Results.NotFound(new { message = $"Lead with ID {leadId} does not exist." });
            }

            if (currentUser.IsAgent &&
                !string.Equals(lead.AssignedAgentUserId, currentUser.UserId, StringComparison.Ordinal))
            {
                return Forbidden("Forbidden: you can only view customers associated with your own assigned leads.");
            }

            if (lead.Customer is null)
            {
                return Results.NotFound(new { message = $"Lead with ID {leadId} has not been converted to a customer." });
            }

            return Results.Ok(ToResponse(lead.Customer, lead));
        });

        return app;
    }

    internal static CustomerResponse ToResponse(Customer customer, Lead lead)
    {
        ArgumentNullException.ThrowIfNull(customer);
        ArgumentNullException.ThrowIfNull(lead);

        return new CustomerResponse
        {
            CustomerId = customer.CustomerId,
            CustomerCode = customer.CustomerCode,
            LeadId = customer.LeadId,
            CustomerType = customer.CustomerType,
            FirstName = customer.FirstName,
            MiddleName = customer.MiddleName,
            LastName = customer.LastName,
            Email = customer.Email,
            PhoneNumber = customer.PhoneNumber,
            Notes = customer.Notes,
            AssignedAgentUserId = customer.AssignedAgentUserId,
            ConvertedByUserId = customer.ConvertedByUserId,
            ConvertedAt = SpecifyUtc(customer.ConvertedAt),
            Status = customer.Status,
            CreatedAt = SpecifyUtc(customer.CreatedAt),
            UpdatedAt = SpecifyUtc(customer.UpdatedAt),
            LeadCode = lead.LeadCode,
            LeadType = lead.LeadType,
            LeadStatus = lead.Status,
            LeadSource = lead.Source,
            LeadIsActive = lead.IsActive,
            LeadCreatedAt = SpecifyUtc(lead.CreatedAt)
        };
    }

    private static async Task<(TenantCRMdbContext? TenantDb, IResult? Error)> CreateTenantDbAsync(
        ITenantDbContextFactory tenantDbContextFactory,
        int companyId,
        int companyDatabaseId,
        CancellationToken cancellationToken)
    {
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
            return (null, Forbidden("Forbidden: you do not have permission to access resources belonging to another company."));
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

    private static IResult Forbidden(string message) =>
        Results.Json(
            new { message },
            statusCode: StatusCodes.Status403Forbidden);

    private static string? TrimOrNull(string? value)
    {
        var trimmed = value?.Trim();
        return string.IsNullOrEmpty(trimmed) ? null : trimmed;
    }

    private static DateTime SpecifyUtc(DateTime utcValue) =>
        DateTime.SpecifyKind(utcValue, DateTimeKind.Utc);

    private static DateTime? SpecifyUtc(DateTime? utcValue) =>
        utcValue.HasValue ? DateTime.SpecifyKind(utcValue.Value, DateTimeKind.Utc) : null;
}
