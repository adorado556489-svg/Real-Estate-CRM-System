using Microsoft.EntityFrameworkCore;
using RealEstate.domain.entities;
using System;
using System.Collections.Generic;
using System.Text;

namespace RealEstate.infrastructure.data
{
    public class TenantCRMdbContext : DbContext
    {
        public DbSet<Property> Properties => Set<Property>();

        public DbSet<Lead> Leads => Set<Lead>();

        public DbSet<Customer> Customers => Set<Customer>();

        public DbSet<BuyerInquiry> BuyerInquiries => Set<BuyerInquiry>();

        public DbSet<PropertySubmission> PropertySubmissions => Set<PropertySubmission>();

        public DbSet<CustomerInteraction> CustomerInteractions => Set<CustomerInteraction>();

        public DbSet<FollowUpActivity> FollowUpActivities => Set<FollowUpActivity>();

        public DbSet<ViewingAppointment> ViewingAppointments => Set<ViewingAppointment>();

        public DbSet<SalesOpportunity> SalesOpportunities => Set<SalesOpportunity>();

        public DbSet<Offer> Offers => Set<Offer>();

        public DbSet<CustomerPayment> CustomerPayments => Set<CustomerPayment>();

        public DbSet<CommissionRule> CommissionRules => Set<CommissionRule>();

        public DbSet<AgentCommission> AgentCommissions => Set<AgentCommission>();

        public DbSet<AuditLog> AuditLogs => Set<AuditLog>();

        public DbSet<CustomerDocument> CustomerDocuments => Set<CustomerDocument>();

        public DbSet<CustomerDocumentVersion> CustomerDocumentVersions => Set<CustomerDocumentVersion>();

        public DbSet<CustomerDocumentReviewHistory> CustomerDocumentReviewHistories => Set<CustomerDocumentReviewHistory>();

        public DbSet<LoyaltyTierConfig> LoyaltyTierConfigs => Set<LoyaltyTierConfig>();

        public DbSet<CustomerLoyaltyProfile> CustomerLoyaltyProfiles => Set<CustomerLoyaltyProfile>();

        public DbSet<CustomerLoyaltyHistory> CustomerLoyaltyHistories => Set<CustomerLoyaltyHistory>();

        public DbSet<LoyaltyRecalculationRequest> LoyaltyRecalculationRequests => Set<LoyaltyRecalculationRequest>();

        public DbSet<LoyaltyTierBenefit> LoyaltyTierBenefits => Set<LoyaltyTierBenefit>();

        public DbSet<Promotion> Promotions => Set<Promotion>();

        public DbSet<CustomerBenefitRedemption> CustomerBenefitRedemptions => Set<CustomerBenefitRedemption>();

        public DbSet<RecordCodeSequence> RecordCodeSequences => Set<RecordCodeSequence>();

        public TenantCRMdbContext(
            DbContextOptions<TenantCRMdbContext> options)
            : base(options)
        {
        }

