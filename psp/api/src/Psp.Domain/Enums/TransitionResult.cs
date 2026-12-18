namespace Psp.Domain;

/// <summary>Outcome of a requested status change.</summary>
public enum TransitionResult
{
    /// <summary>The status changed and the change was recorded in the history.</summary>
    Applied,
    /// <summary>
    /// The transaction already had this outcome (e.g. a repeated callback, or a callback after a faster status
    /// check). Nothing changed and nothing was recorded, so a repeated message is harmless.
    /// </summary>
    Unchanged,
    /// <summary>The change is not allowed from the current status. Nothing changed.</summary>
    Rejected,
}
