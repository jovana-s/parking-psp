using System.Data;
using Bank.Api.Common;
using Bank.Api.Infrastructure.Persistence;
using Bank.Domain;
using Microsoft.EntityFrameworkCore;

namespace Bank.Api.Features.Payments;

/// <summary>The key the PSP knows the payment by, also when the bank's answer with the payment ID was lost.</summary>
public sealed record GetPaymentStatusQuery(string? MerchantId, string? Stan, DateTimeOffset? PspTimestamp);

/// <param name="Status">CREATED, IN_PROGRESS, EXPIRED, APPROVED, DECLINED or REFUNDED.</param>
/// <param name="GlobalTransactionId">Null until the bank decided, like the other two fields about the decision.</param>
public sealed record PaymentStatusResponse(
    string PaymentId,
    string Status,
    Guid? GlobalTransactionId,
    DateTime? AcquirerTimestamp,
    decimal Amount,
    string Currency,
    string? DeclineReason,
    DateTime ExpiresAt);

/// <summary>
/// Tells the PSP how a payment ended when the callback did not arrive (special cases 2, 3 and 5). An unpaid payment past its
/// deadline is closed before the answer, so a payment reported as EXPIRED can never be charged afterwards.
/// </summary>
public sealed class GetPaymentStatusHandler(BankDbContext db, TimeProvider clock, ILogger<GetPaymentStatusHandler> logger)
{
    public async Task<Result<PaymentStatusResponse>> Handle(Guid pspClientId, GetPaymentStatusQuery query, CancellationToken ct)
    {
        if (query is not { MerchantId.Length: > 0 and <= 32, Stan.Length: 6, PspTimestamp: { } pspTimestamp })
        {
            return new Error(ErrorType.Validation, "invalid_request", "merchantId, stan (6 digits) and pspTimestamp are required.");
        }

        // Another PSP's payment looks the same as one that does not exist, so the answer reveals nothing.
        var merchantRef = await db.Merchants
            .Where(m => m.MerchantId == query.MerchantId && m.PspClientId == pspClientId)
            .Select(m => (Guid?)m.Id)
            .SingleOrDefaultAsync(ct);

        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);

        // The same lock as in PayByCard: a card payment that is just being processed finishes first, and then its outcome is read.
        var payment = await db.PaymentRequests
            .FromSql($"""
                SELECT * FROM payment_requests
                WHERE merchant_ref = {merchantRef} AND stan = {query.Stan} AND psp_timestamp = {pspTimestamp.UtcDateTime}
                FOR UPDATE
                """)
            .SingleOrDefaultAsync(ct);
        if (payment is null)
        {
            return new Error(ErrorType.NotFound, "unknown_payment", "The payment does not exist.");
        }

        // The time is read after the lock, because waiting for it takes time and the deadline may pass meanwhile.
        if (payment.ExpireIfUnpaid(clock.GetUtcNow().UtcDateTime))
        {
            await db.SaveChangesAsync(ct);
            logger.LogInformation("Payment request {RequestId} expired without a payment", payment.Id);
        }

        var outcome = await db.BankTransactions.AsNoTracking().SingleOrDefaultAsync(t => t.PaymentRequestId == payment.Id, ct);
        await transaction.CommitAsync(ct);

        return new PaymentStatusResponse(
            payment.PaymentId,
            outcome is null
                ? UpperSnakeEnumConverter<PaymentRequestStatus>.ToText(payment.Status)
                : UpperSnakeEnumConverter<BankTransactionStatus>.ToText(outcome.Status),
            outcome?.GlobalTransactionId,
            outcome?.AcquirerTimestamp,
            payment.Amount,
            payment.Currency,
            outcome?.DeclineReason.ToContractText(),
            payment.ExpiresAt);
    }
}
