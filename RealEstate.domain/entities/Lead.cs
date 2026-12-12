using System;
using System.Collections.Generic;

namespace RealEstate.domain.entities
{
    public class Lead
    {
        public int LeadId { get; set; }

        public string LeadCode { get; set; } = string.Empty;

        public string LeadType { get; set; } = string.Empty;

        public string FirstName { get; set; } = string.Empty;

        public string? MiddleName { get; set; }

        public string LastName { get; set; } = string.Empty;

        public string? Email { get; set; }

        public string? PhoneNumber { get; set; }

        public string Status { get; set; } = LeadStatuses.New;

        public string? Source { get; set; }

        public string? Notes { get; set; }

        // Optional same-tenant Customer referrer attribution. Restricted delete behavior.
        public int? ReferredByCustomerId { get; set; }

        public Customer? ReferredByCustomer { get; set; }

        public string? ReferralNotes { get; set; }

        // MasterCRM AspNetUsers.Id. No database-level foreign key because users live in another database.
        public string? AssignedAgentUserId { get; set; }

        public DateTime? AssignedAt { get; set; }

        public bool IsActive { get; set; } = true;

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        public DateTime? UpdatedAt { get; set; }

        public ICollection<BuyerInquiry> BuyerInquiries { get; set; } = new List<BuyerInquiry>();

        public ICollection<PropertySubmission> PropertySubmissions { get; set; } = new List<PropertySubmission>();

        public ICollection<CustomerInteraction> CustomerInteractions { get; set; } = new List<CustomerInteraction>();

        public ICollection<FollowUpActivity> FollowUpActivities { get; set; } = new List<FollowUpActivity>();

        public ICollection<ViewingAppointment> ViewingAppointments { get; set; } = new List<ViewingAppointment>();

        public ICollection<SalesOpportunity> SalesOpportunities { get; set; } = new List<SalesOpportunity>();

        public ICollection<CustomerDocument> Documents { get; set; } = new List<CustomerDocument>();

        public ICollection<Property> SellerProperties { get; set; } = new List<Property>();

        public Customer? Customer { get; set; }
    }

    public static class LeadTypes
    {
        public const string Buyer = "Buyer";
        public const string Seller = "Seller";

        public static readonly string[] All = { Buyer, Seller };
    }

    public static class LeadStatuses
    {
        public const string New = "New";
        public const string Contacted = "Contacted";
        public const string Qualified = "Qualified";
        public const string Closed = "Closed";
        public const string Lost = "Lost";

        public static readonly string[] All = { New, Contacted, Qualified, Closed, Lost };
    }
}
