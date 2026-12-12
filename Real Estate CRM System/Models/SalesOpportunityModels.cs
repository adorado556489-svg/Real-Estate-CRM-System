namespace RealEstate.desktop.Services;

// ---------------------------------------------------------------------------
// Sales Opportunities (matched to SalesOpportunityEndpoints.cs)
// ---------------------------------------------------------------------------
public static class SalesOpportunityStages
{
    public const string Prospecting = "Prospecting";
    public const string Qualified = "Qualified";
    public const string Viewing = "Viewing";
    public const string Negotiation = "Negotiation";
    public const string OnHold = "OnHold";
    public const string Won = "Won";
    public const string Lost = "Lost";
    public const string Cancelled = "Cancelled";

    public static readonly string[] Open = [Prospecting, Qualified, Viewing, Negotiation, OnHold];
    public static readonly string[] Terminal = [Won, Lost, Cancelled];
    public static readonly string[] All = [Prospecting, Qualified, Viewing, Negotiation, OnHold, Won, Lost, Cancelled];

    public static bool IsOpen(string? stage) =>
        !string.IsNullOrWhiteSpace(stage) &&
        Open.Any(s => string.Equals(s, stage.Trim(), StringComparison.OrdinalIgnoreCase));

    public static bool IsTerminal(string? stage) =>
        !string.IsNullOrWhiteSpace(stage) &&
        Terminal.Any(s => string.Equals(s, stage.Trim(), StringComparison.OrdinalIgnoreCase));

    public static bool IsWon(string? stage) => Matches(stage, Won);

    public static bool IsLost(string? stage) => Matches(stage, Lost);

    public static bool IsCancelled(string? stage) => Matches(stage, Cancelled);

    public static string ToDisplayLabel(string? stage)
    {
        if (string.IsNullOrWhiteSpace(stage))
        {
            return "Unknown";
        }

        string trimmed = stage.Trim();
        if (Matches(trimmed, Prospecting)) return Prospecting;
        if (Matches(trimmed, Qualified)) return Qualified;
        if (Matches(trimmed, Viewing)) return Viewing;
        if (Matches(trimmed, Negotiation)) return Negotiation;
        if (Matches(trimmed, OnHold)) return "On Hold";
        if (Matches(trimmed, Won)) return Won;
        if (Matches(trimmed, Lost)) return Lost;
        if (Matches(trimmed, Cancelled)) return Cancelled;
        return trimmed;
    }

    private static bool Matches(string? actual, string expected) =>
        !string.IsNullOrWhiteSpace(actual) &&
        string.Equals(actual.Trim(), expected, StringComparison.OrdinalIgnoreCase);
}

public sealed class SalesOpportunityDto
{
    public int SalesOpportunityId { get; set; }
    public string OpportunityCode { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public int LeadId { get; set; }
    public string LeadName { get; set; } = string.Empty;
    public int PropertyId { get; set; }
    public string PropertyCode { get; set; } = string.Empty;
    public string PropertyName { get; set; } = string.Empty;
    public string AssignedAgentUserId { get; set; } = string.Empty;
    public DateTime AssignedAt { get; set; }
    public string Stage { get; set; } = SalesOpportunityStages.Prospecting;
    public DateTime StageChangedAt { get; set; }
    public decimal? EstimatedValue { get; set; }
    public DateOnly? ExpectedCloseDate { get; set; }
    public string? Notes { get; set; }
    public decimal? ClosedAmount { get; set; }
    public DateTime? ClosedAt { get; set; }
    public string? LossReason { get; set; }
    public string? OutcomeNotes { get; set; }
    public string? CancellationReason { get; set; }
    public DateTime? CancelledAt { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
}

public sealed class CreateSalesOpportunityDto
{
    public string? OpportunityCode { get; set; }
    public string? Title { get; set; }
    public int? LeadId { get; set; }
    public int? PropertyId { get; set; }
    public decimal? EstimatedValue { get; set; }
    public DateOnly? ExpectedCloseDate { get; set; }
    public string? Notes { get; set; }
}

public sealed class UpdateSalesOpportunityDto
{
    public string? OpportunityCode { get; set; }
    public string? Title { get; set; }
    public decimal? EstimatedValue { get; set; }
    public DateOnly? ExpectedCloseDate { get; set; }
    public string? Notes { get; set; }
}

public sealed class ChangeSalesOpportunityStageDto
{
    public string? Stage { get; set; }
}

public sealed class LoseSalesOpportunityDto
{
    public string? LossReason { get; set; }
    public string? OutcomeNotes { get; set; }
}

public sealed class CancelSalesOpportunityDto
{
    public string? CancellationReason { get; set; }
}

public sealed class SalesOpportunityQuery
{
    public string? AssignedAgentUserId { get; set; }
    public string? Stage { get; set; }
    public int? LeadId { get; set; }
    public int? PropertyId { get; set; }
    public bool? IsActive { get; set; }
    public bool OpenOnly { get; set; }
}
