namespace Bank.Domain;

/// <summary>
/// One line of the audit log: who did what, to what, when, from where and whether it succeeded. Lines are only added.
/// Each one contains the hash of the previous one, so a line that is later changed, removed or inserted breaks the chain.
/// </summary>
public class AuditLogEntry
{
    public const int MaxActorLength = 100;
    public const int MaxTargetLength = 100;
    public const int MaxOriginLength = 50;
    public const int MaxDetailsLength = 300;

    /// <summary>1, 2, 3... without gaps, so a missing line is noticed.</summary>
    public long Id { get; init; }
    public DateTime OccurredAt { get; init; }
    /// <summary>E.g. "customer:ana", "psp:PSP-001" or "console:app" for a command on the server.</summary>
    public string Actor { get; init; } = string.Empty;
    public AuditAction Action { get; init; }
    /// <summary>What the action was about, e.g. "card:****4242". Null when nothing particular.</summary>
    public string? Target { get; init; }
    public bool Succeeded { get; init; }
    /// <summary>The network address, or "console".</summary>
    public string Origin { get; init; } = string.Empty;
    /// <summary>E.g. the reason of a refusal. Never passwords, keys, card numbers or CVVs.</summary>
    public string? Details { get; init; }
    /// <summary>Empty for the first line.</summary>
    public string PreviousHash { get; init; } = string.Empty;
    public string Hash { get; set; } = string.Empty;
}

/// <summary>
/// The end of the audit log, always a single row. Whoever adds a line locks it first, so two lines never continue the same one.
/// It also shows when lines are missing at the end, which the chain itself cannot.
/// </summary>
public class AuditLogHead
{
    public const int SingleId = 1;

    public int Id { get; init; }
    public long LastEntryId { get; init; }
    public string LastHash { get; init; } = string.Empty;
}
