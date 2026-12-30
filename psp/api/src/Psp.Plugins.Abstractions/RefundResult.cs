namespace Psp.Plugins.Abstractions;

/// <summary>What a plug-in needs to give the money back. The whole amount of the payment is always returned.</summary>
/// <param name="RefundId">The same in every attempt, so the payment service can recognize a repeated request.</param>
/// <param name="GlobalTransactionId">The payment service's ID of the successful payment.</param>
public sealed record RefundRequest(Guid RefundId, string GlobalTransactionId, string Reason);

/// <summary>The final answer of the payment service to a refund.</summary>
public sealed record RefundResult
{
    private RefundResult(string? refusalReason) => RefusalReason = refusalReason;

    /// <summary>Null when the money was given back.</summary>
    public string? RefusalReason { get; }

    public static RefundResult Completed { get; } = new(refusalReason: null);

    /// <summary>The payment service refused for good, and the money was not given back.</summary>
    public static RefundResult Refused(string reason) => new(reason);
}
