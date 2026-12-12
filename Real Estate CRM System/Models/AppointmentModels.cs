namespace RealEstate.desktop.Services;

// ---------------------------------------------------------------------------
// Viewing Appointments (matched to ViewingAppointmentEndpoints.cs)
// ---------------------------------------------------------------------------
public static class ViewingAppointmentStatuses
{
    public const string Scheduled = "Scheduled";
    public const string Confirmed = "Confirmed";
    public const string Completed = "Completed";
    public const string Cancelled = "Cancelled";
    public const string NoShow = "NoShow";

    public static readonly string[] All = [Scheduled, Confirmed, Completed, Cancelled, NoShow];

    public static bool IsScheduled(string? status) => Matches(status, Scheduled);

    public static bool IsConfirmed(string? status) => Matches(status, Confirmed);

    public static bool IsCompleted(string? status) => Matches(status, Completed);

    public static bool IsCancelled(string? status) => Matches(status, Cancelled);

    public static bool IsNoShow(string? status) => Matches(status, NoShow);

    public static bool IsActiveSchedulingStatus(string? status) =>
        Matches(status, Scheduled) || Matches(status, Confirmed);

    public static bool IsTerminal(string? status) =>
        Matches(status, Completed) || Matches(status, Cancelled) || Matches(status, NoShow);

    public static string ToDisplayLabel(string? status)
    {
        if (string.IsNullOrWhiteSpace(status))
        {
            return "Unknown";
        }

        string trimmed = status.Trim();
        if (Matches(trimmed, Scheduled)) return Scheduled;
        if (Matches(trimmed, Confirmed)) return Confirmed;
        if (Matches(trimmed, Completed)) return Completed;
        if (Matches(trimmed, Cancelled)) return Cancelled;
        if (Matches(trimmed, NoShow)) return "No-Show";
        return trimmed;
    }

    private static bool Matches(string? actual, string expected) =>
        !string.IsNullOrWhiteSpace(actual) &&
        string.Equals(actual.Trim(), expected, StringComparison.OrdinalIgnoreCase);
}

public sealed class ViewingAppointmentDto
{
    public int ViewingAppointmentId { get; set; }
    public string AppointmentCode { get; set; } = string.Empty;
    public int PropertyId { get; set; }
    public int LeadId { get; set; }
    public string AssignedAgentUserId { get; set; } = string.Empty;
    public DateTime ScheduledStartAt { get; set; }
    public DateTime ScheduledEndAt { get; set; }
    public string Status { get; set; } = ViewingAppointmentStatuses.Scheduled;
    public string? Notes { get; set; }
    public string? OutcomeNotes { get; set; }
    public string? CancellationReason { get; set; }
    public DateTime? CompletedAt { get; set; }
    public DateTime? CancelledAt { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
}

public sealed class SaveViewingAppointmentDto
{
    public int PropertyId { get; set; }
    public int LeadId { get; set; }
    public DateTimeOffset ScheduledStartAt { get; set; }
    public DateTimeOffset ScheduledEndAt { get; set; }
    public string? Notes { get; set; }
    public string? OutcomeNotes { get; set; }
}

public sealed class CompleteViewingAppointmentDto
{
    public string? OutcomeNotes { get; set; }
}

public sealed class CancelViewingAppointmentDto
{
    public string CancellationReason { get; set; } = string.Empty;
}

public sealed class NoShowViewingAppointmentDto
{
    public string? OutcomeNotes { get; set; }
}

public sealed class ViewingAppointmentQuery
{
    public string? Status { get; set; }
    public int? PropertyId { get; set; }
    public int? LeadId { get; set; }
    public string? AssignedAgentUserId { get; set; }
    public DateTime? FromDateUtc { get; set; }
    public DateTime? ToDateUtc { get; set; }
}
