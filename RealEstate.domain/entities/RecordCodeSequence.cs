using System;
using System.Collections.Generic;

namespace RealEstate.domain.entities
{
    /// <summary>
    /// Canonical module prefixes used by automatic record code generation (<c>PREFIX-YYYY-NNNNNN</c>).
    /// </summary>
    public static class RecordCodePrefixes
    {
        public const string Property = "PROP";
        public const string Lead = "LEAD";
        public const string BuyerInquiry = "INQ";
        public const string PropertySubmission = "SUB";
        public const string ViewingAppointment = "VIEW";
        public const string SalesOpportunity = "SALE";
        public const string Offer = "OFR";
        public const string Payment = "PAY";
        public const string Commission = "COMM";
        public const string Customer = "CUST";
        public const string CommissionRule = "RULE";
        public const string CustomerDocument = "DOC";
        public const string LoyaltyBenefit = "BEN";
        public const string Promotion = "PRM";
        public const string BenefitRedemption = "RDM";

        public static readonly IReadOnlyList<string> All =
        [
            Property,
            Lead,
            BuyerInquiry,
            PropertySubmission,
            ViewingAppointment,
            SalesOpportunity,
            Offer,
            Payment,
            Commission,
            Customer,
            CommissionRule,
            CustomerDocument,
            LoyaltyBenefit,
            Promotion,
            BenefitRedemption,
        ];

        private static readonly HashSet<string> CanonicalSet = new(All, StringComparer.OrdinalIgnoreCase);

        public static bool IsValid(string? prefix) =>
            !string.IsNullOrWhiteSpace(prefix) && CanonicalSet.Contains(prefix.Trim());

        public static string Normalize(string? prefix)
        {
            if (string.IsNullOrWhiteSpace(prefix))
            {
                throw new ArgumentException("Module prefix is required.", nameof(prefix));
            }

            var normalized = prefix.Trim().ToUpperInvariant();
            if (!CanonicalSet.Contains(normalized))
            {
                throw new ArgumentOutOfRangeException(
                    nameof(prefix),
                    prefix,
                    $"Unsupported record code module prefix '{prefix}'.");
            }

            return normalized;
        }
    }

    /// <summary>
    /// Tracks the last allocated sequential code number per company, module prefix, and UTC year.
    /// Numbers strictly increment and are never decremented when business records are deleted or archived.
    /// </summary>
    public class RecordCodeSequence
    {
        public int CompanyId { get; set; }

        public string ModulePrefix { get; set; } = string.Empty;

        public int SequenceYear { get; set; }

        public int LastNumber { get; set; }

        public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
    }
}
