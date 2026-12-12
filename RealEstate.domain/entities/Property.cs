using System;
using System.Collections.Generic;

namespace RealEstate.domain.entities
{
    public class Property
    {
        public int PropertyId { get; set; }

        public string PropertyCode { get; set; } = string.Empty;

        public string PropertyName { get; set; } = string.Empty;

        public string PropertyType { get; set; } = string.Empty;

        public string Address { get; set; } = string.Empty;

        public decimal Price { get; set; }

        public string? Description { get; set; }

        // References AspNetUsers.Id in MasterCRM (no cross-database FK).
        public string? AssignedAgentUserId { get; set; }

        public string ListingStatus { get; set; } = PropertyListingStatuses.Draft;

        public DateTime? SubmittedForReviewAt { get; set; }

        // References AspNetUsers.Id in MasterCRM (Admin who reviewed the listing).
        public string? ReviewedByUserId { get; set; }

        public DateTime? ReviewedAt { get; set; }

        public string? ReviewNotes { get; set; }

        public string? RejectionReason { get; set; }

        public DateTime? PublishedAt { get; set; }

        public bool IsActive { get; set; } = true;

        // Optional Seller Lead owner when a property originates from a Seller Lead. Null for standalone company listings.
        public int? SellerLeadId { get; set; }

        public Lead? SellerLead { get; set; }

        public bool RequiresRepresentativeAuthorization { get; set; }

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        public DateTime? UpdatedAt { get; set; }

        public ICollection<ViewingAppointment> ViewingAppointments { get; set; } = new List<ViewingAppointment>();

        public ICollection<SalesOpportunity> SalesOpportunities { get; set; } = new List<SalesOpportunity>();

        public ICollection<CustomerDocument> Documents { get; set; } = new List<CustomerDocument>();
    }

    public static class PropertyListingStatuses
    {
        public const string Draft = "Draft";
        public const string PendingReview = "PendingReview";
        public const string Approved = "Approved";
        public const string Rejected = "Rejected";
        public const string Published = "Published";
        public const string Unpublished = "Unpublished";

        public static readonly string[] All =
        {
            Draft,
            PendingReview,
            Approved,
            Rejected,
            Published,
            Unpublished
        };
    }
}
