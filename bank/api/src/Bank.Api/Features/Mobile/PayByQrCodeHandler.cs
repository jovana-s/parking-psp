using System.Data;
using Bank.Api.Common;
using Bank.Api.Features.Callbacks;
using Bank.Api.Features.Payments;
using Bank.Api.Infrastructure.Persistence;
using Bank.Domain;
using Microsoft.EntityFrameworkCore;

namespace Bank.Api.Features.Mobile;

/// <param name="QrText">The text read from the QR code.</param>
public sealed record PayByQrCodeCommand(string? QrText);

/// <param name="Status">APPROVED or DECLINED.</param>
/// <param name="DeclineReason">Null when approved.</param>
public sealed record QrPaymentResult(string Status, string? DeclineReason, decimal AmountRsd, Guid GlobalTransactionId, DateTime DecidedAt);

/// <summary>
/// The customer confirmed the payment of a scanned QR code: makes the only attempt to pay it, from the signed-in customer's
/// account. As with a card, everything is one database transaction.
/// </summary>
public sealed class PayByQrCodeHandler(
    BankDbContext db, PaymentCompletion completion, CallbackQueue callbacks, TimeProvider clock, ILogger<PayByQrCodeHandler> logger)
{
    public async Task<Result<QrPaymentResult>> Handle(Guid customerId, PayByQrCodeCommand command, CancellationToken ct)
    {
        var scanned = await db.FindPayment(command.QrText, ct);
        if (!scanned.IsSuccess)
        {
            return scanned.Error!;
        }

        var qr = scanned.Value;
        var accountId = await db.Accounts.Where(a => a.CustomerId == customerId).Select(a => a.Id).SingleAsync(ct);

        // Locked until the commit: if two people confirm the same code, the second one waits here and then sees that it is finished.
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        var payment = await db.PaymentRequests
            .FromSql($"SELECT * FROM payment_requests WHERE id = {qr.PaymentRequestId} FOR UPDATE")
            .SingleAsync(ct);

        var finished = await db.BankTransactions.AsNoTracking().SingleOrDefaultAsync(t => t.PaymentRequestId == payment.Id, ct);
        if (finished is not null)
        {
            // The phone lost the answer and the customer confirms again: the same outcome, and nothing more is charged.
            return finished.PayerAccountId == accountId ? ToResult(finished, qr) : ScannedQrCode.AlreadyFinished;
        }

        // Read after the lock, because waiting for it takes time and the deadline may pass meanwhile.
        var now = clock.GetUtcNow().UtcDateTime.ToMilliseconds();
        if (!payment.CanBePaid(now))
        {
            return ScannedQrCode.Expired;
        }

        // The amount is the one saved when the code was made, not the one from the phone.
        var outcome = await completion.Complete(payment, accountId, cardId: null, qr.AmountRsd, declineReason: null, now, ct);
        await transaction.CommitAsync(ct);
        callbacks.Enqueue(outcome.Id);

        logger.LogInformation("Payment request {RequestId} finished by QR code: {Status} {DeclineReason} (global transaction ID {GlobalTransactionId})",
            payment.Id, outcome.Status, outcome.DeclineReason, outcome.GlobalTransactionId);
        return ToResult(outcome, qr);
    }

    // A refunded payment was approved at the moment the customer asks about.
    private static QrPaymentResult ToResult(BankTransaction outcome, QrPayment qr) => new(
        outcome.Status == BankTransactionStatus.Declined ? "DECLINED" : "APPROVED",
        outcome.DeclineReason.ToContractText(), qr.AmountRsd, outcome.GlobalTransactionId, outcome.AcquirerTimestamp);
}
