using System.Data;
using Bank.Api.Common;
using Bank.Api.Features.Callbacks;
using Bank.Api.Infrastructure.Persistence;
using Bank.Api.Infrastructure.Security;
using Bank.Domain;
using Microsoft.EntityFrameworkCore;

namespace Bank.Api.Features.Payments;

/// <summary>
/// Makes the only attempt to pay a payment request with a card: checks the card, reserves the money and saves the outcome.
/// Everything is one database transaction, so a failure in the middle leaves neither a used attempt nor reserved money.
/// </summary>
public sealed class PayByCardHandler(
    BankDbContext db, CardSecurity cardSecurity, PaymentCompletion completion, CallbackQueue callbacks, TimeProvider clock,
    ILogger<PayByCardHandler> logger)
{
    /// <summary>
    /// Does nothing if the payment cannot be paid any more (already paid or declined, or past the deadline).
    /// The page then shows the real state.
    /// </summary>
    public async Task Handle(string paymentId, CardDetails card, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);

        // Locks the row until the commit: of two simultaneous attempts (e.g. a double click) the second one waits here
        // and then sees that the first one already finished the payment.
        var payment = await db.PaymentRequests
            .FromSql($"SELECT * FROM payment_requests WHERE payment_id = {paymentId} FOR UPDATE")
            .SingleOrDefaultAsync(ct);

        // Read after the lock, because waiting for it takes time and the deadline may pass meanwhile.
        var now = clock.GetUtcNow().UtcDateTime.ToMilliseconds();
        if (payment is null || payment.PayMethod != PayMethod.Card || !payment.CanBePaid(now))
        {
            return;
        }

        var panHash = cardSecurity.HashPan(card.Pan);
        var storedCard = await db.Cards.AsNoTracking().Include(c => c.Account).SingleOrDefaultAsync(c => c.PanHash == panHash, ct);

        var declineReason = Check(storedCard, card, payment.Currency);
        var outcome = await completion.Complete(payment, storedCard?.AccountId, storedCard?.Id, payment.Amount, declineReason, now, ct);
        await transaction.CommitAsync(ct);
        callbacks.Enqueue(outcome.Id);

        logger.LogInformation("Payment request {RequestId} finished: {Status} {DeclineReason} (global transaction ID {GlobalTransactionId})",
            payment.Id, outcome.Status, outcome.DeclineReason, outcome.GlobalTransactionId);
    }

    private DeclineReason? Check(Card? stored, CardDetails entered, string currency)
    {
        // The holder's name is not compared: people write it in different ways, and the number, date and CVV already prove the card.
        if (stored is null
            || (stored.ExpiryMonth, stored.ExpiryYear) != (entered.Expiry.Month, entered.Expiry.Year)
            || !cardSecurity.IsCvvCorrect(entered.Pan, entered.Expiry, entered.Cvv))
        {
            return DeclineReason.InvalidCardData;
        }

        if (stored.Status != CardStatus.Active)
        {
            return DeclineReason.CardBlocked;
        }

        return stored.Account.Currency == currency ? null : DeclineReason.CurrencyNotSupported;
    }
}