        protected override void OnModelCreating(ModelBuilder builder)
        {
            base.OnModelCreating(builder);

            builder.Entity<Property>(entity =>
            {
                entity.HasKey(x => x.PropertyId);

                entity.Property(x => x.PropertyCode)
                    .HasMaxLength(50)
                    .IsRequired();

                entity.Property(x => x.PropertyName)
                    .HasMaxLength(200)
                    .IsRequired();

                entity.Property(x => x.PropertyType)
                    .HasMaxLength(50)
                    .IsRequired();

                entity.Property(x => x.Address)
                    .HasMaxLength(300)
                    .IsRequired();

                entity.Property(x => x.Price)
                    .HasPrecision(18, 2);

                entity.Property(x => x.Description)
                    .HasMaxLength(2000);

                // Same size as AspNetUsers.Id in MasterCRM. No foreign key across databases.
                entity.Property(x => x.AssignedAgentUserId)
                    .HasMaxLength(450);

                entity.Property(x => x.ListingStatus)
                    .HasMaxLength(20)
                    .IsRequired()
                    .HasDefaultValue(PropertyListingStatuses.Draft);

                entity.Property(x => x.ReviewedByUserId)
                    .HasMaxLength(450);

                entity.Property(x => x.ReviewNotes)
                    .HasMaxLength(1000);

                entity.Property(x => x.RejectionReason)
                    .HasMaxLength(1000);

                entity.Property(x => x.RequiresRepresentativeAuthorization)
                    .HasDefaultValue(false)
                    .ValueGeneratedNever();

                entity.HasOne(x => x.SellerLead)
                    .WithMany(x => x.SellerProperties)
                    .HasForeignKey(x => x.SellerLeadId)
                    .OnDelete(DeleteBehavior.Restrict);

                entity.HasIndex(x => x.PropertyCode)
                    .IsUnique();

                entity.HasIndex(x => x.ListingStatus);

                entity.HasIndex(x => x.AssignedAgentUserId);

                entity.HasIndex(x => x.SellerLeadId)
                    .HasDatabaseName("IX_Properties_SellerLeadId");

                entity.ToTable(t =>
                {
                    t.HasCheckConstraint(
                        "CK_Properties_ListingStatus",
                        "[ListingStatus] IN (N'Draft', N'PendingReview', N'Approved', N'Rejected', N'Published', N'Unpublished')");
                });
            });

            builder.Entity<Lead>(entity =>
            {
                entity.HasKey(x => x.LeadId);

                entity.Property(x => x.LeadCode)
                    .HasMaxLength(50)
                    .IsRequired();

                entity.Property(x => x.LeadType)
                    .HasMaxLength(20)
                    .IsRequired();

                entity.Property(x => x.FirstName)
                    .HasMaxLength(100)
                    .IsRequired();

                entity.Property(x => x.MiddleName)
                    .HasMaxLength(100);

                entity.Property(x => x.LastName)
                    .HasMaxLength(100)
                    .IsRequired();

                entity.Property(x => x.Email)
                    .HasMaxLength(256);

                entity.Property(x => x.PhoneNumber)
                    .HasMaxLength(30);

                entity.Property(x => x.Status)
                    .HasMaxLength(20)
                    .IsRequired();

                entity.Property(x => x.Source)
                    .HasMaxLength(50);

                entity.Property(x => x.Notes)
                    .HasMaxLength(1000);

                entity.Property(x => x.ReferralNotes)
                    .HasMaxLength(500);

                // Same size as AspNetUsers.Id in MasterCRM. No foreign key across databases.
                entity.Property(x => x.AssignedAgentUserId)
                    .HasMaxLength(450);

                entity.HasOne(x => x.ReferredByCustomer)
                    .WithMany(x => x.ReferredLeads)
                    .HasForeignKey(x => x.ReferredByCustomerId)
                    .OnDelete(DeleteBehavior.Restrict)
                    .IsRequired(false);

                entity.HasIndex(x => x.LeadCode)
                    .IsUnique();

                entity.HasIndex(x => new { x.LeadType, x.Status });

                entity.HasIndex(x => x.AssignedAgentUserId);

                entity.HasIndex(x => x.ReferredByCustomerId)
                    .HasDatabaseName("IX_Leads_ReferredByCustomerId");

                entity.ToTable(t =>
                {
                    t.HasCheckConstraint(
                        "CK_Leads_LeadType",
                        "[LeadType] IN (N'Buyer', N'Seller')");

                    t.HasCheckConstraint(
                        "CK_Leads_Status",
                        "[Status] IN (N'New', N'Contacted', N'Qualified', N'Closed', N'Lost')");

                    t.HasCheckConstraint(
                        "CK_Leads_ReferralNotes_NotBlankWhenPresent",
                        "[ReferralNotes] IS NULL OR LEN(LTRIM(RTRIM([ReferralNotes]))) > 0");

                    t.HasCheckConstraint(
                        "CK_Leads_ReferralNotes_RequiresReferrer",
                        "[ReferralNotes] IS NULL OR [ReferredByCustomerId] IS NOT NULL");
                });
            });

            builder.Entity<Customer>(entity =>
            {
                entity.HasKey(x => x.CustomerId);

                entity.Property(x => x.CustomerCode)
                    .HasMaxLength(50)
                    .IsRequired();

                entity.Property(x => x.CustomerType)
                    .HasMaxLength(20)
                    .IsRequired();

                entity.Property(x => x.FirstName)
                    .HasMaxLength(100)
                    .IsRequired();

                entity.Property(x => x.MiddleName)
                    .HasMaxLength(100);

                entity.Property(x => x.LastName)
                    .HasMaxLength(100)
                    .IsRequired();

                entity.Property(x => x.Email)
                    .HasMaxLength(256);

                entity.Property(x => x.PhoneNumber)
                    .HasMaxLength(30);

                entity.Property(x => x.Notes)
                    .HasMaxLength(1000);

                // Same size as AspNetUsers.Id in MasterCRM. No foreign key across databases.
                entity.Property(x => x.AssignedAgentUserId)
                    .HasMaxLength(450)
                    .IsRequired();

                // Same size as AspNetUsers.Id in MasterCRM. No foreign key across databases.
                entity.Property(x => x.ConvertedByUserId)
                    .HasMaxLength(450)
                    .IsRequired();

                entity.Property(x => x.Status)
                    .HasMaxLength(20)
                    .IsRequired()
                    .HasDefaultValue(CustomerStatuses.Active);

                entity.HasOne(x => x.Lead)
                    .WithOne(x => x.Customer)
                    .HasForeignKey<Customer>(x => x.LeadId)
                    .OnDelete(DeleteBehavior.Restrict);

                entity.HasIndex(x => x.LeadId)
                    .IsUnique()
                    .HasDatabaseName("UX_Customers_LeadId");

                entity.HasIndex(x => x.CustomerCode)
                    .IsUnique()
                    .HasDatabaseName("UX_Customers_CustomerCode");

                entity.HasIndex(x => x.AssignedAgentUserId);

                entity.HasIndex(x => new { x.CustomerType, x.Status });

                entity.HasIndex(x => x.ConvertedAt);

                entity.ToTable(t =>
                {
                    t.HasCheckConstraint(
                        "CK_Customers_CustomerType",
                        "[CustomerType] IN (N'Buyer', N'Seller')");

                    t.HasCheckConstraint(
                        "CK_Customers_Status",
                        "[Status] IN (N'Active', N'Inactive')");

                    t.HasCheckConstraint(
                        "CK_Customers_AssignedAgentUserId_NotBlank",
                        "LEN(LTRIM(RTRIM([AssignedAgentUserId]))) > 0");

                    t.HasCheckConstraint(
                        "CK_Customers_ConvertedByUserId_NotBlank",
                        "LEN(LTRIM(RTRIM([ConvertedByUserId]))) > 0");
                });
            });

            builder.Entity<BuyerInquiry>(entity =>
            {
                entity.HasKey(x => x.BuyerInquiryId);

                entity.Property(x => x.InquiryCode)
                    .HasMaxLength(50)
                    .IsRequired();

                entity.Property(x => x.PreferredPropertyType)
                    .HasMaxLength(50);

                entity.Property(x => x.PreferredLocation)
                    .HasMaxLength(200);

                entity.Property(x => x.MinBudget)
                    .HasPrecision(18, 2);

                entity.Property(x => x.MaxBudget)
                    .HasPrecision(18, 2);

                entity.Property(x => x.Message)
                    .HasMaxLength(1000);

                entity.HasOne(x => x.Lead)
                    .WithMany(x => x.BuyerInquiries)
                    .HasForeignKey(x => x.LeadId)
                    .OnDelete(DeleteBehavior.Cascade);

                // Deleting a Property keeps the inquiry and clears its PropertyId.
                entity.HasOne(x => x.Property)
                    .WithMany()
                    .HasForeignKey(x => x.PropertyId)
                    .OnDelete(DeleteBehavior.SetNull);

                entity.HasIndex(x => x.InquiryCode)
                    .IsUnique()
                    .HasDatabaseName("UX_BuyerInquiries_InquiryCode");

                entity.ToTable(t =>
                {
                    t.HasCheckConstraint(
                        "CK_BuyerInquiries_InquiryCode_NotBlank",
                        "LEN(LTRIM(RTRIM([InquiryCode]))) > 0");
                });
            });

            builder.Entity<PropertySubmission>(entity =>
            {
                entity.HasKey(x => x.PropertySubmissionId);

                entity.Property(x => x.SubmissionCode)
                    .HasMaxLength(50)
                    .IsRequired();

                entity.Property(x => x.PropertyName)
                    .HasMaxLength(200)
                    .IsRequired();

                entity.Property(x => x.PropertyType)
                    .HasMaxLength(50)
                    .IsRequired();

                entity.Property(x => x.Address)
                    .HasMaxLength(300)
                    .IsRequired();

                entity.Property(x => x.AskingPrice)
                    .HasPrecision(18, 2);

                entity.Property(x => x.Description)
                    .HasMaxLength(1000);

                entity.Property(x => x.Status)
                    .HasMaxLength(20)
                    .IsRequired();

                entity.HasOne(x => x.Lead)
                    .WithMany(x => x.PropertySubmissions)
                    .HasForeignKey(x => x.LeadId)
                    .OnDelete(DeleteBehavior.Cascade);

                entity.HasIndex(x => x.SubmissionCode)
                    .IsUnique()
                    .HasDatabaseName("UX_PropertySubmissions_SubmissionCode");

                entity.HasIndex(x => x.Status);

                entity.ToTable(t =>
                {
                    t.HasCheckConstraint(
                        "CK_PropertySubmissions_SubmissionCode_NotBlank",
                        "LEN(LTRIM(RTRIM([SubmissionCode]))) > 0");

                    t.HasCheckConstraint(
                        "CK_PropertySubmissions_Status",
                        "[Status] IN (N'Pending', N'Accepted', N'Rejected')");
                });
            });

            builder.Entity<CustomerInteraction>(entity =>
            {
                entity.HasKey(x => x.CustomerInteractionId);

                entity.Property(x => x.InteractionType)
                    .HasMaxLength(20)
                    .IsRequired();

                entity.Property(x => x.Subject)
                    .HasMaxLength(200);

                entity.Property(x => x.Notes)
                    .HasMaxLength(2000)
                    .IsRequired();

                entity.Property(x => x.Outcome)
                    .HasMaxLength(200);

                entity.Property(x => x.RecordedByUserId)
                    .HasMaxLength(450);

                entity.HasOne(x => x.Lead)
                    .WithMany(x => x.CustomerInteractions)
                    .HasForeignKey(x => x.LeadId)
                    .OnDelete(DeleteBehavior.Cascade);

                // Supports "interactions for this lead, newest first".
                entity.HasIndex(x => new { x.LeadId, x.InteractionDate });

                entity.ToTable(t =>
                {
                    t.HasCheckConstraint(
                        "CK_CustomerInteractions_InteractionType",
                        "[InteractionType] IN (N'Call', N'Email', N'Meeting', N'SiteVisit', N'Message')");
                });
            });

            builder.Entity<FollowUpActivity>(entity =>
            {
                entity.HasKey(x => x.FollowUpActivityId);

                entity.Property(x => x.Title)
                    .HasMaxLength(200)
                    .IsRequired();

                entity.Property(x => x.Description)
                    .HasMaxLength(1000);

                entity.Property(x => x.Status)
                    .HasMaxLength(20)
                    .IsRequired();

                entity.Property(x => x.AssignedAgentUserId)
                    .HasMaxLength(450);

                entity.HasOne(x => x.Lead)
                    .WithMany(x => x.FollowUpActivities)
                    .HasForeignKey(x => x.LeadId)
                    .OnDelete(DeleteBehavior.Cascade);

                // Supports "pending follow-ups due soon" and "my follow-ups".
                entity.HasIndex(x => new { x.Status, x.DueDate });

                entity.HasIndex(x => x.AssignedAgentUserId);

                entity.ToTable(t =>
                {
                    t.HasCheckConstraint(
                        "CK_FollowUpActivities_Status",
                        "[Status] IN (N'Pending', N'Completed', N'Cancelled')");
                });
            });

            builder.Entity<ViewingAppointment>(entity =>
            {
                entity.HasKey(x => x.ViewingAppointmentId);

                entity.Property(x => x.AppointmentCode)
                    .HasMaxLength(50)
                    .IsRequired();

                // Same size as AspNetUsers.Id in MasterCRM. No foreign key across databases.
                entity.Property(x => x.AssignedAgentUserId)
                    .HasMaxLength(450)
                    .IsRequired();

                entity.Property(x => x.Status)
                    .HasMaxLength(20)
                    .IsRequired()
                    .HasDefaultValue(ViewingAppointmentStatuses.Scheduled);

                entity.Property(x => x.Notes)
                    .HasMaxLength(1000);

                entity.Property(x => x.OutcomeNotes)
                    .HasMaxLength(1000);

                entity.Property(x => x.CancellationReason)
                    .HasMaxLength(500);

                entity.HasOne(x => x.Property)
                    .WithMany(x => x.ViewingAppointments)
                    .HasForeignKey(x => x.PropertyId)
                    .OnDelete(DeleteBehavior.Restrict);

                entity.HasOne(x => x.Lead)
                    .WithMany(x => x.ViewingAppointments)
                    .HasForeignKey(x => x.LeadId)
                    .OnDelete(DeleteBehavior.Restrict);

                entity.HasIndex(x => x.AppointmentCode)
                    .IsUnique()
                    .HasDatabaseName("UX_ViewingAppointments_AppointmentCode");

                // Supports agent schedule lookups and double-booking conflict checks.
                entity.HasIndex(x => new { x.AssignedAgentUserId, x.ScheduledStartAt, x.ScheduledEndAt });

                // Supports property schedule lookups and slot conflict checks.
                entity.HasIndex(x => new { x.PropertyId, x.ScheduledStartAt, x.ScheduledEndAt });

                entity.HasIndex(x => x.LeadId);

                entity.HasIndex(x => new { x.Status, x.ScheduledStartAt });

                entity.ToTable(t =>
                {
                    t.HasCheckConstraint(
                        "CK_ViewingAppointments_AppointmentCode_NotBlank",
                        "LEN(LTRIM(RTRIM([AppointmentCode]))) > 0");

                    t.HasCheckConstraint(
                        "CK_ViewingAppointments_Status",
                        "[Status] IN (N'Scheduled', N'Confirmed', N'Completed', N'Cancelled', N'NoShow')");

                    t.HasCheckConstraint(
                        "CK_ViewingAppointments_TimeRange",
                        "[ScheduledEndAt] > [ScheduledStartAt]");
                });
            });

            builder.Entity<SalesOpportunity>(entity =>
            {
                entity.HasKey(x => x.SalesOpportunityId);

                entity.Property(x => x.OpportunityCode)
                    .HasMaxLength(50)
                    .IsRequired();

                entity.Property(x => x.Title)
                    .HasMaxLength(200)
                    .IsRequired();

                // Same size as AspNetUsers.Id in MasterCRM. No foreign key across databases.
                entity.Property(x => x.AssignedAgentUserId)
                    .HasMaxLength(450)
                    .IsRequired();

                entity.Property(x => x.Stage)
                    .HasMaxLength(20)
                    .IsRequired()
                    .HasDefaultValue(SalesOpportunityStages.Prospecting);

                entity.Property(x => x.EstimatedValue)
                    .HasPrecision(18, 2);

                entity.Property(x => x.ExpectedCloseDate)
                    .HasColumnType("date");

                entity.Property(x => x.Notes)
                    .HasMaxLength(1000);

                entity.Property(x => x.ClosedAmount)
                    .HasPrecision(18, 2);

                entity.Property(x => x.LossReason)
                    .HasMaxLength(500);

                entity.Property(x => x.OutcomeNotes)
                    .HasMaxLength(1000);

                entity.Property(x => x.CancellationReason)
                    .HasMaxLength(500);

                entity.HasOne(x => x.Lead)
                    .WithMany(x => x.SalesOpportunities)
                    .HasForeignKey(x => x.LeadId)
                    .OnDelete(DeleteBehavior.Restrict);

                entity.HasOne(x => x.Property)
                    .WithMany(x => x.SalesOpportunities)
                    .HasForeignKey(x => x.PropertyId)
                    .OnDelete(DeleteBehavior.Restrict);

                entity.HasIndex(x => x.OpportunityCode)
                    .IsUnique();

                // Supports Agent "my opportunities" queries filtered by stage.
                entity.HasIndex(x => new { x.AssignedAgentUserId, x.Stage });

                // Supports Admin pipeline and forecast queries.
                entity.HasIndex(x => new { x.Stage, x.ExpectedCloseDate });

                entity.HasIndex(x => x.LeadId);

                entity.HasIndex(x => x.PropertyId);

                // Prevents duplicate active open opportunities for the same Lead and Property
                // while allowing historical cancelled or archived records.
                entity.HasIndex(x => new { x.LeadId, x.PropertyId })
                    .HasDatabaseName("UX_SalesOpportunities_Lead_Property_Open")
                    .IsUnique()
                    .HasFilter("[IsActive] = 1 AND [Stage] IN (N'Prospecting', N'Qualified', N'Viewing', N'Negotiation', N'OnHold')");

                // Guarantees at most one active Won opportunity per Property.
                entity.HasIndex(x => x.PropertyId, "UX_SalesOpportunities_Property_Won")
                    .IsUnique()
                    .HasFilter("[IsActive] = 1 AND [Stage] = N'Won'");

                entity.ToTable(t =>
                {
                    t.HasCheckConstraint(
                        "CK_SalesOpportunities_Stage",
                        "[Stage] IN (N'Prospecting', N'Qualified', N'Viewing', N'Negotiation', N'OnHold', N'Won', N'Lost', N'Cancelled')");

                    t.HasCheckConstraint(
                        "CK_SalesOpportunities_EstimatedValue",
                        "[EstimatedValue] IS NULL OR [EstimatedValue] > 0");

                    t.HasCheckConstraint(
                        "CK_SalesOpportunities_Cancellation",
                        "([Stage] = N'Cancelled' AND [CancelledAt] IS NOT NULL) OR ([Stage] <> N'Cancelled' AND [CancelledAt] IS NULL)");

                    t.HasCheckConstraint(
                        "CK_SalesOpportunities_ClosedOutcome",
                        "([Stage] = N'Won' AND [ClosedAt] IS NOT NULL AND [ClosedAmount] IS NOT NULL AND [ClosedAmount] > 0 AND [LossReason] IS NULL) OR ([Stage] = N'Lost' AND [ClosedAt] IS NOT NULL AND [ClosedAmount] IS NULL AND [LossReason] IS NOT NULL AND LTRIM(RTRIM([LossReason])) <> N'') OR ([Stage] NOT IN (N'Won', N'Lost') AND [ClosedAt] IS NULL AND [ClosedAmount] IS NULL AND [LossReason] IS NULL AND [OutcomeNotes] IS NULL)");
                });
            });

            builder.Entity<Offer>(entity =>
            {
                entity.HasKey(x => x.OfferId);

                entity.Property(x => x.OfferCode)
                    .HasMaxLength(50)
                    .IsRequired();

                entity.Property(x => x.OfferAmount)
                    .HasPrecision(18, 2);

                entity.Property(x => x.Status)
                    .HasMaxLength(20)
                    .IsRequired()
                    .HasDefaultValue(OfferStatuses.Draft);

                entity.Property(x => x.FinancingType)
                    .HasMaxLength(50);

                entity.Property(x => x.RequiresSourceOfFundsVerification)
                    .HasDefaultValue(false)
                    .ValueGeneratedNever();

                entity.Property(x => x.RequiredAdditionalDocumentTypes)
                    .HasMaxLength(200);

                entity.Property(x => x.ProposedClosingDate)
                    .HasColumnType("date");

                entity.Property(x => x.ExpirationDate)
                    .HasColumnType("date");

                entity.Property(x => x.TermsAndConditions)
                    .HasMaxLength(2000);

                entity.Property(x => x.DecisionNotes)
                    .HasMaxLength(1000);

                entity.Property(x => x.WithdrawalReason)
                    .HasMaxLength(500);

                entity.HasOne(x => x.SalesOpportunity)
                    .WithMany(x => x.Offers)
                    .HasForeignKey(x => x.SalesOpportunityId)
                    .OnDelete(DeleteBehavior.Restrict);

                entity.HasIndex(x => x.OfferCode)
                    .IsUnique()
                    .HasDatabaseName("UX_Offers_OfferCode");

                entity.HasIndex(x => new { x.SalesOpportunityId, x.CreatedAt })
                    .HasDatabaseName("IX_Offers_SalesOpportunityId_CreatedAt");

                entity.HasIndex(x => new { x.Status, x.ExpirationDate })
                    .HasDatabaseName("IX_Offers_Status_ExpirationDate");

                // Allows at most one active Submitted offer per SalesOpportunity.
                entity.HasIndex(x => x.SalesOpportunityId, "UX_Offers_SalesOpportunity_Submitted")
                    .IsUnique()
                    .HasFilter("[IsActive] = 1 AND [Status] = N'Submitted'");

                // Allows at most one active Accepted offer per SalesOpportunity.
                entity.HasIndex(x => x.SalesOpportunityId, "UX_Offers_SalesOpportunity_Accepted")
                    .IsUnique()
                    .HasFilter("[IsActive] = 1 AND [Status] = N'Accepted'");

                entity.ToTable(t =>
                {
                    t.HasCheckConstraint(
                        "CK_Offers_OfferCode_NotBlank",
                        "LEN(LTRIM(RTRIM([OfferCode]))) > 0");

                    t.HasCheckConstraint(
                        "CK_Offers_Status",
                        "[Status] IN (N'Draft', N'Submitted', N'Accepted', N'Rejected', N'Withdrawn', N'Expired')");

                    t.HasCheckConstraint(
                        "CK_Offers_OfferAmount",
                        "[OfferAmount] > 0");

                    t.HasCheckConstraint(
                        "CK_Offers_DateOrder",
                        "[ExpirationDate] IS NULL OR [ProposedClosingDate] IS NULL OR [ProposedClosingDate] >= [ExpirationDate]");

                    t.HasCheckConstraint(
                        "CK_Offers_SubmittedTimestamp",
                        "([Status] = N'Draft' AND [SubmittedAt] IS NULL) OR ([Status] IN (N'Submitted', N'Accepted', N'Rejected', N'Expired') AND [SubmittedAt] IS NOT NULL) OR ([Status] = N'Withdrawn')");

                    t.HasCheckConstraint(
                        "CK_Offers_DecisionTimestamp",
                        "([Status] IN (N'Accepted', N'Rejected') AND [RespondedAt] IS NOT NULL) OR ([Status] NOT IN (N'Accepted', N'Rejected') AND [RespondedAt] IS NULL)");

                    t.HasCheckConstraint(
                        "CK_Offers_WithdrawalTimestamp",
                        "([Status] = N'Withdrawn' AND [WithdrawnAt] IS NOT NULL) OR ([Status] <> N'Withdrawn' AND [WithdrawnAt] IS NULL)");
                });
            });

            builder.Entity<CustomerPayment>(entity =>
            {
                entity.HasKey(x => x.CustomerPaymentId);

                entity.Property(x => x.PaymentCode)
                    .HasMaxLength(50)
                    .IsRequired();

                entity.Property(x => x.Amount)
                    .HasPrecision(18, 2);

                entity.Property(x => x.PaymentDate)
                    .HasColumnType("date");

                entity.Property(x => x.PaymentType)
                    .HasMaxLength(30)
                    .IsRequired();

                entity.Property(x => x.PaymentMethod)
                    .HasMaxLength(30)
                    .IsRequired();

                entity.Property(x => x.ReferenceNumber)
                    .HasMaxLength(100);

                entity.Property(x => x.IdempotencyKey)
                    .HasMaxLength(64);

                entity.Property(x => x.Status)
                    .HasMaxLength(20)
                    .IsRequired()
                    .HasDefaultValue(CustomerPaymentStatuses.Completed);

                entity.Property(x => x.StatusReason)
                    .HasMaxLength(500);

                // Same size as AspNetUsers.Id in MasterCRM. No foreign key across databases.
                entity.Property(x => x.AssignedAgentUserId)
                    .HasMaxLength(450)
                    .IsRequired();

                // Same size as AspNetUsers.Id in MasterCRM. No foreign key across databases.
                entity.Property(x => x.RecordedByUserId)
                    .HasMaxLength(450)
                    .IsRequired();

                // Same size as AspNetUsers.Id in MasterCRM. No foreign key across databases.
                entity.Property(x => x.ReversedByUserId)
                    .HasMaxLength(450);

                entity.Property(x => x.Notes)
                    .HasMaxLength(1000);

                entity.HasOne(x => x.Customer)
                    .WithMany(x => x.Payments)
                    .HasForeignKey(x => x.CustomerId)
                    .OnDelete(DeleteBehavior.Restrict);

                entity.HasOne(x => x.SalesOpportunity)
                    .WithMany(x => x.Payments)
                    .HasForeignKey(x => x.SalesOpportunityId)
                    .OnDelete(DeleteBehavior.Restrict);

                entity.HasOne(x => x.Offer)
                    .WithMany(x => x.Payments)
                    .HasForeignKey(x => x.OfferId)
                    .OnDelete(DeleteBehavior.Restrict);

                entity.HasIndex(x => x.PaymentCode)
                    .IsUnique()
                    .HasDatabaseName("UX_CustomerPayments_PaymentCode");

                entity.HasIndex(x => x.IdempotencyKey)
                    .IsUnique()
                    .HasDatabaseName("UX_CustomerPayments_IdempotencyKey")
                    .HasFilter("[IdempotencyKey] IS NOT NULL");

                entity.HasIndex(x => new { x.PaymentMethod, x.ReferenceNumber })
                    .IsUnique()
                    .HasDatabaseName("UX_CustomerPayments_Method_Reference_Completed")
                    .HasFilter("[ReferenceNumber] IS NOT NULL AND [Status] = N'Completed'");

                entity.HasIndex(x => new { x.CustomerId, x.PaymentDate })
                    .HasDatabaseName("IX_CustomerPayments_CustomerId_PaymentDate");

                entity.HasIndex(x => new { x.SalesOpportunityId, x.Status })
                    .HasDatabaseName("IX_CustomerPayments_SalesOpportunityId_Status");

                entity.HasIndex(x => x.OfferId)
                    .HasDatabaseName("IX_CustomerPayments_OfferId");

                entity.HasIndex(x => new { x.AssignedAgentUserId, x.PaymentDate })
                    .HasDatabaseName("IX_CustomerPayments_AssignedAgentUserId_PaymentDate");

                entity.HasIndex(x => new { x.Status, x.PaymentDate })
                    .HasDatabaseName("IX_CustomerPayments_Status_PaymentDate");

                entity.ToTable(t =>
                {
                    t.HasCheckConstraint(
                        "CK_CustomerPayments_Amount",
                        "[Amount] > 0");

                    t.HasCheckConstraint(
                        "CK_CustomerPayments_PaymentCode_NotBlank",
                        "LEN(LTRIM(RTRIM([PaymentCode]))) > 0");

                    t.HasCheckConstraint(
                        "CK_CustomerPayments_Status",
                        "[Status] IN (N'Completed', N'Voided', N'Refunded')");

                    t.HasCheckConstraint(
                        "CK_CustomerPayments_PaymentType",
                        "[PaymentType] IN (N'ReservationFee', N'EarnestMoney', N'DownPayment', N'Installment', N'ClosingBalance', N'FullPayment', N'FinancingDisbursement', N'Other')");

                    t.HasCheckConstraint(
                        "CK_CustomerPayments_PaymentMethod",
                        "[PaymentMethod] IN (N'Cash', N'BankTransfer', N'Check', N'CreditCard', N'OnlinePayment', N'Other')");

                    t.HasCheckConstraint(
                        "CK_CustomerPayments_AssignedAgentUserId_NotBlank",
                        "LEN(LTRIM(RTRIM([AssignedAgentUserId]))) > 0");

                    t.HasCheckConstraint(
                        "CK_CustomerPayments_RecordedByUserId_NotBlank",
                        "LEN(LTRIM(RTRIM([RecordedByUserId]))) > 0");

                    t.HasCheckConstraint(
                        "CK_CustomerPayments_ReversalAudit",
                        "([Status] = N'Completed' AND [ReversedAt] IS NULL AND [ReversedByUserId] IS NULL AND [StatusReason] IS NULL) OR ([Status] IN (N'Voided', N'Refunded') AND [ReversedAt] IS NOT NULL AND [ReversedByUserId] IS NOT NULL AND LEN(LTRIM(RTRIM([ReversedByUserId]))) > 0 AND [StatusReason] IS NOT NULL AND LEN(LTRIM(RTRIM([StatusReason]))) > 0)");
                });
            });

            builder.Entity<CommissionRule>(entity =>
            {
                entity.HasKey(x => x.CommissionRuleId);

                entity.Property(x => x.RuleCode)
                    .HasMaxLength(50)
                    .IsRequired();

                entity.Property(x => x.Name)
                    .HasMaxLength(150)
                    .IsRequired();

                entity.Property(x => x.Description)
                    .HasMaxLength(500);

                entity.Property(x => x.CalculationType)
                    .HasMaxLength(20)
                    .IsRequired()
                    .HasDefaultValue(CommissionCalculationTypes.Percentage);

                entity.Property(x => x.RatePercent)
                    .HasPrecision(7, 4);

                entity.Property(x => x.IsActive)
                    .HasDefaultValue(true)
                    .ValueGeneratedNever();

                // Same size as AspNetUsers.Id in MasterCRM. No foreign key across databases.
                entity.Property(x => x.CreatedByUserId)
                    .HasMaxLength(450)
                    .IsRequired();

                // Same size as AspNetUsers.Id in MasterCRM. No foreign key across databases.
                entity.Property(x => x.UpdatedByUserId)
                    .HasMaxLength(450);

                entity.HasIndex(x => x.RuleCode)
                    .IsUnique()
                    .HasDatabaseName("UX_CommissionRules_RuleCode");

                // Guarantees at most one active company-wide default commission rule at any time.
                entity.HasIndex(x => x.IsActive)
                    .IsUnique()
                    .HasDatabaseName("UX_CommissionRules_SingleActive")
                    .HasFilter("[IsActive] = 1");

                entity.ToTable(t =>
                {
                    t.HasCheckConstraint(
                        "CK_CommissionRules_RuleCode_NotBlank",
                        "LEN(LTRIM(RTRIM([RuleCode]))) > 0");

                    t.HasCheckConstraint(
                        "CK_CommissionRules_Name_NotBlank",
                        "LEN(LTRIM(RTRIM([Name]))) > 0");

                    t.HasCheckConstraint(
                        "CK_CommissionRules_CalculationType",
                        "[CalculationType] IN (N'Percentage')");

                    t.HasCheckConstraint(
                        "CK_CommissionRules_RatePercent",
                        "[RatePercent] > 0 AND [RatePercent] <= 100");

                    t.HasCheckConstraint(
                        "CK_CommissionRules_CreatedByUserId_NotBlank",
                        "LEN(LTRIM(RTRIM([CreatedByUserId]))) > 0");
                });
            });

            builder.Entity<AgentCommission>(entity =>
            {
                entity.HasKey(x => x.AgentCommissionId);

                entity.Property(x => x.CommissionCode)
                    .HasMaxLength(50)
                    .IsRequired();

                // Same size as AspNetUsers.Id in MasterCRM. No foreign key across databases.
                entity.Property(x => x.CreditedAgentUserId)
                    .HasMaxLength(450)
                    .IsRequired();

                entity.Property(x => x.AppliedRuleCode)
                    .HasMaxLength(50)
                    .IsRequired();

                entity.Property(x => x.AppliedRuleName)
                    .HasMaxLength(150)
                    .IsRequired();

                entity.Property(x => x.AppliedCalculationType)
                    .HasMaxLength(20)
                    .IsRequired()
                    .HasDefaultValue(CommissionCalculationTypes.Percentage);

                entity.Property(x => x.AppliedRatePercent)
                    .HasPrecision(7, 4);

                entity.Property(x => x.BasisAmount)
                    .HasPrecision(18, 2);

                entity.Property(x => x.CommissionAmount)
                    .HasPrecision(18, 2);

                entity.Property(x => x.Status)
                    .HasMaxLength(20)
                    .IsRequired()
                    .HasDefaultValue(AgentCommissionStatuses.Pending);

                entity.Property(x => x.EarnedDate)
                    .HasColumnType("date");

                entity.Property(x => x.IdempotencyKey)
                    .HasMaxLength(64);

                entity.Property(x => x.Notes)
                    .HasMaxLength(1000);

                // Same size as AspNetUsers.Id in MasterCRM. No foreign key across databases.
                entity.Property(x => x.CreatedByUserId)
                    .HasMaxLength(450)
                    .IsRequired();

                entity.Property(x => x.ApprovedByUserId)
                    .HasMaxLength(450);

                entity.Property(x => x.PaidByUserId)
                    .HasMaxLength(450);

                entity.Property(x => x.PayoutDate)
                    .HasColumnType("date");

                entity.Property(x => x.PayoutMethod)
                    .HasMaxLength(30);

                entity.Property(x => x.PayoutReference)
                    .HasMaxLength(100);

                entity.Property(x => x.CancelledByUserId)
                    .HasMaxLength(450);

                entity.Property(x => x.CancellationReason)
                    .HasMaxLength(500);

                entity.HasOne(x => x.SalesOpportunity)
                    .WithMany()
                    .HasForeignKey(x => x.SalesOpportunityId)
                    .OnDelete(DeleteBehavior.Restrict);

                entity.HasOne(x => x.Offer)
                    .WithMany()
                    .HasForeignKey(x => x.OfferId)
                    .OnDelete(DeleteBehavior.Restrict);

                entity.HasOne(x => x.CommissionRule)
                    .WithMany()
                    .HasForeignKey(x => x.CommissionRuleId)
                    .OnDelete(DeleteBehavior.Restrict);

                entity.HasIndex(x => x.CommissionCode)
                    .IsUnique()
                    .HasDatabaseName("UX_AgentCommissions_CommissionCode");

                // Guarantees at most one active (Pending, Approved, or Paid) commission per Won opportunity,
                // while allowing re-creation if a prior Pending or Approved record was Cancelled.
                entity.HasIndex(x => x.SalesOpportunityId)
                    .IsUnique()
                    .HasDatabaseName("UX_AgentCommissions_SalesOpportunity_Active")
                    .HasFilter("[Status] IN (N'Pending', N'Approved', N'Paid')");

                entity.HasIndex(x => x.IdempotencyKey)
                    .IsUnique()
                    .HasDatabaseName("UX_AgentCommissions_IdempotencyKey")
                    .HasFilter("[IdempotencyKey] IS NOT NULL");

                entity.HasIndex(x => new { x.CreditedAgentUserId, x.Status, x.EarnedDate })
                    .HasDatabaseName("IX_AgentCommissions_CreditedAgentUserId_Status_EarnedDate");

                entity.HasIndex(x => new { x.Status, x.EarnedDate })
                    .HasDatabaseName("IX_AgentCommissions_Status_EarnedDate");

                entity.HasIndex(x => x.OfferId)
                    .HasDatabaseName("IX_AgentCommissions_OfferId");

                entity.HasIndex(x => x.CommissionRuleId)
                    .HasDatabaseName("IX_AgentCommissions_CommissionRuleId");

                entity.ToTable(t =>
                {
                    t.HasCheckConstraint(
                        "CK_AgentCommissions_Status",
                        "[Status] IN (N'Pending', N'Approved', N'Paid', N'Cancelled')");

                    t.HasCheckConstraint(
                        "CK_AgentCommissions_AppliedCalculationType",
                        "[AppliedCalculationType] IN (N'Percentage')");

                    t.HasCheckConstraint(
                        "CK_AgentCommissions_AppliedRatePercent",
                        "[AppliedRatePercent] > 0 AND [AppliedRatePercent] <= 100");

                    t.HasCheckConstraint(
                        "CK_AgentCommissions_BasisAmount",
                        "[BasisAmount] > 0");

                    t.HasCheckConstraint(
                        "CK_AgentCommissions_CommissionAmount",
                        "[CommissionAmount] >= 0");

                    t.HasCheckConstraint(
                        "CK_AgentCommissions_PayoutMethod",
                        "[PayoutMethod] IS NULL OR [PayoutMethod] IN (N'BankTransfer', N'Check', N'Cash', N'OnlinePayment', N'Other')");

                    t.HasCheckConstraint(
                        "CK_AgentCommissions_RequiredStrings_NotBlank",
                        "LEN(LTRIM(RTRIM([CommissionCode]))) > 0 AND LEN(LTRIM(RTRIM([AppliedRuleCode]))) > 0 AND LEN(LTRIM(RTRIM([AppliedRuleName]))) > 0 AND LEN(LTRIM(RTRIM([CreditedAgentUserId]))) > 0 AND LEN(LTRIM(RTRIM([CreatedByUserId]))) > 0");

                    t.HasCheckConstraint(
                        "CK_AgentCommissions_StatusAudit",
                        "([Status] = N'Pending' AND [ApprovedAt] IS NULL AND [ApprovedByUserId] IS NULL AND [PaidAt] IS NULL AND [PaidByUserId] IS NULL AND [PayoutDate] IS NULL AND [PayoutMethod] IS NULL AND [PayoutReference] IS NULL AND [CancelledAt] IS NULL AND [CancelledByUserId] IS NULL AND [CancellationReason] IS NULL) OR " +
                        "([Status] = N'Approved' AND [ApprovedAt] IS NOT NULL AND [ApprovedByUserId] IS NOT NULL AND LEN(LTRIM(RTRIM([ApprovedByUserId]))) > 0 AND [PaidAt] IS NULL AND [PaidByUserId] IS NULL AND [PayoutDate] IS NULL AND [PayoutMethod] IS NULL AND [PayoutReference] IS NULL AND [CancelledAt] IS NULL AND [CancelledByUserId] IS NULL AND [CancellationReason] IS NULL) OR " +
                        "([Status] = N'Paid' AND [ApprovedAt] IS NOT NULL AND [ApprovedByUserId] IS NOT NULL AND LEN(LTRIM(RTRIM([ApprovedByUserId]))) > 0 AND [PaidAt] IS NOT NULL AND [PaidByUserId] IS NOT NULL AND LEN(LTRIM(RTRIM([PaidByUserId]))) > 0 AND [PayoutDate] IS NOT NULL AND [PayoutDate] >= [EarnedDate] AND [PayoutMethod] IS NOT NULL AND [CancelledAt] IS NULL AND [CancelledByUserId] IS NULL AND [CancellationReason] IS NULL) OR " +
                        "([Status] = N'Cancelled' AND [CancelledAt] IS NOT NULL AND [CancelledByUserId] IS NOT NULL AND LEN(LTRIM(RTRIM([CancelledByUserId]))) > 0 AND [CancellationReason] IS NOT NULL AND LEN(LTRIM(RTRIM([CancellationReason]))) > 0 AND [PaidAt] IS NULL AND [PaidByUserId] IS NULL AND [PayoutDate] IS NULL AND [PayoutMethod] IS NULL AND [PayoutReference] IS NULL AND (([ApprovedAt] IS NULL AND [ApprovedByUserId] IS NULL) OR ([ApprovedAt] IS NOT NULL AND [ApprovedByUserId] IS NOT NULL AND LEN(LTRIM(RTRIM([ApprovedByUserId]))) > 0)))");
                });
            });

            builder.Entity<AuditLog>(entity =>
            {
                entity.HasKey(x => x.AuditLogId);

                // Same size as AspNetUsers.Id in MasterCRM. No foreign key across databases.
                entity.Property(x => x.ActorUserId)
                    .HasMaxLength(450)
                    .IsRequired();

                entity.Property(x => x.ActorDisplayName)
                    .HasMaxLength(256)
                    .IsRequired();

                entity.Property(x => x.ActorEmail)
                    .HasMaxLength(256);

                entity.Property(x => x.ActorRole)
                    .HasMaxLength(50);

                entity.Property(x => x.Action)
                    .HasMaxLength(60)
                    .IsRequired();

                entity.Property(x => x.EntityType)
                    .HasMaxLength(50)
                    .IsRequired();

                entity.Property(x => x.EntityId)
                    .HasMaxLength(100)
                    .IsRequired();

                entity.Property(x => x.EntityDisplayLabel)
                    .HasMaxLength(200);

                entity.Property(x => x.Description)
                    .HasMaxLength(500)
                    .IsRequired();

                entity.Property(x => x.OldValues)
                    .HasColumnType("nvarchar(max)");

                entity.Property(x => x.NewValues)
                    .HasColumnType("nvarchar(max)");

                entity.Property(x => x.CreatedAtUtc)
                    .IsRequired();

                entity.HasIndex(x => x.CreatedAtUtc)
                    .HasDatabaseName("IX_AuditLogs_CreatedAtUtc");

                entity.HasIndex(x => new { x.EntityType, x.CreatedAtUtc })
                    .HasDatabaseName("IX_AuditLogs_EntityType_CreatedAtUtc");

                entity.HasIndex(x => new { x.Action, x.CreatedAtUtc })
                    .HasDatabaseName("IX_AuditLogs_Action_CreatedAtUtc");

                entity.HasIndex(x => new { x.ActorUserId, x.CreatedAtUtc })
                    .HasDatabaseName("IX_AuditLogs_ActorUserId_CreatedAtUtc");

                entity.HasIndex(x => new { x.EntityType, x.EntityId })
                    .HasDatabaseName("IX_AuditLogs_EntityType_EntityId");

                entity.ToTable(t =>
                {
                    t.HasCheckConstraint(
                        "CK_AuditLogs_RequiredStrings_NotBlank",
                        "LEN(LTRIM(RTRIM([ActorUserId]))) > 0 AND LEN(LTRIM(RTRIM([ActorDisplayName]))) > 0 AND LEN(LTRIM(RTRIM([Action]))) > 0 AND LEN(LTRIM(RTRIM([EntityType]))) > 0 AND LEN(LTRIM(RTRIM([EntityId]))) > 0 AND LEN(LTRIM(RTRIM([Description]))) > 0");
                });
            });

            builder.Entity<RecordCodeSequence>(entity =>
            {
                entity.HasKey(x => new { x.CompanyId, x.ModulePrefix, x.SequenceYear });

                entity.Property(x => x.ModulePrefix)
                    .HasMaxLength(20)
                    .IsRequired();

                entity.Property(x => x.UpdatedAtUtc)
                    .HasColumnType("datetime2")
                    .IsRequired();

                entity.ToTable(t =>
                {
                    t.HasCheckConstraint(
                        "CK_RecordCodeSequences_CompanyId_Positive",
                        "[CompanyId] > 0");

                    t.HasCheckConstraint(
                        "CK_RecordCodeSequences_ModulePrefix_NotBlank",
                        "LEN(LTRIM(RTRIM([ModulePrefix]))) > 0");

                    t.HasCheckConstraint(
                        "CK_RecordCodeSequences_SequenceYear_Range",
                        "[SequenceYear] >= 2000 AND [SequenceYear] <= 9999");

                    t.HasCheckConstraint(
                        "CK_RecordCodeSequences_LastNumber_NonNegative",
                        "[LastNumber] >= 0");
                });
            });

            builder.Entity<CustomerDocument>(entity =>
            {
                entity.HasKey(x => x.CustomerDocumentId);

                entity.Property(x => x.DocumentCode)
                    .HasMaxLength(50)
                    .IsRequired();

                entity.Property(x => x.DocumentType)
                    .HasMaxLength(50)
                    .IsRequired();

                entity.Property(x => x.Status)
                    .HasMaxLength(30)
                    .IsRequired()
                    .HasDefaultValue(CustomerDocumentStatuses.PendingReview);

                entity.Property(x => x.CurrentVersionNumber)
                    .HasDefaultValue(1)
                    .ValueGeneratedNever();

                entity.Property(x => x.OriginalFileName)
                    .HasMaxLength(255)
                    .IsRequired();

                entity.Property(x => x.StoredFileKey)
                    .HasMaxLength(500)
                    .IsRequired();

                entity.Property(x => x.ContentType)
                    .HasMaxLength(100)
                    .IsRequired();

                entity.Property(x => x.Sha256Hash)
                    .HasMaxLength(64)
                    .IsRequired();

                entity.Property(x => x.SecurityScanStatus)
                    .HasMaxLength(20)
                    .IsRequired()
                    .HasDefaultValue(DocumentSecurityScanStatuses.Passed);

                entity.Property(x => x.SecurityScannedAtUtc)
                    .HasColumnType("datetime2")
                    .IsRequired();

                entity.Property(x => x.ExpirationDate)
                    .HasColumnType("date");

                entity.Property(x => x.SubmissionNotes)
                    .HasMaxLength(1000);

                // Same size as AspNetUsers.Id in MasterCRM. No foreign key across databases.
                entity.Property(x => x.UploadedByUserId)
                    .HasMaxLength(450)
                    .IsRequired();

                entity.Property(x => x.UploadedAtUtc)
                    .HasColumnType("datetime2")
                    .IsRequired();

                // Same size as AspNetUsers.Id in MasterCRM. No foreign key across databases.
                entity.Property(x => x.ReviewedByUserId)
                    .HasMaxLength(450);

                entity.Property(x => x.ReviewedAtUtc)
                    .HasColumnType("datetime2");

                entity.Property(x => x.ReviewReason)
                    .HasMaxLength(1000);

                entity.Property(x => x.ReviewNotes)
                    .HasMaxLength(1000);

                entity.Property(x => x.RetentionExpiresAtUtc)
                    .HasColumnType("datetime2")
                    .IsRequired();

                entity.Property(x => x.IsDisposed)
                    .HasDefaultValue(false)
                    .ValueGeneratedNever();

                entity.Property(x => x.DisposedAtUtc)
                    .HasColumnType("datetime2");

                entity.Property(x => x.CreatedAtUtc)
                    .HasColumnType("datetime2")
                    .IsRequired();

                entity.Property(x => x.UpdatedAtUtc)
                    .HasColumnType("datetime2");

                entity.HasOne(x => x.Lead)
                    .WithMany(x => x.Documents)
                    .HasForeignKey(x => x.LeadId)
                    .OnDelete(DeleteBehavior.Restrict);

                entity.HasOne(x => x.Property)
                    .WithMany(x => x.Documents)
                    .HasForeignKey(x => x.PropertyId)
                    .OnDelete(DeleteBehavior.Restrict);

                entity.HasIndex(x => x.DocumentCode)
                    .IsUnique()
                    .HasDatabaseName("UX_CustomerDocuments_DocumentCode");

                entity.HasIndex(x => new { x.LeadId, x.DocumentType })
                    .IsUnique()
                    .HasDatabaseName("UX_CustomerDocuments_LeadId_DocumentType_NullProperty")
                    .HasFilter("[PropertyId] IS NULL");

                entity.HasIndex(x => new { x.LeadId, x.PropertyId, x.DocumentType })
                    .IsUnique()
                    .HasDatabaseName("UX_CustomerDocuments_LeadId_PropertyId_DocumentType")
                    .HasFilter("[PropertyId] IS NOT NULL");

                entity.HasIndex(x => new { x.Status, x.UploadedAtUtc })
                    .HasDatabaseName("IX_CustomerDocuments_Status_UploadedAtUtc");

                entity.HasIndex(x => x.LeadId)
                    .HasDatabaseName("IX_CustomerDocuments_LeadId");

                entity.HasIndex(x => x.PropertyId)
                    .HasDatabaseName("IX_CustomerDocuments_PropertyId");

                entity.HasIndex(x => x.RetentionExpiresAtUtc)
                    .HasDatabaseName("IX_CustomerDocuments_RetentionExpiresAtUtc");

                entity.ToTable(t =>
                {
                    t.HasCheckConstraint(
                        "CK_CustomerDocuments_DocumentCode_NotBlank",
                        "LEN(LTRIM(RTRIM([DocumentCode]))) > 0");

                    t.HasCheckConstraint(
                        "CK_CustomerDocuments_Status",
                        "[Status] IN (N'PendingReview', N'Approved', N'Rejected', N'ReplacementRequired')");

                    t.HasCheckConstraint(
                        "CK_CustomerDocuments_DocumentType",
                        "[DocumentType] IN (N'GovernmentId', N'ProofOfIncomeOrFunds', N'TaxIdentificationDocument', N'BuyerIntentForm', N'ProofOfOwnershipTitle', N'AuthorityToSell', N'TaxDeclarationOrReceipt', N'SpaOrCorporateAuthorization')");

                    t.HasCheckConstraint(
                        "CK_CustomerDocuments_ScopeConsistency",
                        "(([DocumentType] IN (N'GovernmentId', N'ProofOfIncomeOrFunds', N'TaxIdentificationDocument', N'BuyerIntentForm') AND [PropertyId] IS NULL) OR ([DocumentType] IN (N'ProofOfOwnershipTitle', N'AuthorityToSell', N'TaxDeclarationOrReceipt', N'SpaOrCorporateAuthorization') AND [PropertyId] IS NOT NULL))");

                    t.HasCheckConstraint(
                        "CK_CustomerDocuments_SecurityScanStatus",
                        "[SecurityScanStatus] IN (N'Passed', N'Rejected')");

                    t.HasCheckConstraint(
                        "CK_CustomerDocuments_FileSizeBytes_Positive",
                        "[FileSizeBytes] > 0");

                    t.HasCheckConstraint(
                        "CK_CustomerDocuments_CurrentVersionNumber_Positive",
                        "[CurrentVersionNumber] >= 1");

                    t.HasCheckConstraint(
                        "CK_CustomerDocuments_RequiredStrings_NotBlank",
                        "LEN(LTRIM(RTRIM([OriginalFileName]))) > 0 AND LEN(LTRIM(RTRIM([StoredFileKey]))) > 0 AND LEN(LTRIM(RTRIM([ContentType]))) > 0 AND LEN(LTRIM(RTRIM([Sha256Hash]))) > 0 AND LEN(LTRIM(RTRIM([UploadedByUserId]))) > 0");
                });
            });

            builder.Entity<CustomerDocumentVersion>(entity =>
            {
                entity.HasKey(x => x.CustomerDocumentVersionId);

                entity.Property(x => x.OriginalFileName)
                    .HasMaxLength(255)
                    .IsRequired();

                entity.Property(x => x.StoredFileKey)
                    .HasMaxLength(500)
                    .IsRequired();

                entity.Property(x => x.WrappedEncryptionKey)
                    .HasMaxLength(1000);

                entity.Property(x => x.ContentType)
                    .HasMaxLength(100)
                    .IsRequired();

                entity.Property(x => x.Sha256Hash)
                    .HasMaxLength(64)
                    .IsRequired();

                entity.Property(x => x.SecurityScanStatus)
                    .HasMaxLength(20)
                    .IsRequired()
                    .HasDefaultValue(DocumentSecurityScanStatuses.Passed);

                entity.Property(x => x.SecurityScannedAtUtc)
                    .HasColumnType("datetime2")
                    .IsRequired();

                entity.Property(x => x.ExpirationDate)
                    .HasColumnType("date");

                entity.Property(x => x.SubmissionNotes)
                    .HasMaxLength(1000);

                // Same size as AspNetUsers.Id in MasterCRM. No foreign key across databases.
                entity.Property(x => x.UploadedByUserId)
                    .HasMaxLength(450)
                    .IsRequired();

                entity.Property(x => x.UploadedAtUtc)
                    .HasColumnType("datetime2")
                    .IsRequired();

                entity.Property(x => x.IsCurrent)
                    .HasDefaultValue(true)
                    .ValueGeneratedNever();

                entity.Property(x => x.SupersededAtUtc)
                    .HasColumnType("datetime2");

                entity.Property(x => x.RetentionExpiresAtUtc)
                    .HasColumnType("datetime2")
                    .IsRequired();

                entity.Property(x => x.IsDisposed)
                    .HasDefaultValue(false)
                    .ValueGeneratedNever();

                entity.Property(x => x.DisposedAtUtc)
                    .HasColumnType("datetime2");

                entity.HasOne(x => x.CustomerDocument)
                    .WithMany(x => x.Versions)
                    .HasForeignKey(x => x.CustomerDocumentId)
                    .OnDelete(DeleteBehavior.Restrict);

                entity.HasIndex(x => new { x.CustomerDocumentId, x.VersionNumber })
                    .IsUnique()
                    .HasDatabaseName("UX_CustomerDocumentVersions_DocId_Version");

                entity.HasIndex(x => x.RetentionExpiresAtUtc)
                    .HasDatabaseName("IX_CustomerDocumentVersions_RetentionExpiresAtUtc");

                entity.ToTable(t =>
                {
                    t.HasCheckConstraint(
                        "CK_CustomerDocumentVersions_VersionNumber_Positive",
                        "[VersionNumber] >= 1");

                    t.HasCheckConstraint(
                        "CK_CustomerDocumentVersions_FileSizeBytes_Positive",
                        "[FileSizeBytes] > 0");

                    t.HasCheckConstraint(
                        "CK_CustomerDocumentVersions_SecurityScanStatus",
                        "[SecurityScanStatus] IN (N'Passed', N'Rejected')");

                    t.HasCheckConstraint(
                        "CK_CustomerDocumentVersions_RequiredStrings_NotBlank",
                        "LEN(LTRIM(RTRIM([OriginalFileName]))) > 0 AND LEN(LTRIM(RTRIM([StoredFileKey]))) > 0 AND LEN(LTRIM(RTRIM([ContentType]))) > 0 AND LEN(LTRIM(RTRIM([Sha256Hash]))) > 0 AND LEN(LTRIM(RTRIM([UploadedByUserId]))) > 0");
                });
            });

            builder.Entity<CustomerDocumentReviewHistory>(entity =>
            {
                entity.HasKey(x => x.CustomerDocumentReviewHistoryId);

                entity.Property(x => x.Action)
                    .HasMaxLength(40)
                    .IsRequired();

                entity.Property(x => x.FromStatus)
                    .HasMaxLength(30);

                entity.Property(x => x.ToStatus)
                    .HasMaxLength(30)
                    .IsRequired();

                // Same size as AspNetUsers.Id in MasterCRM. No foreign key across databases.
                entity.Property(x => x.ActorUserId)
                    .HasMaxLength(450)
                    .IsRequired();

                entity.Property(x => x.ActorDisplayName)
                    .HasMaxLength(200)
                    .IsRequired();

                entity.Property(x => x.ActorRole)
                    .HasMaxLength(50)
                    .IsRequired();

                entity.Property(x => x.Reason)
                    .HasMaxLength(1000);

                entity.Property(x => x.Notes)
                    .HasMaxLength(1000);

                entity.Property(x => x.CreatedAtUtc)
                    .HasColumnType("datetime2")
                    .IsRequired();

                entity.HasOne(x => x.CustomerDocument)
                    .WithMany(x => x.ReviewHistory)
                    .HasForeignKey(x => x.CustomerDocumentId)
                    .OnDelete(DeleteBehavior.Restrict);

                entity.HasIndex(x => new { x.CustomerDocumentId, x.CreatedAtUtc })
                    .HasDatabaseName("IX_CustomerDocumentReviewHistories_DocId_CreatedAtUtc");

                entity.ToTable(t =>
                {
                    t.HasCheckConstraint(
                        "CK_CustomerDocumentReviewHistories_Action",
                        "[Action] IN (N'Submitted', N'Replaced', N'Approved', N'Rejected', N'ReplacementRequested')");

                    t.HasCheckConstraint(
                        "CK_CustomerDocumentReviewHistories_VersionNumber_Positive",
                        "[VersionNumber] >= 1");

                    t.HasCheckConstraint(
                        "CK_CustomerDocumentReviewHistories_RequiredStrings_NotBlank",
                        "LEN(LTRIM(RTRIM([ActorUserId]))) > 0 AND LEN(LTRIM(RTRIM([ActorDisplayName]))) > 0 AND LEN(LTRIM(RTRIM([ActorRole]))) > 0 AND LEN(LTRIM(RTRIM([ToStatus]))) > 0");
                });
            });

            builder.Entity<LoyaltyTierConfig>(entity =>
            {
                entity.HasKey(x => x.LoyaltyTierConfigId);

                entity.Property(x => x.TierCode)
                    .HasMaxLength(20)
                    .IsRequired();

                entity.Property(x => x.TierName)
                    .HasMaxLength(60)
                    .IsRequired();

                entity.Property(x => x.TierRank)
                    .IsRequired();

                entity.Property(x => x.MinimumCompletedPurchases)
                    .IsRequired();

                entity.Property(x => x.MinimumVerifiedTransactionValue)
                    .HasPrecision(18, 2);

                entity.Property(x => x.IsActive)
                    .HasDefaultValue(true)
                    .ValueGeneratedNever();

                entity.Property(x => x.CreatedAt)
                    .HasColumnType("datetime2")
                    .IsRequired();

                entity.Property(x => x.UpdatedAt)
                    .HasColumnType("datetime2");

                // Same size as AspNetUsers.Id in MasterCRM. No foreign key across databases.
                entity.Property(x => x.CreatedByUserId)
                    .HasMaxLength(450);

                // Same size as AspNetUsers.Id in MasterCRM. No foreign key across databases.
                entity.Property(x => x.UpdatedByUserId)
                    .HasMaxLength(450);

                entity.HasIndex(x => x.TierCode)
                    .IsUnique()
                    .HasDatabaseName("UX_LoyaltyTierConfigs_TierCode");

                entity.HasIndex(x => x.TierRank)
                    .IsUnique()
                    .HasDatabaseName("UX_LoyaltyTierConfigs_TierRank");

                entity.ToTable(t =>
                {
                    t.HasCheckConstraint(
                        "CK_LoyaltyTierConfigs_TierCode",
                        "[TierCode] IN (N'Silver', N'Gold', N'Platinum')");

                    t.HasCheckConstraint(
                        "CK_LoyaltyTierConfigs_TierRank",
                        "[TierRank] IN (1, 2, 3)");

                    t.HasCheckConstraint(
                        "CK_LoyaltyTierConfigs_MinPurchases",
                        "[MinimumCompletedPurchases] >= 1");

                    t.HasCheckConstraint(
                        "CK_LoyaltyTierConfigs_MinValue",
                        "[MinimumVerifiedTransactionValue] >= 0");

                    t.HasCheckConstraint(
                        "CK_LoyaltyTierConfigs_TierName_NotBlank",
                        "LEN(LTRIM(RTRIM([TierName]))) > 0");
                });
            });

            builder.Entity<CustomerLoyaltyProfile>(entity =>
            {
                entity.HasKey(x => x.CustomerLoyaltyProfileId);

                entity.Property(x => x.CompletedPurchasesCount)
                    .HasDefaultValue(0)
                    .ValueGeneratedNever();

                entity.Property(x => x.VerifiedTransactionValue)
                    .HasPrecision(18, 2)
                    .HasDefaultValue(0m)
                    .ValueGeneratedNever();

                entity.Property(x => x.QualifiedAt)
                    .HasColumnType("datetime2");

                entity.Property(x => x.LastEvaluatedAt)
                    .HasColumnType("datetime2")
                    .IsRequired();

                entity.Property(x => x.CreatedAt)
                    .HasColumnType("datetime2")
                    .IsRequired();

                entity.Property(x => x.UpdatedAt)
                    .HasColumnType("datetime2");

                entity.HasOne(x => x.Customer)
                    .WithOne(x => x.LoyaltyProfile)
                    .HasForeignKey<CustomerLoyaltyProfile>(x => x.CustomerId)
                    .OnDelete(DeleteBehavior.Restrict);

                entity.HasOne(x => x.CurrentTierConfig)
                    .WithMany(x => x.Profiles)
                    .HasForeignKey(x => x.CurrentTierConfigId)
                    .OnDelete(DeleteBehavior.Restrict);

                entity.HasIndex(x => x.CustomerId)
                    .IsUnique()
                    .HasDatabaseName("UX_CustomerLoyaltyProfiles_CustomerId");

                entity.HasIndex(x => x.CurrentTierConfigId)
                    .HasDatabaseName("IX_CustomerLoyaltyProfiles_CurrentTierConfigId");

                entity.ToTable(t =>
                {
                    t.HasCheckConstraint(
                        "CK_CustomerLoyaltyProfiles_Purchases_NonNegative",
                        "[CompletedPurchasesCount] >= 0");

                    t.HasCheckConstraint(
                        "CK_CustomerLoyaltyProfiles_Value_NonNegative",
                        "[VerifiedTransactionValue] >= 0");
                });
            });

            builder.Entity<CustomerLoyaltyHistory>(entity =>
            {
                entity.HasKey(x => x.CustomerLoyaltyHistoryId);

                entity.Property(x => x.FromTierCode)
                    .HasMaxLength(20)
                    .IsRequired();

                entity.Property(x => x.ToTierCode)
                    .HasMaxLength(20)
                    .IsRequired();

                entity.Property(x => x.VerifiedTransactionValue)
                    .HasPrecision(18, 2);

                entity.Property(x => x.TriggerSource)
                    .HasMaxLength(50)
                    .IsRequired();

                entity.Property(x => x.TriggerReferenceId)
                    .HasMaxLength(100);

                entity.Property(x => x.ChangedAt)
                    .HasColumnType("datetime2")
                    .IsRequired();

                // Same size as AspNetUsers.Id in MasterCRM. No foreign key across databases.
                entity.Property(x => x.ChangedByUserId)
                    .HasMaxLength(450);

                entity.Property(x => x.Notes)
                    .HasMaxLength(500);

                entity.HasOne(x => x.Customer)
                    .WithMany(x => x.LoyaltyHistory)
                    .HasForeignKey(x => x.CustomerId)
                    .OnDelete(DeleteBehavior.Restrict);

                entity.HasIndex(x => new { x.CustomerId, x.ChangedAt })
                    .HasDatabaseName("IX_CustomerLoyaltyHistories_CustomerId_ChangedAt");

                entity.ToTable(t =>
                {
                    t.HasCheckConstraint(
                        "CK_CustomerLoyaltyHistories_FromTierCode",
                        "[FromTierCode] IN (N'NotApplicable', N'Standard', N'Silver', N'Gold', N'Platinum')");

                    t.HasCheckConstraint(
                        "CK_CustomerLoyaltyHistories_ToTierCode",
                        "[ToTierCode] IN (N'NotApplicable', N'Standard', N'Silver', N'Gold', N'Platinum')");

                    t.HasCheckConstraint(
                        "CK_CustomerLoyaltyHistories_Purchases_NonNegative",
                        "[CompletedPurchasesCount] >= 0");

                    t.HasCheckConstraint(
                        "CK_CustomerLoyaltyHistories_Value_NonNegative",
                        "[VerifiedTransactionValue] >= 0");

                    t.HasCheckConstraint(
                        "CK_CustomerLoyaltyHistories_TriggerSource_NotBlank",
                        "LEN(LTRIM(RTRIM([TriggerSource]))) > 0");
                });
            });

            builder.Entity<LoyaltyRecalculationRequest>(entity =>
            {
                entity.HasKey(x => x.LoyaltyRecalculationRequestId);

                entity.Property(x => x.Scope)
                    .HasMaxLength(20)
                    .IsRequired();

                entity.Property(x => x.DedupKey)
                    .HasMaxLength(100)
                    .IsRequired();

                entity.Property(x => x.Status)
                    .HasMaxLength(20)
                    .HasDefaultValue(LoyaltyRecalculationRequestStatuses.Pending)
                    .IsRequired();

                entity.Property(x => x.TriggerSource)
                    .HasMaxLength(50)
                    .IsRequired();

                entity.Property(x => x.TriggerReferenceId)
                    .HasMaxLength(100);

                entity.Property(x => x.RequestedByUserId)
                    .HasMaxLength(450);

                entity.Property(x => x.Notes)
                    .HasMaxLength(500);

                entity.Property(x => x.AttemptCount)
                    .HasDefaultValue(0)
                    .IsRequired();

                entity.Property(x => x.LastError)
                    .HasMaxLength(500);

                entity.Property(x => x.ClaimToken);

                entity.Property(x => x.LockedUntilUtc);

                entity.Property(x => x.RowVersion)
                    .IsRowVersion()
                    .IsConcurrencyToken();

                entity.Property(x => x.RequestedAt)
                    .IsRequired();

                entity.HasOne(x => x.Customer)
                    .WithMany()
                    .HasForeignKey(x => x.CustomerId)
                    .OnDelete(DeleteBehavior.Restrict)
                    .IsRequired(false);

                entity.HasOne(x => x.Lead)
                    .WithMany()
                    .HasForeignKey(x => x.LeadId)
                    .OnDelete(DeleteBehavior.Restrict)
                    .IsRequired(false);

                entity.HasIndex(x => x.DedupKey)
                    .IsUnique()
                    .HasFilter("[Status] IN (N'Pending', N'Failed')")
                    .HasDatabaseName("UX_LoyaltyRecalculationRequests_ActiveDedupKey");

                entity.HasIndex(x => x.Scope)
                    .IsUnique()
                    .HasFilter("[Scope] = N'TenantAll' AND [Status] = N'Processing'")
                    .HasDatabaseName("UX_LoyaltyRecalculationRequests_SingleProcessingTenantAll");

                entity.HasIndex(x => new { x.Status, x.RequestedAt })
                    .HasDatabaseName("IX_LoyaltyRecalculationRequests_Status_RequestedAt");

                entity.HasIndex(x => new { x.Status, x.LockedUntilUtc })
                    .HasDatabaseName("IX_LoyaltyRecalculationRequests_Status_LockedUntilUtc");

                entity.ToTable("LoyaltyRecalculationRequests", t =>
                {
                    t.HasCheckConstraint(
                        "CK_LoyaltyRecalculationRequests_Scope",
                        "[Scope] IN (N'Customer', N'Lead', N'TenantAll')");

                    t.HasCheckConstraint(
                        "CK_LoyaltyRecalculationRequests_Status",
                        "[Status] IN (N'Pending', N'Processing', N'Failed', N'Completed', N'Superseded')");

                    t.HasCheckConstraint(
                        "CK_LoyaltyRecalculationRequests_ProcessingLease",
                        "([Status] = N'Processing' AND [ClaimToken] IS NOT NULL AND [LockedUntilUtc] IS NOT NULL) OR ([Status] <> N'Processing' AND [ClaimToken] IS NULL AND [LockedUntilUtc] IS NULL)");

                    t.HasCheckConstraint(
                        "CK_LoyaltyRecalculationRequests_CompletedAt",
                        "([Status] = N'Completed' AND [CompletedAt] IS NOT NULL) OR ([Status] <> N'Completed' AND [CompletedAt] IS NULL)");

                    t.HasCheckConstraint(
                        "CK_LoyaltyRecalculationRequests_AttemptCount",
                        "[AttemptCount] >= 0");

                    t.HasCheckConstraint(
                        "CK_LoyaltyRecalculationRequests_DedupKey_NotBlank",
                        "LEN(LTRIM(RTRIM([DedupKey]))) > 0");

                    t.HasCheckConstraint(
                        "CK_LoyaltyRecalculationRequests_TriggerSource_NotBlank",
                        "LEN(LTRIM(RTRIM([TriggerSource]))) > 0");

                    t.HasCheckConstraint(
                        "CK_LoyaltyRecalculationRequests_Target",
                        "([Scope] = N'Customer' AND [CustomerId] IS NOT NULL AND [LeadId] IS NULL) OR ([Scope] = N'Lead' AND [LeadId] IS NOT NULL AND [CustomerId] IS NULL) OR ([Scope] = N'TenantAll' AND [CustomerId] IS NULL AND [LeadId] IS NULL)");
                });
            });

            builder.Entity<LoyaltyTierBenefit>(entity =>
            {
                entity.HasKey(x => x.LoyaltyTierBenefitId);

                entity.Property(x => x.BenefitCode)
                    .HasMaxLength(50)
                    .IsRequired();

                entity.Property(x => x.Title)
                    .HasMaxLength(120)
                    .IsRequired();

                entity.Property(x => x.Description)
                    .HasMaxLength(1000)
                    .IsRequired();

                entity.Property(x => x.Category)
                    .HasMaxLength(40)
                    .IsRequired();

                entity.Property(x => x.IncludeHigherTiers)
                    .HasDefaultValue(false)
                    .ValueGeneratedNever();

                entity.Property(x => x.RedemptionLimitType)
                    .HasMaxLength(30)
                    .IsRequired();

                entity.Property(x => x.ValidFromUtc)
                    .HasColumnType("datetime2");

                entity.Property(x => x.ValidUntilUtc)
                    .HasColumnType("datetime2");

                entity.Property(x => x.IsActive)
                    .HasDefaultValue(true)
                    .ValueGeneratedNever();

                entity.Property(x => x.DisplayOrder)
                    .HasDefaultValue(0)
                    .ValueGeneratedNever();

                entity.Property(x => x.CreatedAtUtc)
                    .HasColumnType("datetime2")
                    .IsRequired();

                // Same size as AspNetUsers.Id in MasterCRM. No cross-database foreign key.
                entity.Property(x => x.CreatedByUserId)
                    .HasMaxLength(450)
                    .IsRequired();

                entity.Property(x => x.UpdatedAtUtc)
                    .HasColumnType("datetime2");

                entity.Property(x => x.UpdatedByUserId)
                    .HasMaxLength(450);

                entity.Property(x => x.RowVersion)
                    .IsRowVersion()
                    .IsConcurrencyToken();

                entity.HasOne(x => x.LoyaltyTierConfig)
                    .WithMany(x => x.Benefits)
                    .HasForeignKey(x => x.LoyaltyTierConfigId)
                    .OnDelete(DeleteBehavior.Restrict);

                entity.HasIndex(x => x.BenefitCode)
                    .IsUnique()
                    .HasDatabaseName("UX_LoyaltyTierBenefits_BenefitCode");

                entity.HasIndex(x => new { x.LoyaltyTierConfigId, x.IsActive, x.DisplayOrder })
                    .HasDatabaseName("IX_LoyaltyTierBenefits_Tier_Active_DisplayOrder");

                entity.ToTable("LoyaltyTierBenefits", t =>
                {
                    t.HasCheckConstraint(
                        "CK_LoyaltyTierBenefits_Category",
                        "[Category] IN (N'ServicePrivilege', N'ConsultationAssistance', N'DocumentationAssistance', N'PartnerDiscount', N'ReferralPerk', N'ExclusiveOffer')");

                    t.HasCheckConstraint(
                        "CK_LoyaltyTierBenefits_RedemptionLimitType",
                        "[RedemptionLimitType] IN (N'Unlimited', N'OncePerCustomer', N'MaxPerCustomer', N'OncePerYear')");

                    t.HasCheckConstraint(
                        "CK_LoyaltyTierBenefits_MaxRedemptions",
                        "([RedemptionLimitType] = N'MaxPerCustomer' AND [MaxRedemptionsPerCustomer] IS NOT NULL AND [MaxRedemptionsPerCustomer] >= 1) OR ([RedemptionLimitType] <> N'MaxPerCustomer' AND [MaxRedemptionsPerCustomer] IS NULL)");

                    t.HasCheckConstraint(
                        "CK_LoyaltyTierBenefits_ValidityWindow",
                        "[ValidFromUtc] IS NULL OR [ValidUntilUtc] IS NULL OR [ValidUntilUtc] > [ValidFromUtc]");

                    t.HasCheckConstraint(
                        "CK_LoyaltyTierBenefits_DisplayOrder_NonNegative",
                        "[DisplayOrder] >= 0");

                    t.HasCheckConstraint(
                        "CK_LoyaltyTierBenefits_RequiredStrings_NotBlank",
                        "LEN(LTRIM(RTRIM([BenefitCode]))) > 0 AND LEN(LTRIM(RTRIM([Title]))) > 0 AND LEN(LTRIM(RTRIM([Description]))) > 0 AND LEN(LTRIM(RTRIM([CreatedByUserId]))) > 0");
                });
            });

            builder.Entity<Promotion>(entity =>
            {
                entity.HasKey(x => x.PromotionId);

                entity.Property(x => x.PromotionCode)
                    .HasMaxLength(50)
                    .IsRequired();

                entity.Property(x => x.Title)
                    .HasMaxLength(150)
                    .IsRequired();

                entity.Property(x => x.Description)
                    .HasMaxLength(1500)
                    .IsRequired();

                entity.Property(x => x.Category)
                    .HasMaxLength(40)
                    .IsRequired();

                entity.Property(x => x.TargetAudience)
                    .HasMaxLength(40)
                    .IsRequired();

                entity.Property(x => x.AllowedTierCodes)
                    .HasMaxLength(100);

                entity.Property(x => x.StartAtUtc)
                    .HasColumnType("datetime2")
                    .IsRequired();

                entity.Property(x => x.EndAtUtc)
                    .HasColumnType("datetime2")
                    .IsRequired();

                entity.Property(x => x.Status)
                    .HasMaxLength(20)
                    .IsRequired()
                    .HasDefaultValue(PromotionStatuses.Draft);

                entity.Property(x => x.CurrentRedemptionCount)
                    .HasDefaultValue(0)
                    .ValueGeneratedNever();

                entity.Property(x => x.TermsAndConditions)
                    .HasMaxLength(1500);

                entity.Property(x => x.CreatedAtUtc)
                    .HasColumnType("datetime2")
                    .IsRequired();

                // Same size as AspNetUsers.Id in MasterCRM. No cross-database foreign key.
                entity.Property(x => x.CreatedByUserId)
                    .HasMaxLength(450)
                    .IsRequired();

                entity.Property(x => x.UpdatedAtUtc)
                    .HasColumnType("datetime2");

                entity.Property(x => x.UpdatedByUserId)
                    .HasMaxLength(450);

                entity.Property(x => x.RowVersion)
                    .IsRowVersion()
                    .IsConcurrencyToken();

                entity.HasIndex(x => x.PromotionCode)
                    .IsUnique()
                    .HasDatabaseName("UX_Promotions_PromotionCode");

                entity.HasIndex(x => new { x.Status, x.StartAtUtc, x.EndAtUtc })
                    .HasDatabaseName("IX_Promotions_Status_Window");

                entity.ToTable("Promotions", t =>
                {
                    t.HasCheckConstraint(
                        "CK_Promotions_Category",
                        "[Category] IN (N'ReturnBuyerOffer', N'LoyaltyExclusive', N'ReferralCampaign', N'ServicePrivilege', N'PartnerDiscount', N'SeasonalOffer')");

                    t.HasCheckConstraint(
                        "CK_Promotions_TargetAudience",
                        "[TargetAudience] IN (N'AllActiveBuyers', N'SpecificLoyaltyTiers', N'FirstTimeBuyers', N'RepeatBuyers', N'ReferredBuyers')");

                    t.HasCheckConstraint(
                        "CK_Promotions_AllowedTierCodes",
                        "([TargetAudience] = N'SpecificLoyaltyTiers' AND [AllowedTierCodes] IS NOT NULL AND LEN(LTRIM(RTRIM([AllowedTierCodes]))) > 0) OR ([TargetAudience] <> N'SpecificLoyaltyTiers' AND [AllowedTierCodes] IS NULL)");

                    t.HasCheckConstraint(
                        "CK_Promotions_Status",
                        "[Status] IN (N'Draft', N'Active', N'Paused', N'Ended', N'Archived')");

                    t.HasCheckConstraint(
                        "CK_Promotions_DateWindow",
                        "[EndAtUtc] > [StartAtUtc]");

                    t.HasCheckConstraint(
                        "CK_Promotions_GlobalLimit",
                        "[GlobalRedemptionLimit] IS NULL OR [GlobalRedemptionLimit] >= 1");

                    t.HasCheckConstraint(
                        "CK_Promotions_PerCustomerLimit",
                        "[PerCustomerRedemptionLimit] IS NULL OR [PerCustomerRedemptionLimit] >= 1");

                    t.HasCheckConstraint(
                        "CK_Promotions_PerCustomerLimit_Leq_GlobalLimit",
                        "[GlobalRedemptionLimit] IS NULL OR [PerCustomerRedemptionLimit] IS NULL OR [PerCustomerRedemptionLimit] <= [GlobalRedemptionLimit]");

                    t.HasCheckConstraint(
                        "CK_Promotions_CurrentRedemptionCount",
                        "[CurrentRedemptionCount] >= 0 AND ([GlobalRedemptionLimit] IS NULL OR [CurrentRedemptionCount] <= [GlobalRedemptionLimit])");

                    t.HasCheckConstraint(
                        "CK_Promotions_RequiredStrings_NotBlank",
                        "LEN(LTRIM(RTRIM([PromotionCode]))) > 0 AND LEN(LTRIM(RTRIM([Title]))) > 0 AND LEN(LTRIM(RTRIM([Description]))) > 0 AND LEN(LTRIM(RTRIM([CreatedByUserId]))) > 0");
                });
            });

            builder.Entity<CustomerBenefitRedemption>(entity =>
            {
                entity.HasKey(x => x.CustomerBenefitRedemptionId);

                entity.Property(x => x.RedemptionCode)
                    .HasMaxLength(50)
                    .IsRequired();

                entity.Property(x => x.TierCodeSnapshot)
                    .HasMaxLength(20)
                    .IsRequired();

                entity.Property(x => x.BenefitOrPromotionTitleSnapshot)
                    .HasMaxLength(150)
                    .IsRequired();

                entity.Property(x => x.Status)
                    .HasMaxLength(20)
                    .IsRequired()
                    .HasDefaultValue(CustomerBenefitRedemptionStatuses.Recorded);

                entity.Property(x => x.IdempotencyKey)
                    .HasMaxLength(100);

                entity.Property(x => x.RecordedAtUtc)
                    .HasColumnType("datetime2")
                    .IsRequired();

                // Same size as AspNetUsers.Id in MasterCRM. No cross-database foreign key.
                entity.Property(x => x.RecordedByUserId)
                    .HasMaxLength(450)
                    .IsRequired();

                entity.Property(x => x.FulfilledAtUtc)
                    .HasColumnType("datetime2");

                entity.Property(x => x.FulfilledByUserId)
                    .HasMaxLength(450);

                entity.Property(x => x.VoidedAtUtc)
                    .HasColumnType("datetime2");

                entity.Property(x => x.VoidedByUserId)
                    .HasMaxLength(450);

                entity.Property(x => x.VoidReason)
                    .HasMaxLength(500);

                entity.Property(x => x.Notes)
                    .HasMaxLength(1000);

                entity.Property(x => x.RowVersion)
                    .IsRowVersion()
                    .IsConcurrencyToken();

                entity.HasOne(x => x.Customer)
                    .WithMany(x => x.BenefitRedemptions)
                    .HasForeignKey(x => x.CustomerId)
                    .OnDelete(DeleteBehavior.Restrict);

                entity.HasOne(x => x.LoyaltyTierBenefit)
                    .WithMany(x => x.Redemptions)
                    .HasForeignKey(x => x.LoyaltyTierBenefitId)
                    .OnDelete(DeleteBehavior.Restrict)
                    .IsRequired(false);

                entity.HasOne(x => x.Promotion)
                    .WithMany(x => x.Redemptions)
                    .HasForeignKey(x => x.PromotionId)
                    .OnDelete(DeleteBehavior.Restrict)
                    .IsRequired(false);

                entity.HasOne(x => x.SalesOpportunity)
                    .WithMany()
                    .HasForeignKey(x => x.SalesOpportunityId)
                    .OnDelete(DeleteBehavior.Restrict)
                    .IsRequired(false);

                entity.HasIndex(x => x.RedemptionCode)
                    .IsUnique()
                    .HasDatabaseName("UX_CustomerBenefitRedemptions_RedemptionCode");

                entity.HasIndex(x => new { x.CustomerId, x.IdempotencyKey })
                    .IsUnique()
                    .HasFilter("[IdempotencyKey] IS NOT NULL")
                    .HasDatabaseName("UX_CustomerBenefitRedemptions_CustomerId_IdempotencyKey");

                entity.HasIndex(x => new { x.CustomerId, x.RecordedAtUtc })
                    .HasDatabaseName("IX_CustomerBenefitRedemptions_CustomerId_RecordedAtUtc");

                entity.HasIndex(x => new { x.PromotionId, x.CustomerId, x.Status })
                    .HasDatabaseName("IX_CustomerBenefitRedemptions_PromotionId_CustomerId_Status");

                entity.HasIndex(x => new { x.LoyaltyTierBenefitId, x.CustomerId, x.Status })
                    .HasDatabaseName("IX_CustomerBenefitRedemptions_BenefitId_CustomerId_Status");

                entity.HasIndex(x => x.SalesOpportunityId)
                    .HasDatabaseName("IX_CustomerBenefitRedemptions_SalesOpportunityId");

                entity.ToTable("CustomerBenefitRedemptions", t =>
                {
                    t.HasCheckConstraint(
                        "CK_CustomerBenefitRedemptions_ExactlyOneTarget",
                        "(([LoyaltyTierBenefitId] IS NOT NULL AND [PromotionId] IS NULL) OR ([LoyaltyTierBenefitId] IS NULL AND [PromotionId] IS NOT NULL))");

                    t.HasCheckConstraint(
                        "CK_CustomerBenefitRedemptions_Status",
                        "[Status] IN (N'Recorded', N'Fulfilled', N'Voided')");

                    t.HasCheckConstraint(
                        "CK_CustomerBenefitRedemptions_TierCodeSnapshot",
                        "[TierCodeSnapshot] IN (N'Standard', N'Silver', N'Gold', N'Platinum')");

                    t.HasCheckConstraint(
                        "CK_CustomerBenefitRedemptions_IdempotencyKey_NotBlank",
                        "[IdempotencyKey] IS NULL OR LEN(LTRIM(RTRIM([IdempotencyKey]))) > 0");

                    t.HasCheckConstraint(
                        "CK_CustomerBenefitRedemptions_RequiredStrings_NotBlank",
                        "LEN(LTRIM(RTRIM([RedemptionCode]))) > 0 AND LEN(LTRIM(RTRIM([BenefitOrPromotionTitleSnapshot]))) > 0 AND LEN(LTRIM(RTRIM([RecordedByUserId]))) > 0");

                    t.HasCheckConstraint(
                        "CK_CustomerBenefitRedemptions_StatusAudit",
                        "([Status] = N'Recorded' AND [FulfilledAtUtc] IS NULL AND [FulfilledByUserId] IS NULL AND [VoidedAtUtc] IS NULL AND [VoidedByUserId] IS NULL AND [VoidReason] IS NULL) OR " +
                        "([Status] = N'Fulfilled' AND [FulfilledAtUtc] IS NOT NULL AND [FulfilledByUserId] IS NOT NULL AND LEN(LTRIM(RTRIM([FulfilledByUserId]))) > 0 AND [VoidedAtUtc] IS NULL AND [VoidedByUserId] IS NULL AND [VoidReason] IS NULL) OR " +
                        "([Status] = N'Voided' AND [FulfilledAtUtc] IS NULL AND [FulfilledByUserId] IS NULL AND [VoidedAtUtc] IS NOT NULL AND [VoidedByUserId] IS NOT NULL AND LEN(LTRIM(RTRIM([VoidedByUserId]))) > 0 AND [VoidReason] IS NOT NULL AND LEN(LTRIM(RTRIM([VoidReason]))) > 0)");
                });
            });
        }
    }
}
