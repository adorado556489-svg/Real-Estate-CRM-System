using System;

namespace RealEstate.domain.entities
{
    public class AuditLog
    {
        public long AuditLogId { get; set; }

        // MasterCRM AspNetUsers.Id reference. No cross-database foreign key.
        public string ActorUserId { get; set; } = string.Empty;

        public string ActorDisplayName { get; set; } = string.Empty;

        public string? ActorEmail { get; set; }

        public string? ActorRole { get; set; }

        public string Action { get; set; } = string.Empty;

        public string EntityType { get; set; } = string.Empty;

        public string EntityId { get; set; } = string.Empty;

        public string? EntityDisplayLabel { get; set; }

        public string Description { get; set; } = string.Empty;

        public string? OldValues { get; set; }

        public string? NewValues { get; set; }

        public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    }

    public static class AuditEntityTypes
    {
        public const string User = "User";
        public const string Property = "Property";
        public const string Lead = "Lead";
        public const string BuyerInquiry = "BuyerInquiry";
        public const string PropertySubmission = "PropertySubmission";
        public const string CustomerInteraction = "CustomerInteraction";
        public const string FollowUpActivity = "FollowUpActivity";
        public const string ViewingAppointment = "ViewingAppointment";
        public const string SalesOpportunity = "SalesOpportunity";
        public const string Offer = "Offer";
        public const string Payment = "Payment";
        public const string CommissionRule = "CommissionRule";
        public const string Commission = "Commission";

        public static readonly string[] All =
        {
            User,
            Property,
            Lead,
            BuyerInquiry,
            PropertySubmission,
            CustomerInteraction,
            FollowUpActivity,
            ViewingAppointment,
            SalesOpportunity,
            Offer,
            Payment,
            CommissionRule,
            Commission
        };
    }

    public static class AuditActions
    {
        public const string UserCreated = "UserCreated";
        public const string UserUpdated = "UserUpdated";
        public const string UserActivated = "UserActivated";
        public const string UserDeactivated = "UserDeactivated";
        public const string UserPasswordReset = "UserPasswordReset";
        public const string UserUnlocked = "UserUnlocked";

        public const string PropertyCreated = "PropertyCreated";
        public const string PropertyUpdated = "PropertyUpdated";
        public const string PropertySubmittedForReview = "PropertySubmittedForReview";
        public const string PropertyApproved = "PropertyApproved";
        public const string PropertyRejected = "PropertyRejected";
        public const string PropertyPublished = "PropertyPublished";
        public const string PropertyUnpublished = "PropertyUnpublished";
        public const string PropertyArchived = "PropertyArchived";
        public const string PropertyRestored = "PropertyRestored";

        public const string LeadCreated = "LeadCreated";
        public const string LeadUpdated = "LeadUpdated";
        public const string LeadReassigned = "LeadReassigned";
        public const string LeadArchived = "LeadArchived";
        public const string LeadRestored = "LeadRestored";
        public const string LeadConverted = "LeadConverted";

        public const string BuyerInquiryCreated = "BuyerInquiryCreated";
        public const string BuyerInquiryUpdated = "BuyerInquiryUpdated";
        public const string BuyerInquiryDeleted = "BuyerInquiryDeleted";

        public const string PropertySubmissionCreated = "PropertySubmissionCreated";
        public const string PropertySubmissionUpdated = "PropertySubmissionUpdated";
        public const string PropertySubmissionStatusChanged = "PropertySubmissionStatusChanged";
        public const string PropertySubmissionDeleted = "PropertySubmissionDeleted";

        public const string CustomerInteractionCreated = "CustomerInteractionCreated";
        public const string CustomerInteractionUpdated = "CustomerInteractionUpdated";
        public const string CustomerInteractionDeleted = "CustomerInteractionDeleted";

        public const string FollowUpCreated = "FollowUpCreated";
        public const string FollowUpUpdated = "FollowUpUpdated";
        public const string FollowUpStatusChanged = "FollowUpStatusChanged";
        public const string FollowUpDeleted = "FollowUpDeleted";

