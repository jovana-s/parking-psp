namespace Parking.Api.Domain;

/// <summary>Append-only log. Every entry carries the hash of the previous one (PrevHash).</summary>
public class AuditLogEntry
{
    public long Id { get; set; }
    public DateTime OccurredAt { get; set; }
    public string Actor { get; set; } = string.Empty;
    public string Action { get; set; } = string.Empty;
    public string Entity { get; set; } = string.Empty;
    public string? Details { get; set; }
    public string? PrevHash { get; set; }
    public string Hash { get; set; } = string.Empty;
}
