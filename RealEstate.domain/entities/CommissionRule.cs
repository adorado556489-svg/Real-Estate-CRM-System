using System;

namespace RealEstate.domain.entities
{
    public class CommissionRule
    {
        public int CommissionRuleId { get; set; }

        public string RuleCode { get; set; } = string.Empty;

        public string Name { get; set; } = string.Empty;

        public string? Description { get; set; }

        public string CalculationType { get; set; } = CommissionCalculationTypes.Percentage;

        public decimal RatePercent { get; set; }

        public bool IsActive { get; set; } = true;

        // MasterCRM AspNetUsers.Id. No cross-database foreign key.
        public string CreatedByUserId { get; set; } = string.Empty;

        // MasterCRM AspNetUsers.Id. No cross-database foreign key.
        public string? UpdatedByUserId { get; set; }

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        public DateTime? UpdatedAt { get; set; }
    }

    public static class CommissionCalculationTypes
    {
        public const string Percentage = "Percentage";

        public static readonly string[] All =
        {
            Percentage
        };
    }
}
