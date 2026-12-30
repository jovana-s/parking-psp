using Bank.Api.Infrastructure.Persistence;
using Bank.Domain;
using Microsoft.EntityFrameworkCore;

namespace Bank.Api.Features.Payments;

/// <summary>
/// Reserves the money and saves the outcome of a payment. The same for a card and a QR code, so the rule that the same money is
/// never spent twice is in one place.
/// </summary>
public sealed class PaymentCompletion(BankDbContext db)
{
    /// <summary>The caller has locked the payment request, checked that it can be paid, and commits afterwards.</summary>
    /// <param name="payerAccountId">Null when the card is unknown.</param>
    /// <param name="cardId">Null for a QR code or an unknown card.</param>
    /// <param name="amount">What the payer is charged, in the currency of the account. For a QR code this is the converted amount.</param>
    /// <param name="declineReason">Why the payment is already refused. Null if only the money is left to check.</param>
    public async Task<BankTransaction> Complete(
        PaymentRequest payment, Guid? payerAccountId, Guid? cardId, decimal amount, DeclineReason? declineReason, DateTime now, CancellationToken ct)
    {
        if (declineReason is null && !await TryReserve(payerAccountId, amount, ct))
        {
            declineReason = DeclineReason.InsufficientFunds;
        }

        var outcome = BankTransaction.Create(payment, payerAccountId, cardId, declineReason, now);
        db.BankTransactions.Add(outcome);
        if (declineReason is null)
        {
            db.Holds.Add(new Hold
            {
                Id = Guid.CreateVersion7(now),
                AccountId = payerAccountId!.Value,
                BankTransactionId = outcome.Id,
                Amount = amount,
                Status = HoldStatus.Active,
                CreatedAt = now,
            });
        }

        payment.Finish(approved: declineReason is null, now);
        await db.SaveChangesAsync(ct);
        return outcome;
    }

    /// <summary>
    /// Checks and reserves in one UPDATE. Reading the balance first and reserving afterwards would let two simultaneous payments
    /// both see enough money and spend it twice (special case 8). Here the second UPDATE waits for the first and counts with its result.
    /// </summary>
    private async Task<bool> TryReserve(Guid? accountId, decimal amount, CancellationToken ct) =>
        await db.Accounts
            .Where(a => a.Id == accountId && a.Balance - a.Reserved >= amount)
            .ExecuteUpdateAsync(set => set.SetProperty(a => a.Reserved, a => a.Reserved + amount), ct) == 1;
}