        public const string AppointmentScheduled = "AppointmentScheduled";
        public const string AppointmentUpdated = "AppointmentUpdated";
        public const string AppointmentRescheduled = "AppointmentRescheduled";
        public const string AppointmentConfirmed = "AppointmentConfirmed";
        public const string AppointmentCompleted = "AppointmentCompleted";
        public const string AppointmentCancelled = "AppointmentCancelled";
        public const string AppointmentNoShow = "AppointmentNoShow";

        public const string SalesOpportunityCreated = "SalesOpportunityCreated";
        public const string SalesOpportunityUpdated = "SalesOpportunityUpdated";
        public const string SalesOpportunityStageChanged = "SalesOpportunityStageChanged";
        public const string SalesOpportunityMarkedLost = "SalesOpportunityMarkedLost";
        public const string SalesOpportunityCancelled = "SalesOpportunityCancelled";
        public const string SalesOpportunityArchived = "SalesOpportunityArchived";
        public const string SalesOpportunityRestored = "SalesOpportunityRestored";

        public const string OfferCreated = "OfferCreated";
        public const string OfferUpdated = "OfferUpdated";
        public const string OfferSubmitted = "OfferSubmitted";
        public const string OfferAccepted = "OfferAccepted";
        public const string OfferRejected = "OfferRejected";
        public const string OfferWithdrawn = "OfferWithdrawn";
        public const string OfferExpired = "OfferExpired";
        public const string OfferArchived = "OfferArchived";
        public const string OfferRestored = "OfferRestored";

        public const string PaymentRecorded = "PaymentRecorded";
        public const string PaymentVoided = "PaymentVoided";
        public const string PaymentRefunded = "PaymentRefunded";

        public const string CommissionRuleCreated = "CommissionRuleCreated";
        public const string CommissionRuleUpdated = "CommissionRuleUpdated";
        public const string CommissionRuleActivated = "CommissionRuleActivated";
        public const string CommissionRuleDeactivated = "CommissionRuleDeactivated";

        public const string CommissionCreated = "CommissionCreated";
        public const string CommissionApproved = "CommissionApproved";
        public const string CommissionMarkedPaid = "CommissionMarkedPaid";
        public const string CommissionCancelled = "CommissionCancelled";

        public static readonly string[] All =
        {
            UserCreated,
            UserUpdated,
            UserActivated,
            UserDeactivated,
            UserPasswordReset,
            UserUnlocked,
            PropertyCreated,
            PropertyUpdated,
            PropertySubmittedForReview,
            PropertyApproved,
            PropertyRejected,
            PropertyPublished,
            PropertyUnpublished,
            PropertyArchived,
            PropertyRestored,
            LeadCreated,
            LeadUpdated,
            LeadReassigned,
            LeadArchived,
            LeadRestored,
            LeadConverted,
            BuyerInquiryCreated,
            BuyerInquiryUpdated,
            BuyerInquiryDeleted,
            PropertySubmissionCreated,
            PropertySubmissionUpdated,
            PropertySubmissionStatusChanged,
            PropertySubmissionDeleted,
            CustomerInteractionCreated,
            CustomerInteractionUpdated,
            CustomerInteractionDeleted,
            FollowUpCreated,
            FollowUpUpdated,
            FollowUpStatusChanged,
            FollowUpDeleted,
            AppointmentScheduled,
            AppointmentUpdated,
            AppointmentRescheduled,
            AppointmentConfirmed,
            AppointmentCompleted,
            AppointmentCancelled,
            AppointmentNoShow,
            SalesOpportunityCreated,
            SalesOpportunityUpdated,
            SalesOpportunityStageChanged,
            SalesOpportunityMarkedLost,
            SalesOpportunityCancelled,
            SalesOpportunityArchived,
            SalesOpportunityRestored,
            OfferCreated,
            OfferUpdated,
            OfferSubmitted,
            OfferAccepted,
            OfferRejected,
            OfferWithdrawn,
            OfferExpired,
            OfferArchived,
            OfferRestored,
            PaymentRecorded,
            PaymentVoided,
            PaymentRefunded,
            CommissionRuleCreated,
            CommissionRuleUpdated,
            CommissionRuleActivated,
            CommissionRuleDeactivated,
            CommissionCreated,
            CommissionApproved,
            CommissionMarkedPaid,
            CommissionCancelled
        };
    }
}
