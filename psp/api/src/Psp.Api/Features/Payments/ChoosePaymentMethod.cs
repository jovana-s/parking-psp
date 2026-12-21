using Microsoft.EntityFrameworkCore;
using Psp.Api.Common;
using Psp.Api.Infrastructure.Persistence;
using Psp.Domain;

namespace Psp.Api.Features.Payments;

/// <param name="Token">The random part of the payment page address.</param>
/// <param name="MethodCode">The code of the chosen method, e.g. "CARD".</param>
public sealed record ChoosePaymentMethodCommand(string Token, string? MethodCode);

/// <summary>
/// The customer chooses how to pay. The method is locked and the transaction moves to AWAITING_PAYMENT exactly
/// once, so a double click or a second tab can never start a second payment (special case 4).
/// </summary>
public sealed class ChoosePaymentMethodHandler(PspDbContext db, TimeProvider clock, ILogger<ChoosePaymentMethodHandler> logger)
{
    public async Task<Result<TransitionResult>> Handle(ChoosePaymentMethodCommand command, CancellationToken ct)
    {
        // Several requests may change the same transaction at once (a double click, two tabs). The first one locks
        // the row (FOR UPDATE) and the others wait until it commits, then see the result. Without the lock, saving
        // the history row first takes a shared lock on the transaction (foreign key check), and two requests that both
        // hold it and both want to update the row block each other: a deadlock. The lock is held only for these few
        // queries, never while waiting for another system.
        await using var dbTransaction = await db.Database.BeginTransactionAsync(ct);
        var transaction = await db.Transactions
            .FromSql($"SELECT * FROM transactions WHERE payment_token = {command.Token} FOR UPDATE")
            .SingleOrDefaultAsync(ct);
        if (transaction is null)
        {
            return new Error(ErrorType.NotFound, "payment_not_found", "The payment does not exist.");
        }

        // Only a method the merchant subscribed to and that is switched on, the same rule as on the page.
        // The form could have been changed in the browser, so the server checks it again.
        var methodId = await db.ClientPaymentMethods
            .Where(m => m.ClientId == transaction.ClientId && m.Active && m.PaymentMethod.Enabled
                && m.PaymentMethod.Code == command.MethodCode)
            .Select(m => (Guid?)m.PaymentMethodId)
            .SingleOrDefaultAsync(ct);
        if (methodId is null)
        {
            return new Error(ErrorType.Rejected, "method_not_available", "This payment method is not available.");
        }

        var result = transaction.ChoosePaymentMethod(methodId.Value, clock.GetUtcNow().UtcDateTime);
        if (result != TransitionResult.Applied)
        {
            return result == TransitionResult.Unchanged
                ? TransitionResult.Unchanged
                : new Error(ErrorType.Rejected, "choice_closed", "A payment method can no longer be chosen.");
        }

        // The new status and its history row are saved together, or not at all. The version check stays as a second
        // guard: a change made without the lock would still be refused (DbUpdateConcurrencyException, 409).
        await db.SaveChangesAsync(ct);
        await dbTransaction.CommitAsync(ct);

        // Never log the token: it is the key to the payment page.
        logger.LogInformation("Payment method {MethodCode} chosen for transaction {TransactionId}", command.MethodCode, transaction.Id);
        return TransitionResult.Applied;
    }
}
