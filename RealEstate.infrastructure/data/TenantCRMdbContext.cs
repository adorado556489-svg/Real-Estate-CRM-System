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

        public DbSet<BuyerInquiry> BuyerInquiries => Set<BuyerInquiry>();

        public DbSet<PropertySubmission> PropertySubmissions => Set<PropertySubmission>();

        public DbSet<CustomerInteraction> CustomerInteractions => Set<CustomerInteraction>();

        public DbSet<FollowUpActivity> FollowUpActivities => Set<FollowUpActivity>();

        public DbSet<ViewingAppointment> ViewingAppointments => Set<ViewingAppointment>();

        public DbSet<SalesOpportunity> SalesOpportunities => Set<SalesOpportunity>();

        public DbSet<Offer> Offers => Set<Offer>();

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

            builder.Entity<BuyerInquiry>(entity =>
            {
                entity.HasKey(x => x.BuyerInquiryId);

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
            });

            builder.Entity<PropertySubmission>(entity =>
            {
                entity.HasKey(x => x.PropertySubmissionId);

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

                entity.HasIndex(x => x.Status);

                entity.ToTable(t =>
                {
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

                // Supports agent schedule lookups and double-booking conflict checks.
                entity.HasIndex(x => new { x.AssignedAgentUserId, x.ScheduledStartAt, x.ScheduledEndAt });

                // Supports property schedule lookups and slot conflict checks.
                entity.HasIndex(x => new { x.PropertyId, x.ScheduledStartAt, x.ScheduledEndAt });

                entity.HasIndex(x => x.LeadId);

                entity.HasIndex(x => new { x.Status, x.ScheduledStartAt });

                entity.ToTable(t =>
                {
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
        }
    }
}
