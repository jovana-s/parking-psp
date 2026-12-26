using Bank.Domain;

namespace Bank.Api.Features.Payments;

public static class DeclineReasonText
{
    /// <summary>The names agreed with the PSP, the same in the callback and in the status check.</summary>
    public static string? ToContractText(this DeclineReason? reason) => reason switch
    {
        null => null,
        DeclineReason.InvalidCardData => "invalid_card_data",
        DeclineReason.CardBlocked => "card_blocked",
        DeclineReason.InsufficientFunds => "insufficient_funds",
        DeclineReason.CurrencyNotSupported => "currency_not_supported",
        _ => throw new InvalidOperationException($"Unknown decline reason {reason}."),
    };
}
