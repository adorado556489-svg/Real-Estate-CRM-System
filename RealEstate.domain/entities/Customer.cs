using System;
using System.Collections.Generic;

namespace RealEstate.domain.entities
{
    public class Customer
    {
        public int CustomerId { get; set; }

        public string CustomerCode { get; set; } = string.Empty;

        public int LeadId { get; set; }

        public Lead Lead { get; set; } = null!;

        public string CustomerType { get; set; } = string.Empty;

        public string FirstName { get; set; } = string.Empty;

        public string? MiddleName { get; set; }

        public string LastName { get; set; } = string.Empty;

        public string? Email { get; set; }

        public string? PhoneNumber { get; set; }

        public string? Notes { get; set; }

        // MasterCRM AspNetUsers.Id. No database-level foreign key because users live in another database.
        public string AssignedAgentUserId { get; set; } = string.Empty;

        // MasterCRM AspNetUsers.Id of the Agent who converted the originating Lead. No cross-database FK.
        public string ConvertedByUserId { get; set; } = string.Empty;

        public DateTime ConvertedAt { get; set; } = DateTime.UtcNow;

        public string Status { get; set; } = CustomerStatuses.Active;

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        public DateTime? UpdatedAt { get; set; }

        public ICollection<CustomerPayment> Payments { get; set; } = new List<CustomerPayment>();

        public CustomerLoyaltyProfile? LoyaltyProfile { get; set; }

        public ICollection<CustomerLoyaltyHistory> LoyaltyHistory { get; set; } = new List<CustomerLoyaltyHistory>();

        public ICollection<Lead> ReferredLeads { get; set; } = new List<Lead>();

        public ICollection<CustomerBenefitRedemption> BenefitRedemptions { get; set; } = new List<CustomerBenefitRedemption>();
    }

    public static class CustomerTypes
    {
        public const string Buyer = LeadTypes.Buyer;
        public const string Seller = LeadTypes.Seller;

        public static readonly string[] All = { Buyer, Seller };
    }

    public static class CustomerStatuses
    {
        public const string Active = "Active";
        public const string Inactive = "Inactive";

        public static readonly string[] All = { Active, Inactive };
    }
}
