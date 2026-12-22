using Microsoft.EntityFrameworkCore;
using Psp.Api.Common;
using Psp.Api.Infrastructure.Persistence;
using Psp.Api.Infrastructure.Security;
using Psp.Domain;
using Psp.Plugins.Abstractions;

namespace Psp.Api.Features.Payments;

/// <param name="Token">The random part of the payment page address.</param>
/// <param name="MethodCode">The code of the chosen method, e.g. "CARD".</param>
public sealed record ChoosePaymentMethodCommand(string Token, string? MethodCode);

/// <summary>
/// The customer chooses how to pay. The method is locked and the transaction moves to AWAITING_PAYMENT exactly
/// once, so a double click or a second tab can never start a second payment (special case 4). Then the plug-in of
/// the method opens the payment and tells where the customer pays.
/// </summary>
public sealed class ChoosePaymentMethodHandler(
    PspDbContext db,
    AvailablePaymentMethods availableMethods,
    SecretProtector protector,
    TimeProvider clock,
    ILogger<ChoosePaymentMethodHandler> logger)
{
    public async Task<Result<PaymentStart>> Handle(ChoosePaymentMethodCommand command, CancellationToken ct)
    {
        var locked = await LockMethod(command, ct);
        if (!locked.IsSuccess)
        {
            return locked.Error!;
        }

        // Only now, after the commit: the plug-in calls another system, and no lock may wait for that.
        var (plugin, payment) = locked.Value;
        try
        {
            return await plugin.Start(payment, ct);
        }
        catch (Exception exception) when (!ct.IsCancellationRequested)
        {
            // It is unknown whether the payment was opened, so the transaction keeps waiting. A plug-in that fails
            // must not break the page.
            logger.LogError(exception, "Plug-in {MethodCode} could not start the payment of transaction {TransactionId}",
                plugin.Code, payment.TransactionId);
            return PaymentStart.Unavailable;
        }
    }

    private async Task<Result<LockedPayment>> LockMethod(ChoosePaymentMethodCommand command, CancellationToken ct)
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

        // The form could have been changed in the browser, so the server applies the same rule as the page again.
        var method = (await availableMethods.For(transaction.ClientId, transaction.Currency, ct))
            .SingleOrDefault(m => m.Code == command.MethodCode);
        if (method is null)
        {
            return new Error(ErrorType.Rejected, "method_not_available", "This payment method is not available.");
        }

        var now = clock.GetUtcNow().UtcDateTime;
        var result = transaction.ChoosePaymentMethod(method.Id, now);
        // A repeated choice (Unchanged) goes on to the same payment, but no payment is started after the deadline.
        if (result == TransitionResult.Rejected || transaction.IsPastDeadline(now))
        {
            return new Error(ErrorType.Rejected, "choice_closed", "A payment method can no longer be chosen.");
        }

        var settings = protector.Unprotect(
            method.ConfigEncrypted, SecretPurposes.PaymentMethodConfig(transaction.ClientId, method.Id));

        if (result == TransitionResult.Applied)
        {
            // The new status and its history row are saved together, or not at all. The version check stays as a second
            // guard: a change made without the lock would still be refused (DbUpdateConcurrencyException, 409).
            await db.SaveChangesAsync(ct);
            // Never log the token: it is the key to the payment page.
            logger.LogInformation("Payment method {MethodCode} chosen for transaction {TransactionId}", method.Code, transaction.Id);
        }

        await dbTransaction.CommitAsync(ct);

        return new LockedPayment(method.Plugin, new PaymentContext(
            transaction.Id, transaction.Amount, transaction.Currency, transaction.ExpiresAt, settings));
    }

    private sealed record LockedPayment(IPaymentMethodPlugin Plugin, PaymentContext Payment);
}
