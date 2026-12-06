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

                entity.HasIndex(x => x.PropertyCode)
                    .IsUnique();

                entity.HasIndex(x => x.ListingStatus);

                entity.HasIndex(x => x.AssignedAgentUserId);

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

                // Same size as AspNetUsers.Id in MasterCRM. No foreign key across databases.
                entity.Property(x => x.AssignedAgentUserId)
                    .HasMaxLength(450);

                entity.HasIndex(x => x.LeadCode)
                    .IsUnique();

                entity.HasIndex(x => new { x.LeadType, x.Status });

                entity.HasIndex(x => x.AssignedAgentUserId);

                entity.ToTable(t =>
                {
                    t.HasCheckConstraint(
                        "CK_Leads_LeadType",
                        "[LeadType] IN (N'Buyer', N'Seller')");

                    t.HasCheckConstraint(
                        "CK_Leads_Status",
                        "[Status] IN (N'New', N'Contacted', N'Qualified', N'Closed', N'Lost')");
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
        }
    }
}
