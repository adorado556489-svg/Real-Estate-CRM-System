using System.Data;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using RealEstate.api.Auth;
using RealEstate.api.Services;
using RealEstate.domain;
using RealEstate.domain.entities;
using RealEstate.infrastructure.data;
using RealEstate.infrastructure.identity;
using RealEstate.infrastructure.services.tenancy;

namespace RealEstate.api.Endpoints;

public static class CustomerPaymentEndpoints
{
    private const int MaxSerializableRetries = 5;
    private const int SqlDeadlockErrorNumber = 1205;
    private const int SqlLockTimeoutErrorNumber = 1222;
    private const int MaxSearchLength = 200;

    private static readonly AsyncLocal<Dictionary<string, string>?> ActiveDeserializationErrors = new();

    public sealed class RecordCustomerPaymentRequest : IJsonOnDeserializing, IJsonOnDeserialized
    {
        public int? CustomerId { get; set; }

        public int? SalesOpportunityId { get; set; }

        public int? OfferId { get; set; }

        public decimal? Amount { get; set; }

        [JsonConverter(typeof(StrictPaymentDateConverter))]
        public DateOnly? PaymentDate { get; set; }

        public string? PaymentType { get; set; }

        public string? PaymentMethod { get; set; }

        public string? ReferenceNumber { get; set; }

        public string? IdempotencyKey { get; set; }

        public string? Notes { get; set; }

        [JsonIgnore]
        internal Dictionary<string, string>? DeserializationErrors { get; private set; }

        void IJsonOnDeserializing.OnDeserializing() =>
            ActiveDeserializationErrors.Value = new Dictionary<string, string>(StringComparer.Ordinal);

        void IJsonOnDeserialized.OnDeserialized()
        {
            DeserializationErrors = ActiveDeserializationErrors.Value;
            ActiveDeserializationErrors.Value = null;
        }
    }

    public sealed class ReverseCustomerPaymentRequest
    {
        public string? Reason { get; set; }
    }

    public sealed class CustomerPaymentResponse
    {
        public required int CustomerPaymentId { get; init; }
        public required string PaymentCode { get; init; }
        public required int CustomerId { get; init; }
        public required string CustomerCode { get; init; }
        public required string CustomerFullName { get; init; }
        public required int LeadId { get; init; }
        public required string LeadCode { get; init; }
        public required int SalesOpportunityId { get; init; }
        public required string OpportunityCode { get; init; }
        public required string OpportunityTitle { get; init; }
        public required string OpportunityStage { get; init; }
        public required int PropertyId { get; init; }
        public required string PropertyCode { get; init; }
        public required string PropertyName { get; init; }
        public required int OfferId { get; init; }
        public required decimal OfferAmount { get; init; }
        public required decimal Amount { get; init; }
        public required DateOnly PaymentDate { get; init; }
        public required string PaymentType { get; init; }
        public required string PaymentMethod { get; init; }
        public string? ReferenceNumber { get; init; }
        public string? IdempotencyKey { get; init; }
        public required string Status { get; init; }
        public string? StatusReason { get; init; }
        public required string AssignedAgentUserId { get; init; }
        public string? AssignedAgentFullName { get; init; }
        public required string RecordedByUserId { get; init; }
        public string? RecordedByFullName { get; init; }
        public string? RecordedByRole { get; init; }
        public string? ReversedByUserId { get; init; }
        public string? ReversedByFullName { get; init; }
        public string? ReversedByRole { get; init; }
        public DateTime? ReversedAt { get; init; }
        public string? Notes { get; init; }
        public required DateTime CreatedAt { get; init; }
        public DateTime? UpdatedAt { get; init; }

        // Deal payment balance snapshot derived from Completed payments on this SalesOpportunity
        public required decimal DealTotalCompletedAmount { get; init; }
        public required decimal DealRemainingBalance { get; init; }
        public required string DealPaymentProgressStatus { get; init; }
    }

    public sealed class PaginatedCustomerPaymentsResponse
    {
        public required IReadOnlyList<CustomerPaymentResponse> Items { get; init; }
        public required int Page { get; init; }
        public required int PageSize { get; init; }
        public required int TotalCount { get; init; }
        public required int TotalPages { get; init; }
        public required decimal TotalCompletedAmount { get; init; }
    }

    public sealed class CustomerPaymentHistoryResponse
    {
        public required int CustomerId { get; init; }
        public required string CustomerCode { get; init; }
        public required string CustomerFullName { get; init; }
        public required string AssignedAgentUserId { get; init; }
        public string? AssignedAgentFullName { get; init; }
        public required decimal TotalCompletedAmount { get; init; }
        public required int CompletedPaymentCount { get; init; }
        public required int TotalPaymentCount { get; init; }
        public required IReadOnlyList<CustomerPaymentResponse> Items { get; init; }
    }

    public sealed class OpportunityPaymentSummaryResponse
    {
        public required int SalesOpportunityId { get; init; }
        public required string OpportunityCode { get; init; }
        public required string OpportunityTitle { get; init; }
        public required string OpportunityStage { get; init; }
        public required int PropertyId { get; init; }
        public required string PropertyCode { get; init; }
        public required string PropertyName { get; init; }
        public required int LeadId { get; init; }
        public required string LeadCode { get; init; }
        public int? CustomerId { get; init; }
        public string? CustomerCode { get; init; }
        public string? CustomerFullName { get; init; }
        public required bool IsLeadConverted { get; init; }
        public int? AcceptedOfferId { get; init; }
        public decimal? AcceptedOfferAmount { get; init; }
        public required decimal TotalCompletedAmount { get; init; }
        public decimal? RemainingBalance { get; init; }
        public required string PaymentProgressStatus { get; init; }
        public required int CompletedPaymentCount { get; init; }
        public required int TotalPaymentCount { get; init; }
        public required IReadOnlyList<CustomerPaymentResponse> Items { get; init; }
    }

    private sealed record ResolvedActorInfo(string? FullName, string? Role);

    private sealed class PaymentProjection
    {
        public required CustomerPayment Payment { get; init; }
        public required Customer Customer { get; init; }
        public required Lead Lead { get; init; }
        public required SalesOpportunity Opportunity { get; init; }
        public required Property Property { get; init; }
        public required Offer Offer { get; init; }
    }

    private sealed class StrictPaymentDateConverter : JsonConverter<DateOnly?>
    {
        public override DateOnly? Read(
            ref Utf8JsonReader reader,
            Type typeToConvert,
            JsonSerializerOptions options)
        {
            if (reader.TokenType == JsonTokenType.Null)
            {
                return null;
            }

            if (reader.TokenType != JsonTokenType.String)
            {
                RecordError("PaymentDate must be an ISO 8601 calendar date string in 'yyyy-MM-dd' format.");
                reader.Skip();
                return null;
            }

            var raw = reader.GetString()?.Trim();
            if (string.IsNullOrEmpty(raw))
            {
                return null;
            }

            if (!DateOnly.TryParseExact(
                    raw,
                    "yyyy-MM-dd",
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.None,
                    out var parsed))
            {
                RecordError("PaymentDate must be a valid calendar date in 'yyyy-MM-dd' format.");
                return null;
            }

            return parsed;
        }

        public override void Write(
            Utf8JsonWriter writer,
            DateOnly? value,
            JsonSerializerOptions options)
        {
            if (value.HasValue)
            {
                writer.WriteStringValue(value.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            }
            else
            {
                writer.WriteNullValue();
            }
        }

        private static void RecordError(string message)
        {
            var errors = ActiveDeserializationErrors.Value;
            if (errors is not null)
            {
                errors[nameof(RecordCustomerPaymentRequest.PaymentDate)] = message;
            }
        }
    }

    public static IEndpointRouteBuilder MapCustomerPaymentEndpoints(this IEndpointRouteBuilder app)
    {
        var tenant = app.MapGroup("/companies/{companyId:int}/databases/{companyDatabaseId:int}")
            .RequireAuthorization(AuthPolicies.CompanyMember)
            .RequireCompanyRouteMatch();

        // 1. Record a payment against an active Buyer Customer + Won SalesOpportunity + Accepted Offer (Admin or own Agent; Serializable transaction)
        tenant.MapPost("/payments", async (
            int companyId,
            int companyDatabaseId,
            RecordCustomerPaymentRequest? request,
            HttpContext httpContext,
            IAuthenticatedUserAccessor currentUser,
            MasterCRMdbContext masterDb,
            ITenantDbContextFactory tenantDbContextFactory,
            IRecordCodeGenerator recordCodeGenerator,
            IAuditLogRecorder auditRecorder,
            CancellationToken cancellationToken) =>
        {
            var accessDecision = CustomerPaymentRules.AuthorizePaymentRecorder(currentUser, companyId);
            if (!accessDecision.IsAllowed)
            {
                return CustomerPaymentRules.ToHttpResult(accessDecision);
            }

            if (companyId <= 0 || companyDatabaseId <= 0)
            {
                return Results.BadRequest(new
                {
                    message = "companyId and companyDatabaseId must be positive integers."
                });
            }

            if (request is null)
            {
                return Results.BadRequest(new { message = "Request body is required." });
            }

            var headerIdempotencyKey = httpContext.Request.Headers["Idempotency-Key"].FirstOrDefault();
            var effectiveIdempotencyKey = TrimOrNull(request.IdempotencyKey) ?? TrimOrNull(headerIdempotencyKey);

            var (input, errors) = CustomerPaymentRules.ValidateRecordInput(
                request.CustomerId,
                request.SalesOpportunityId,
                request.OfferId,
                request.Amount,
                request.PaymentDate,
                request.PaymentType,
                request.PaymentMethod,
                request.ReferenceNumber,
                effectiveIdempotencyKey,
                request.Notes,
                request.DeserializationErrors);

            if (errors.Count > 0)
            {
                return Results.BadRequest(new
                {
                    message = "Validation failed.",
                    errors
                });
            }

            var userError = await CustomerPaymentRules.ValidateActingUserEligibilityAsync(
                masterDb, companyId, currentUser, requireAdmin: false, cancellationToken);
            if (userError is not null)
            {
                return userError;
            }

            var (tenantDb, tenantError) = await CreateTenantDbAsync(
                tenantDbContextFactory, companyId, companyDatabaseId, cancellationToken);
            if (tenantError is not null)
            {
                return tenantError;
            }

            await using var db = tenantDb!;

            return await ExecuteSerializableAsync(db, async (transaction, ct) =>
            {
                // Acquire the Payment sequence application lock before taking Serializable key-range locks
                // on CustomerPayments so concurrent payments maintain a strict global lock order and cannot
                // deadlock with another transaction holding RangeS-S while waiting for sp_getapplock.
                await recordCodeGenerator.AcquireSequenceLockAsync(
                    db,
                    currentUser.CompanyId!.Value,
                    RecordCodePrefixes.Payment,
                    ct);

                var customer = await db.Customers
                    .Include(c => c.Lead)
                    .FirstOrDefaultAsync(c => c.CustomerId == input!.CustomerId, ct);

                var opportunity = await db.SalesOpportunities
                    .Include(so => so.Lead)
                    .Include(so => so.Property)
                    .FirstOrDefaultAsync(so => so.SalesOpportunityId == input!.SalesOpportunityId, ct);

                var opportunityLeadHasCustomer = opportunity is not null && await db.Customers
                    .AsNoTracking()
                    .AnyAsync(c => c.LeadId == opportunity.LeadId, ct);

                var offer = await db.Offers
                    .FirstOrDefaultAsync(o => o.OfferId == input!.OfferId, ct);

                var currentCompletedTotal = opportunity is null
                    ? 0m
                    : await db.CustomerPayments
                        .AsNoTracking()
                        .Where(p => p.SalesOpportunityId == opportunity.SalesOpportunityId &&
                                    p.Status == CustomerPaymentStatuses.Completed)
                        .SumAsync(p => (decimal?)p.Amount, ct) ?? 0m;

                var eligibility = CustomerPaymentRules.EvaluateRecordingEligibility(
                    currentUser,
                    companyId,
                    customer,
                    customer?.Lead,
                    opportunity,
                    opportunity?.Lead,
                    opportunityLeadHasCustomer,
                    offer,
                    currentCompletedTotal,
                    input!.Amount);

                if (!eligibility.IsAllowed)
                {
                    await transaction.RollbackAsync(ct);
                    return CustomerPaymentRules.ToHttpResult(eligibility);
                }

                if (input.IdempotencyKey is not null)
                {
                    var idempotencyExists = await db.CustomerPayments
                        .AsNoTracking()
                        .AnyAsync(p => p.IdempotencyKey == input.IdempotencyKey, ct);

                    if (idempotencyExists)
                    {
                        await transaction.RollbackAsync(ct);
                        return Results.Conflict(new
                        {
                            message = $"A payment with IdempotencyKey '{input.IdempotencyKey}' has already been recorded."
                        });
                    }
                }

                if (input.ReferenceNumber is not null)
                {
                    var duplicateRefExists = await db.CustomerPayments
                        .AsNoTracking()
                        .AnyAsync(
                            p => p.PaymentMethod == input.PaymentMethod
                              && p.ReferenceNumber == input.ReferenceNumber
                              && p.Status == CustomerPaymentStatuses.Completed,
                            ct);

                    if (duplicateRefExists)
                    {
                        await transaction.RollbackAsync(ct);
                        return Results.Conflict(new
                        {
                            message = $"A completed payment with method '{input.PaymentMethod}' and reference '{input.ReferenceNumber}' already exists."
                        });
                    }
                }

                var canonicalOwnerUserId = !string.IsNullOrWhiteSpace(customer!.Lead?.AssignedAgentUserId)
                    ? customer.Lead.AssignedAgentUserId!
                    : customer.AssignedAgentUserId;

                var paymentCode = await recordCodeGenerator.GenerateNextCodeAsync(
                    db,
                    currentUser.CompanyId!.Value,
                    RecordCodePrefixes.Payment,
                    ct);

                var payment = CustomerPaymentRules.CreatePayment(
                    input,
                    paymentCode,
                    canonicalOwnerUserId,
                    currentUser.UserId!,
                    DateTime.UtcNow);

                db.CustomerPayments.Add(payment);

                try
                {
                    await db.SaveChangesAsync(ct);
                }
                catch (DbUpdateException ex) when (IsDuplicateKeyError(ex))
                {
                    var conflictKind = CustomerPaymentRules.ClassifyUniqueConstraintConflict(
                        ex.InnerException?.Message);

                    await transaction.RollbackAsync(ct);
                    db.ChangeTracker.Clear();

                    return conflictKind switch
                    {
                        CustomerPaymentRules.UniqueConstraintConflictKind.DuplicateIdempotencyKey =>
                            Results.Conflict(new
                            {
                                message = $"A payment with IdempotencyKey '{input.IdempotencyKey}' has already been recorded."
                            }),
                        CustomerPaymentRules.UniqueConstraintConflictKind.DuplicateCompletedReference =>
                            Results.Conflict(new
                            {
                                message = $"A completed payment with method '{input.PaymentMethod}' and reference '{input.ReferenceNumber}' already exists."
                            }),
                        CustomerPaymentRules.UniqueConstraintConflictKind.DuplicatePaymentCode =>
                            Results.Conflict(new
                            {
                                message = "Unable to generate a unique PaymentCode due to concurrent payments. Please retry."
                            }),
                        _ => Results.Conflict(new
                        {
                            message = "The payment could not be recorded due to a uniqueness conflict."
                        })
                    };
                }

                var updatedOpportunityPayments = await db.CustomerPayments
                    .AsNoTracking()
                    .Where(p => p.SalesOpportunityId == opportunity!.SalesOpportunityId)
                    .ToListAsync(ct);

                await auditRecorder.AddAsync(
                    db,
                    currentUser,
                    new AuditLogEntry(
                        AuditActions.PaymentRecorded,
                        AuditEntityTypes.Payment,
                        payment!.CustomerPaymentId.ToString(),
                        $"{payment.PaymentCode} — {opportunity!.OpportunityCode}",
                        $"Recorded {payment.PaymentType} payment '{payment.PaymentCode}' for {opportunity.OpportunityCode}.",
                        NewValues: new Dictionary<string, object?>
                        {
                            ["PaymentCode"] = payment.PaymentCode,
                            ["CustomerId"] = payment.CustomerId,
                            ["SalesOpportunityId"] = payment.SalesOpportunityId,
                            ["Amount"] = payment.Amount,
                            ["PaymentDate"] = payment.PaymentDate,
                            ["PaymentType"] = payment.PaymentType,
                            ["PaymentMethod"] = payment.PaymentMethod,
                            ["ReferenceNumber"] = payment.ReferenceNumber,
                            ["Status"] = payment.Status,
                        }),
                    ct);
                await db.SaveChangesAsync(ct);

                var summary = CustomerPaymentRules.CalculateBalanceSummary(offer!.OfferAmount, updatedOpportunityPayments);
                await transaction.CommitAsync(ct);

                var actorDirectory = await LoadCompanyActorDirectoryAsync(
                    masterDb,
                    companyId,
                    [canonicalOwnerUserId, payment!.RecordedByUserId],
                    ct);

                var response = ToResponse(
                    payment,
                    customer!,
                    customer!.Lead!,
                    opportunity!,
                    opportunity!.Property!,
                    offer!,
                    summary,
                    actorDirectory);

                return Results.Created(
                    $"/companies/{companyId}/databases/{companyDatabaseId}/payments/{payment!.CustomerPaymentId}",
                    response);
            }, cancellationToken);
        });

        // 2. Paginated list & search across payments (Admin: all company payments; Agent: own assigned customers only)
        tenant.MapGet("/payments", async (
            int companyId,
            int companyDatabaseId,
            string? search,
            int? customerId,
            int? salesOpportunityId,
            int? offerId,
            string? paymentType,
            string? paymentMethod,
            string? status,
            DateOnly? paymentDateFrom,
            DateOnly? paymentDateTo,
            string? assignedAgentUserId,
            int? page,
            int? pageSize,
            IAuthenticatedUserAccessor currentUser,
            MasterCRMdbContext masterDb,
            ITenantDbContextFactory tenantDbContextFactory,
            CancellationToken cancellationToken) =>
        {
            var accessDecision = CustomerPaymentRules.AuthorizeCompanyMember(currentUser, companyId);
            if (!accessDecision.IsAllowed)
            {
                return CustomerPaymentRules.ToHttpResult(accessDecision);
            }

            if (companyId <= 0 || companyDatabaseId <= 0)
            {
                return Results.BadRequest(new
                {
                    message = "companyId and companyDatabaseId must be positive integers."
                });
            }

            var agentFilterDecision = CustomerPaymentRules.EvaluatePaymentListAgentFilter(
                currentUser, companyId, assignedAgentUserId);
            if (!agentFilterDecision.IsAllowed)
            {
                return CustomerPaymentRules.ToHttpResult(agentFilterDecision);
            }

            var errors = new Dictionary<string, string>(StringComparer.Ordinal);

            var trimmedSearch = TrimOrNull(search);
            if (trimmedSearch is not null && trimmedSearch.Length > MaxSearchLength)
            {
                errors["search"] = $"search cannot exceed {MaxSearchLength} characters.";
            }

            if (customerId.HasValue && customerId.Value <= 0)
            {
                errors["customerId"] = "customerId must be a positive integer.";
            }

            if (salesOpportunityId.HasValue && salesOpportunityId.Value <= 0)
            {
                errors["salesOpportunityId"] = "salesOpportunityId must be a positive integer.";
            }

            if (offerId.HasValue && offerId.Value <= 0)
            {
                errors["offerId"] = "offerId must be a positive integer.";
            }

            string? matchedType = null;
            var trimmedType = TrimOrNull(paymentType);
            if (trimmedType is not null)
            {
                matchedType = CustomerPaymentTypes.All.FirstOrDefault(t =>
                    string.Equals(t, trimmedType, StringComparison.OrdinalIgnoreCase));
                if (matchedType is null)
                {
                    errors["paymentType"] =
                        $"paymentType must be one of: {string.Join(", ", CustomerPaymentTypes.All)}.";
                }
            }

            string? matchedMethod = null;
            var trimmedMethod = TrimOrNull(paymentMethod);
            if (trimmedMethod is not null)
            {
                matchedMethod = CustomerPaymentMethods.All.FirstOrDefault(m =>
                    string.Equals(m, trimmedMethod, StringComparison.OrdinalIgnoreCase));
                if (matchedMethod is null)
                {
                    errors["paymentMethod"] =
                        $"paymentMethod must be one of: {string.Join(", ", CustomerPaymentMethods.All)}.";
                }
            }

            string? matchedStatus = null;
            var trimmedStatus = TrimOrNull(status);
            if (trimmedStatus is not null)
            {
                matchedStatus = CustomerPaymentStatuses.All.FirstOrDefault(s =>
                    string.Equals(s, trimmedStatus, StringComparison.OrdinalIgnoreCase));
                if (matchedStatus is null)
                {
                    errors["status"] =
                        $"status must be one of: {string.Join(", ", CustomerPaymentStatuses.All)}.";
                }
            }

            if (paymentDateFrom.HasValue && paymentDateTo.HasValue && paymentDateFrom.Value > paymentDateTo.Value)
            {
                errors["paymentDateTo"] = "paymentDateTo must be greater than or equal to paymentDateFrom.";
            }

            var trimmedAgentFilter = TrimOrNull(assignedAgentUserId);
            if (trimmedAgentFilter is not null && trimmedAgentFilter.Length > 450)
            {
                errors["assignedAgentUserId"] = "assignedAgentUserId cannot exceed 450 characters.";
            }

            FollowUpActivityEndpoints.TryValidateAgendaPagination(
                page, pageSize, out var effectivePage, out var effectivePageSize, out var skipCount, errors);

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

            var query = db.CustomerPayments
                .AsNoTracking()
                .AsQueryable();

            if (currentUser.IsAgent)
            {
                var agentUserId = currentUser.UserId!;
                query = query.Where(p => p.Customer.Lead.AssignedAgentUserId == agentUserId);
            }
            else if (trimmedAgentFilter is not null)
            {
                query = query.Where(p =>
                    p.Customer.Lead.AssignedAgentUserId == trimmedAgentFilter ||
                    p.AssignedAgentUserId == trimmedAgentFilter);
            }

            if (customerId.HasValue)
            {
                query = query.Where(p => p.CustomerId == customerId.Value);
            }

            if (salesOpportunityId.HasValue)
            {
                query = query.Where(p => p.SalesOpportunityId == salesOpportunityId.Value);
            }

            if (offerId.HasValue)
            {
                query = query.Where(p => p.OfferId == offerId.Value);
            }

            if (matchedType is not null)
            {
                query = query.Where(p => p.PaymentType == matchedType);
            }

            if (matchedMethod is not null)
            {
                query = query.Where(p => p.PaymentMethod == matchedMethod);
            }

            if (matchedStatus is not null)
            {
                query = query.Where(p => p.Status == matchedStatus);
            }

            if (paymentDateFrom.HasValue)
            {
                query = query.Where(p => p.PaymentDate >= paymentDateFrom.Value);
            }

            if (paymentDateTo.HasValue)
            {
                query = query.Where(p => p.PaymentDate <= paymentDateTo.Value);
            }

            if (trimmedSearch is not null)
            {
                var pattern = $"%{UserEndpoints.EscapeLikePattern(trimmedSearch)}%";
                query = query.Where(p =>
                    EF.Functions.Like(p.PaymentCode, pattern, "\\") ||
                    (p.ReferenceNumber != null && EF.Functions.Like(p.ReferenceNumber, pattern, "\\")) ||
                    EF.Functions.Like(p.Customer.CustomerCode, pattern, "\\") ||
                    EF.Functions.Like(p.Customer.FirstName, pattern, "\\") ||
                    (p.Customer.MiddleName != null && EF.Functions.Like(p.Customer.MiddleName, pattern, "\\")) ||
                    EF.Functions.Like(p.Customer.LastName, pattern, "\\") ||
                    EF.Functions.Like(p.Customer.FirstName + " " + p.Customer.LastName, pattern, "\\") ||
                    (p.Customer.MiddleName != null && EF.Functions.Like(p.Customer.FirstName + " " + p.Customer.MiddleName + " " + p.Customer.LastName, pattern, "\\")) ||
                    EF.Functions.Like(p.SalesOpportunity.OpportunityCode, pattern, "\\") ||
                    EF.Functions.Like(p.SalesOpportunity.Property.PropertyCode, pattern, "\\") ||
                    EF.Functions.Like(p.SalesOpportunity.Property.PropertyName, pattern, "\\"));
            }

            var totalCount = await query.CountAsync(cancellationToken);
            var totalCompletedAmount = await query
                .Where(p => p.Status == CustomerPaymentStatuses.Completed)
                .SumAsync(p => (decimal?)p.Amount, cancellationToken) ?? 0m;

            var totalPages = FollowUpActivityEndpoints.CalculateTotalPages(totalCount, effectivePageSize);

            if (totalCount == 0 || skipCount >= totalCount)
            {
                return Results.Ok(new PaginatedCustomerPaymentsResponse
                {
                    Items = Array.Empty<CustomerPaymentResponse>(),
                    Page = effectivePage,
                    PageSize = effectivePageSize,
                    TotalCount = totalCount,
                    TotalPages = totalPages,
                    TotalCompletedAmount = totalCompletedAmount
                });
            }

            var projections = await query
                .OrderByDescending(p => p.PaymentDate)
                .ThenByDescending(p => p.CustomerPaymentId)
                .Skip(skipCount)
                .Take(effectivePageSize)
                .Select(p => new PaymentProjection
                {
                    Payment = p,
                    Customer = p.Customer,
                    Lead = p.Customer.Lead,
                    Opportunity = p.SalesOpportunity,
                    Property = p.SalesOpportunity.Property,
                    Offer = p.Offer
                })
                .ToListAsync(cancellationToken);

            var opportunityIds = projections.Select(r => r.Opportunity.SalesOpportunityId).Distinct().ToList();
            var offerAmountsByOpp = projections
                .GroupBy(r => r.Opportunity.SalesOpportunityId)
                .ToDictionary(g => g.Key, g => g.First().Offer.OfferAmount);
            var summariesByOpp = await LoadOpportunityBalanceSummariesAsync(
                db, opportunityIds, offerAmountsByOpp, cancellationToken);

            var actorDirectory = await LoadCompanyActorDirectoryAsync(
                masterDb,
                companyId,
                CollectProjectionActorIds(projections),
                cancellationToken);

            var items = projections.Select(r => ToResponse(
                r.Payment,
                r.Customer,
                r.Lead,
                r.Opportunity,
                r.Property,
                r.Offer,
                summariesByOpp[r.Opportunity.SalesOpportunityId],
                actorDirectory)).ToList();

            return Results.Ok(new PaginatedCustomerPaymentsResponse
            {
                Items = items,
                Page = effectivePage,
                PageSize = effectivePageSize,
                TotalCount = totalCount,
                TotalPages = totalPages,
                TotalCompletedAmount = totalCompletedAmount
            });
        });

        // 3. Get single payment details
        tenant.MapGet("/payments/{paymentId:int}", async (
            int companyId,
            int companyDatabaseId,
            int paymentId,
            IAuthenticatedUserAccessor currentUser,
            MasterCRMdbContext masterDb,
            ITenantDbContextFactory tenantDbContextFactory,
            CancellationToken cancellationToken) =>
        {
            var accessDecision = CustomerPaymentRules.AuthorizeCompanyMember(currentUser, companyId);
            if (!accessDecision.IsAllowed)
            {
                return CustomerPaymentRules.ToHttpResult(accessDecision);
            }

            if (companyId <= 0 || companyDatabaseId <= 0 || paymentId <= 0)
            {
                return Results.BadRequest(new
                {
                    message = "companyId, companyDatabaseId and paymentId must be positive integers."
                });
            }

            var (tenantDb, tenantError) = await CreateTenantDbAsync(
                tenantDbContextFactory, companyId, companyDatabaseId, cancellationToken);
            if (tenantError is not null)
            {
                return tenantError;
            }

            await using var db = tenantDb!;

            var projection = await db.CustomerPayments
                .AsNoTracking()
                .Where(p => p.CustomerPaymentId == paymentId)
                .Select(p => new PaymentProjection
                {
                    Payment = p,
                    Customer = p.Customer,
                    Lead = p.Customer.Lead,
                    Opportunity = p.SalesOpportunity,
                    Property = p.SalesOpportunity.Property,
                    Offer = p.Offer
                })
                .FirstOrDefaultAsync(cancellationToken);

            var readDecision = CustomerPaymentRules.EvaluatePaymentReadAccess(
                currentUser,
                companyId,
                projection?.Payment,
                projection?.Lead?.AssignedAgentUserId);

            if (!readDecision.IsAllowed)
            {
                return CustomerPaymentRules.ToHttpResult(readDecision);
            }

            var opportunityPayments = await db.CustomerPayments
                .AsNoTracking()
                .Where(p => p.SalesOpportunityId == projection!.Opportunity.SalesOpportunityId)
                .ToListAsync(cancellationToken);

            var summary = CustomerPaymentRules.CalculateBalanceSummary(
                projection!.Offer.OfferAmount,
                opportunityPayments);

            var actorDirectory = await LoadCompanyActorDirectoryAsync(
                masterDb,
                companyId,
                CollectProjectionActorIds([projection]),
                cancellationToken);

            return Results.Ok(ToResponse(
                projection.Payment,
                projection.Customer,
                projection.Lead,
                projection.Opportunity,
                projection.Property,
                projection.Offer,
                summary,
                actorDirectory));
        });

        // 4. Customer payment history
        tenant.MapGet("/customers/{customerId:int}/payments", async (
            int companyId,
            int companyDatabaseId,
            int customerId,
            IAuthenticatedUserAccessor currentUser,
            MasterCRMdbContext masterDb,
            ITenantDbContextFactory tenantDbContextFactory,
            CancellationToken cancellationToken) =>
        {
            var accessDecision = CustomerPaymentRules.AuthorizeCompanyMember(currentUser, companyId);
            if (!accessDecision.IsAllowed)
            {
                return CustomerPaymentRules.ToHttpResult(accessDecision);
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

            var readDecision = CustomerPaymentRules.EvaluateCustomerPaymentsReadAccess(
                currentUser,
                companyId,
                customer,
                customer?.Lead?.AssignedAgentUserId);

            if (!readDecision.IsAllowed)
            {
                return CustomerPaymentRules.ToHttpResult(readDecision);
            }

            var projections = await db.CustomerPayments
                .AsNoTracking()
                .Where(p => p.CustomerId == customerId)
                .OrderByDescending(p => p.PaymentDate)
                .ThenByDescending(p => p.CustomerPaymentId)
                .Select(p => new PaymentProjection
                {
                    Payment = p,
                    Customer = p.Customer,
                    Lead = p.Customer.Lead,
                    Opportunity = p.SalesOpportunity,
                    Property = p.SalesOpportunity.Property,
                    Offer = p.Offer
                })
                .ToListAsync(cancellationToken);

            var oppIds = projections.Select(r => r.Opportunity.SalesOpportunityId).Distinct().ToList();
            var offerAmounts = projections
                .GroupBy(r => r.Opportunity.SalesOpportunityId)
                .ToDictionary(g => g.Key, g => g.First().Offer.OfferAmount);

            var summariesByOpp = await LoadOpportunityBalanceSummariesAsync(
                db, oppIds, offerAmounts, cancellationToken);

            var effectiveAgent = !string.IsNullOrWhiteSpace(customer!.Lead?.AssignedAgentUserId)
                ? customer.Lead.AssignedAgentUserId!
                : customer.AssignedAgentUserId;

            var actorDirectory = await LoadCompanyActorDirectoryAsync(
                masterDb,
                companyId,
                CollectProjectionActorIds(projections).Append(effectiveAgent),
                cancellationToken);

            var items = projections.Select(r => ToResponse(
                r.Payment,
                r.Customer,
                r.Lead,
                r.Opportunity,
                r.Property,
                r.Offer,
                summariesByOpp[r.Opportunity.SalesOpportunityId],
                actorDirectory)).ToList();

            var totalCompletedAmount = projections
                .Where(r => string.Equals(r.Payment.Status, CustomerPaymentStatuses.Completed, StringComparison.Ordinal))
                .Sum(r => r.Payment.Amount);

            var completedCount = projections.Count(r =>
                string.Equals(r.Payment.Status, CustomerPaymentStatuses.Completed, StringComparison.Ordinal));

            actorDirectory.TryGetValue(effectiveAgent, out var assignedAgentActor);

            return Results.Ok(new CustomerPaymentHistoryResponse
            {
                CustomerId = customer.CustomerId,
                CustomerCode = customer.CustomerCode,
                CustomerFullName = RealEstate.domain.PersonNameFormatter.FormatFullName(customer.FirstName, customer.MiddleName, customer.LastName),
                AssignedAgentUserId = effectiveAgent,
                AssignedAgentFullName = assignedAgentActor?.FullName,
                TotalCompletedAmount = totalCompletedAmount,
                CompletedPaymentCount = completedCount,
                TotalPaymentCount = projections.Count,
                Items = items
            });
        });

        // 5. Opportunity payment summary & payment history
        tenant.MapGet("/sales-opportunities/{opportunityId:int}/payments", async (
            int companyId,
            int companyDatabaseId,
            int opportunityId,
            IAuthenticatedUserAccessor currentUser,
            MasterCRMdbContext masterDb,
            ITenantDbContextFactory tenantDbContextFactory,
            CancellationToken cancellationToken) =>
        {
            var accessDecision = CustomerPaymentRules.AuthorizeCompanyMember(currentUser, companyId);
            if (!accessDecision.IsAllowed)
            {
                return CustomerPaymentRules.ToHttpResult(accessDecision);
            }

            if (companyId <= 0 || companyDatabaseId <= 0 || opportunityId <= 0)
            {
                return Results.BadRequest(new
                {
                    message = "companyId, companyDatabaseId and opportunityId must be positive integers."
                });
            }

            var (tenantDb, tenantError) = await CreateTenantDbAsync(
                tenantDbContextFactory, companyId, companyDatabaseId, cancellationToken);
            if (tenantError is not null)
            {
                return tenantError;
            }

            await using var db = tenantDb!;

            var opportunity = await db.SalesOpportunities
                .AsNoTracking()
                .Include(so => so.Lead)
                .Include(so => so.Property)
                .FirstOrDefaultAsync(so => so.SalesOpportunityId == opportunityId, cancellationToken);

            var readDecision = CustomerPaymentRules.EvaluateOpportunityPaymentsReadAccess(
                currentUser,
                companyId,
                opportunity,
                opportunity?.Lead);

            if (!readDecision.IsAllowed)
            {
                return CustomerPaymentRules.ToHttpResult(readDecision);
            }

            var customer = await db.Customers
                .AsNoTracking()
                .FirstOrDefaultAsync(c => c.LeadId == opportunity!.LeadId, cancellationToken);

            var acceptedOffer = await db.Offers
                .AsNoTracking()
                .FirstOrDefaultAsync(
                    o => o.SalesOpportunityId == opportunityId
                      && o.IsActive
                      && o.Status == OfferStatuses.Accepted,
                    cancellationToken);

            var projections = await db.CustomerPayments
                .AsNoTracking()
                .Where(p => p.SalesOpportunityId == opportunityId)
                .OrderByDescending(p => p.PaymentDate)
                .ThenByDescending(p => p.CustomerPaymentId)
                .Select(p => new PaymentProjection
                {
                    Payment = p,
                    Customer = p.Customer,
                    Lead = p.Customer.Lead,
                    Opportunity = p.SalesOpportunity,
                    Property = p.SalesOpportunity.Property,
                    Offer = p.Offer
                })
                .ToListAsync(cancellationToken);

            var acceptedOfferAmount = acceptedOffer?.OfferAmount ?? 0m;
            var summary = CustomerPaymentRules.CalculateBalanceSummary(
                acceptedOfferAmount,
                projections.Select(p => p.Payment));

            var actorDirectory = await LoadCompanyActorDirectoryAsync(
                masterDb,
                companyId,
                CollectProjectionActorIds(projections),
                cancellationToken);

            var items = projections.Select(r =>
            {
                var itemOfferAmount = acceptedOffer?.OfferAmount ?? r.Offer.OfferAmount;
                var itemSummary = CustomerPaymentRules.CalculateBalanceSummary(
                    itemOfferAmount,
                    projections.Select(p => p.Payment));

                return ToResponse(
                    r.Payment,
                    r.Customer,
                    r.Lead,
                    r.Opportunity,
                    r.Property,
                    r.Offer,
                    itemSummary,
                    actorDirectory);
            }).ToList();

            return Results.Ok(new OpportunityPaymentSummaryResponse
            {
                SalesOpportunityId = opportunity!.SalesOpportunityId,
                OpportunityCode = opportunity.OpportunityCode,
                OpportunityTitle = opportunity.Title,
                OpportunityStage = opportunity.Stage,
                PropertyId = opportunity.PropertyId,
                PropertyCode = opportunity.Property!.PropertyCode,
                PropertyName = opportunity.Property.PropertyName,
                LeadId = opportunity.LeadId,
                LeadCode = opportunity.Lead!.LeadCode,
                CustomerId = customer?.CustomerId,
                CustomerCode = customer?.CustomerCode,
                CustomerFullName = customer is null ? null : RealEstate.domain.PersonNameFormatter.FormatFullName(customer.FirstName, customer.MiddleName, customer.LastName),
                IsLeadConverted = customer is not null,
                AcceptedOfferId = acceptedOffer?.OfferId,
                AcceptedOfferAmount = acceptedOffer?.OfferAmount,
                TotalCompletedAmount = summary.TotalCompletedAmount,
                RemainingBalance = acceptedOffer is not null ? summary.RemainingBalance : null,
                PaymentProgressStatus = acceptedOffer is not null ? summary.PaymentProgressStatus : DealPaymentProgressStatuses.Unpaid,
                CompletedPaymentCount = summary.CompletedPaymentCount,
                TotalPaymentCount = summary.TotalPaymentCount,
                Items = items
            });
        });

        // 6. Void a Completed payment (Admin only; mandatory reason; Serializable transaction)
        tenant.MapPatch("/payments/{paymentId:int}/void", (
            int companyId,
            int companyDatabaseId,
            int paymentId,
            ReverseCustomerPaymentRequest? request,
            IAuthenticatedUserAccessor currentUser,
            MasterCRMdbContext masterDb,
            ITenantDbContextFactory tenantDbContextFactory,
            IAuditLogRecorder auditRecorder,
            CancellationToken cancellationToken) =>
            HandleReversalAsync(
                companyId,
                companyDatabaseId,
                paymentId,
                CustomerPaymentStatuses.Voided,
                request,
                currentUser,
                masterDb,
                tenantDbContextFactory,
                auditRecorder,
                cancellationToken))
            .RequireAuthorization(AuthPolicies.AdminOnly);

        // 7. Refund a Completed payment (Admin only; mandatory reason; Serializable transaction)
        tenant.MapPatch("/payments/{paymentId:int}/refund", (
            int companyId,
            int companyDatabaseId,
            int paymentId,
            ReverseCustomerPaymentRequest? request,
            IAuthenticatedUserAccessor currentUser,
            MasterCRMdbContext masterDb,
            ITenantDbContextFactory tenantDbContextFactory,
            IAuditLogRecorder auditRecorder,
            CancellationToken cancellationToken) =>
            HandleReversalAsync(
                companyId,
                companyDatabaseId,
                paymentId,
                CustomerPaymentStatuses.Refunded,
                request,
                currentUser,
                masterDb,
                tenantDbContextFactory,
                auditRecorder,
                cancellationToken))
            .RequireAuthorization(AuthPolicies.AdminOnly);

        return app;
    }

    private static async Task<IResult> HandleReversalAsync(
        int companyId,
        int companyDatabaseId,
        int paymentId,
        string targetStatus,
        ReverseCustomerPaymentRequest? request,
        IAuthenticatedUserAccessor currentUser,
        MasterCRMdbContext masterDb,
        ITenantDbContextFactory tenantDbContextFactory,
        IAuditLogRecorder auditRecorder,
        CancellationToken cancellationToken)
    {
        var actorDecision = CustomerPaymentRules.AuthorizePaymentReversalActor(currentUser, companyId);
        if (!actorDecision.IsAllowed)
        {
            return CustomerPaymentRules.ToHttpResult(actorDecision);
        }

        if (companyId <= 0 || companyDatabaseId <= 0 || paymentId <= 0)
        {
            return Results.BadRequest(new
            {
                message = "companyId, companyDatabaseId and paymentId must be positive integers."
            });
        }

        var adminError = await CustomerPaymentRules.ValidateActingUserEligibilityAsync(
            masterDb, companyId, currentUser, requireAdmin: true, cancellationToken);
        if (adminError is not null)
        {
            return adminError;
        }

        var (tenantDb, tenantError) = await CreateTenantDbAsync(
            tenantDbContextFactory, companyId, companyDatabaseId, cancellationToken);
        if (tenantError is not null)
        {
            return tenantError;
        }

        await using var db = tenantDb!;

        return await ExecuteSerializableAsync(db, async (transaction, ct) =>
        {
            var payment = await db.CustomerPayments
                .Include(p => p.Customer)
                .ThenInclude(c => c.Lead)
                .Include(p => p.SalesOpportunity)
                .ThenInclude(so => so.Property)
                .Include(p => p.Offer)
                .FirstOrDefaultAsync(p => p.CustomerPaymentId == paymentId, ct);

            var decision = CustomerPaymentRules.EvaluateReversal(
                currentUser,
                companyId,
                payment,
                targetStatus,
                request?.Reason);

            if (!decision.IsAllowed)
            {
                await transaction.RollbackAsync(ct);
                return CustomerPaymentRules.ToHttpResult(decision);
            }

            var oldStatus = payment!.Status;
            CustomerPaymentRules.ApplyReversal(
                payment,
                targetStatus,
                request!.Reason!,
                currentUser.UserId!,
                DateTime.UtcNow);

            await auditRecorder.AddAsync(
                db,
                currentUser,
                new AuditLogEntry(
                    string.Equals(targetStatus, CustomerPaymentStatuses.Refunded, StringComparison.OrdinalIgnoreCase)
                        ? AuditActions.PaymentRefunded
                        : AuditActions.PaymentVoided,
                    AuditEntityTypes.Payment,
                    payment.CustomerPaymentId.ToString(),
                    $"{payment.PaymentCode} — {payment.SalesOpportunity.OpportunityCode}",
                    $"{(string.Equals(targetStatus, CustomerPaymentStatuses.Refunded, StringComparison.OrdinalIgnoreCase) ? "Refunded" : "Voided")} payment '{payment.PaymentCode}'.",
                    OldValues: new Dictionary<string, object?> { ["Status"] = oldStatus },
                    NewValues: new Dictionary<string, object?>
                    {
                        ["Status"] = payment.Status,
                        ["StatusReason"] = payment.StatusReason,
                    }),
                ct);

            await db.SaveChangesAsync(ct);

            var opportunityPayments = await db.CustomerPayments
                .AsNoTracking()
                .Where(p => p.SalesOpportunityId == payment!.SalesOpportunityId)
                .ToListAsync(ct);

            var summary = CustomerPaymentRules.CalculateBalanceSummary(
                payment!.Offer.OfferAmount,
                opportunityPayments);

            await transaction.CommitAsync(ct);

            var effectiveAgent = !string.IsNullOrWhiteSpace(payment.Customer.Lead?.AssignedAgentUserId)
                ? payment.Customer.Lead.AssignedAgentUserId!
                : payment.AssignedAgentUserId;

            var actorDirectory = await LoadCompanyActorDirectoryAsync(
                masterDb,
                companyId,
                [effectiveAgent, payment.RecordedByUserId, payment.ReversedByUserId],
                ct);

            return Results.Ok(ToResponse(
                payment,
                payment.Customer,
                payment.Customer.Lead!,
                payment.SalesOpportunity,
                payment.SalesOpportunity.Property!,
                payment.Offer,
                summary,
                actorDirectory));
        }, cancellationToken);
    }

    private static IEnumerable<string?> CollectProjectionActorIds(IEnumerable<PaymentProjection> projections)
    {
        foreach (var item in projections)
        {
            var effectiveAgent = !string.IsNullOrWhiteSpace(item.Lead.AssignedAgentUserId)
                ? item.Lead.AssignedAgentUserId
                : item.Payment.AssignedAgentUserId;

            yield return effectiveAgent;
            yield return item.Payment.RecordedByUserId;
            yield return item.Payment.ReversedByUserId;
        }
    }

    private static async Task<IReadOnlyDictionary<string, ResolvedActorInfo>> LoadCompanyActorDirectoryAsync(
        MasterCRMdbContext masterDb,
        int companyId,
        IEnumerable<string?> userIds,
        CancellationToken cancellationToken)
    {
        var distinctIds = userIds
            .Select(TrimOrNull)
            .Where(id => id is not null)
            .Select(id => id!)
            .Distinct(StringComparer.Ordinal)
            .ToList();

        if (distinctIds.Count == 0 || companyId <= 0)
        {
            return new Dictionary<string, ResolvedActorInfo>(StringComparer.Ordinal);
        }

        // Scope strictly to the authenticated route company while still resolving inactive staff
        // for historical audit accuracy without exposing users from other companies.
        var users = await masterDb.Users
            .AsNoTracking()
            .Where(u => u.CompanyId == companyId && distinctIds.Contains(u.Id))
            .Select(u => new
            {
                u.Id,
                u.FirstName,
                u.MiddleName,
                u.LastName,
                u.Email
            })
            .ToListAsync(cancellationToken);

        if (users.Count == 0)
        {
            return new Dictionary<string, ResolvedActorInfo>(StringComparer.Ordinal);
        }

        var resolvedUserIds = users.Select(u => u.Id).ToList();
        var roleRows = await (
            from ur in masterDb.UserRoles.AsNoTracking()
            join r in masterDb.Roles.AsNoTracking() on ur.RoleId equals r.Id
            where resolvedUserIds.Contains(ur.UserId)
            select new
            {
                ur.UserId,
                r.Name,
                r.NormalizedName
            })
            .ToListAsync(cancellationToken);

        var rolesByUserId = roleRows
            .GroupBy(x => x.UserId, StringComparer.Ordinal)
            .ToDictionary(
                g => g.Key,
                g => g.Select(x => TrimOrNull(x.Name) ?? TrimOrNull(x.NormalizedName))
                    .Where(name => name is not null)
                    .Select(name =>
                        string.Equals(name, AppRoles.Admin, StringComparison.OrdinalIgnoreCase) ? AppRoles.Admin :
                        string.Equals(name, AppRoles.Agent, StringComparison.OrdinalIgnoreCase) ? AppRoles.Agent :
                        name!)
                    .OrderBy(name =>
                        string.Equals(name, AppRoles.Admin, StringComparison.Ordinal) ? 0 :
                        string.Equals(name, AppRoles.Agent, StringComparison.Ordinal) ? 1 : 2)
                    .ThenBy(name => name, StringComparer.OrdinalIgnoreCase)
                    .FirstOrDefault(),
                StringComparer.Ordinal);

        var directory = new Dictionary<string, ResolvedActorInfo>(users.Count, StringComparer.Ordinal);
        foreach (var user in users)
        {
            var combinedName = RealEstate.domain.PersonNameFormatter.FormatFullName(user.FirstName, user.MiddleName, user.LastName);
            var fullName = !string.IsNullOrEmpty(combinedName)
                ? combinedName
                : TrimOrNull(user.Email);

            rolesByUserId.TryGetValue(user.Id, out var role);
            directory[user.Id] = new ResolvedActorInfo(fullName, role);
        }

        return directory;
    }

    private static async Task<Dictionary<int, CustomerPaymentRules.DealPaymentSummary>> LoadOpportunityBalanceSummariesAsync(
        TenantCRMdbContext db,
        IReadOnlyList<int> opportunityIds,
        IReadOnlyDictionary<int, decimal> offerAmountsByOpportunityId,
        CancellationToken cancellationToken)
    {
        if (opportunityIds.Count == 0)
        {
            return new Dictionary<int, CustomerPaymentRules.DealPaymentSummary>();
        }

        var allOppPayments = await db.CustomerPayments
            .AsNoTracking()
            .Where(p => opportunityIds.Contains(p.SalesOpportunityId))
            .Select(p => new CustomerPayment
            {
                SalesOpportunityId = p.SalesOpportunityId,
                Status = p.Status,
                Amount = p.Amount
            })
            .ToListAsync(cancellationToken);

        var grouped = allOppPayments
            .GroupBy(p => p.SalesOpportunityId)
            .ToDictionary(g => g.Key, g => g.ToList());

        var result = new Dictionary<int, CustomerPaymentRules.DealPaymentSummary>(opportunityIds.Count);
        foreach (var oppId in opportunityIds)
        {
            var offerAmount = offerAmountsByOpportunityId.TryGetValue(oppId, out var amt) ? amt : 0m;
            var payments = grouped.TryGetValue(oppId, out var list) ? list : (IEnumerable<CustomerPayment>)Array.Empty<CustomerPayment>();
            result[oppId] = CustomerPaymentRules.CalculateBalanceSummary(offerAmount, payments);
        }

        return result;
    }

    private static CustomerPaymentResponse ToResponse(
        CustomerPayment payment,
        Customer customer,
        Lead lead,
        SalesOpportunity opportunity,
        Property property,
        Offer offer,
        CustomerPaymentRules.DealPaymentSummary summary,
        IReadOnlyDictionary<string, ResolvedActorInfo> actorDirectory)
    {
        var effectiveAgentUserId = !string.IsNullOrWhiteSpace(lead.AssignedAgentUserId)
            ? lead.AssignedAgentUserId!
            : payment.AssignedAgentUserId;

        actorDirectory.TryGetValue(effectiveAgentUserId, out var assignedAgentActor);
        actorDirectory.TryGetValue(payment.RecordedByUserId, out var recordedByActor);

        ResolvedActorInfo? reversedByActor = null;
        if (!string.IsNullOrWhiteSpace(payment.ReversedByUserId))
        {
            actorDirectory.TryGetValue(payment.ReversedByUserId, out reversedByActor);
        }

        return new CustomerPaymentResponse
        {
            CustomerPaymentId = payment.CustomerPaymentId,
            PaymentCode = payment.PaymentCode,
            CustomerId = payment.CustomerId,
            CustomerCode = customer.CustomerCode,
            CustomerFullName = RealEstate.domain.PersonNameFormatter.FormatFullName(customer.FirstName, customer.MiddleName, customer.LastName),
            LeadId = lead.LeadId,
            LeadCode = lead.LeadCode,
            SalesOpportunityId = payment.SalesOpportunityId,
            OpportunityCode = opportunity.OpportunityCode,
            OpportunityTitle = opportunity.Title,
            OpportunityStage = opportunity.Stage,
            PropertyId = property.PropertyId,
            PropertyCode = property.PropertyCode,
            PropertyName = property.PropertyName,
            OfferId = payment.OfferId,
            OfferAmount = offer.OfferAmount,
            Amount = payment.Amount,
            PaymentDate = payment.PaymentDate,
            PaymentType = payment.PaymentType,
            PaymentMethod = payment.PaymentMethod,
            ReferenceNumber = payment.ReferenceNumber,
            IdempotencyKey = payment.IdempotencyKey,
            Status = payment.Status,
            StatusReason = payment.StatusReason,
            AssignedAgentUserId = effectiveAgentUserId,
            AssignedAgentFullName = assignedAgentActor?.FullName,
            RecordedByUserId = payment.RecordedByUserId,
            RecordedByFullName = recordedByActor?.FullName,
            RecordedByRole = recordedByActor?.Role,
            ReversedByUserId = payment.ReversedByUserId,
            ReversedByFullName = reversedByActor?.FullName,
            ReversedByRole = reversedByActor?.Role,
            ReversedAt = SpecifyUtc(payment.ReversedAt),
            Notes = payment.Notes,
            CreatedAt = SpecifyUtc(payment.CreatedAt),
            UpdatedAt = SpecifyUtc(payment.UpdatedAt),
            DealTotalCompletedAmount = summary.TotalCompletedAmount,
            DealRemainingBalance = summary.RemainingBalance,
            DealPaymentProgressStatus = summary.PaymentProgressStatus
        };
    }

    private static async Task<IResult> ExecuteSerializableAsync(
        TenantCRMdbContext db,
        Func<IDbContextTransaction, CancellationToken, Task<IResult>> operation,
        CancellationToken cancellationToken)
    {
        for (var attempt = 1; attempt <= MaxSerializableRetries; attempt++)
        {
            IDbContextTransaction? transaction = null;
            try
            {
                transaction = await db.Database.BeginTransactionAsync(
                    IsolationLevel.Serializable,
                    cancellationToken);

                return await operation(transaction, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                await SafeRollbackAsync(transaction);
                throw;
            }
            catch (Exception ex) when (IsTransientSerializationConflict(ex))
            {
                await SafeRollbackAsync(transaction);
                await SafeDisposeTransactionAsync(transaction);
                transaction = null;
                await SafeCloseConnectionAsync(db);
                db.ChangeTracker.Clear();

                if (attempt == MaxSerializableRetries)
                {
                    break;
                }

                await Task.Delay(25 * attempt, cancellationToken);
            }
            finally
            {
                if (transaction is not null)
                {
                    await SafeDisposeTransactionAsync(transaction);
                }
            }
        }

        return Results.Conflict(new
        {
            message = "The operation conflicted with a concurrent update. Please retry."
        });
    }

    private static async Task SafeRollbackAsync(IDbContextTransaction? transaction)
    {
        if (transaction is null)
        {
            return;
        }

        try
        {
            await transaction.RollbackAsync(CancellationToken.None);
        }
        catch
        {
            // Ignore rollback errors when the transaction was already rolled back or aborted by SQL Server.
        }
    }

    private static async Task SafeDisposeTransactionAsync(IDbContextTransaction? transaction)
    {
        if (transaction is null)
        {
            return;
        }

        try
        {
            await transaction.DisposeAsync();
        }
        catch
        {
            // Ignore dispose errors when a zombied transaction is torn down after SQL deadlock/abort.
        }
    }

    private static async Task SafeCloseConnectionAsync(TenantCRMdbContext db)
    {
        try
        {
            await db.Database.CloseConnectionAsync();
        }
        catch
        {
            // Best-effort reset of pooled connection state between retry attempts.
        }
    }

    private static bool ContainsSqlError(Exception? exception, params int[] errorNumbers)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is SqlException sqlEx)
            {
                if (Array.IndexOf(errorNumbers, sqlEx.Number) >= 0)
                {
                    return true;
                }

                foreach (SqlError error in sqlEx.Errors)
                {
                    if (Array.IndexOf(errorNumbers, error.Number) >= 0)
                    {
                        return true;
                    }
                }
            }
        }

        return false;
    }

    private static bool IsTransientSerializationConflict(Exception ex) =>
        ContainsSqlError(ex, SqlDeadlockErrorNumber, SqlLockTimeoutErrorNumber) ||
        RecordCodeLockConcurrencyException.IsTransientException(ex);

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

    private static bool IsDuplicateKeyError(DbUpdateException ex) =>
        ex.InnerException is SqlException { Number: 2601 or 2627 };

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
