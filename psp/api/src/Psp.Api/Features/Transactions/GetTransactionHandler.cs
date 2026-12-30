using Microsoft.EntityFrameworkCore;
using Psp.Api.Common;
using Psp.Api.Infrastructure.Persistence;
using Psp.Api.Infrastructure.Security;

namespace Psp.Api.Features.Transactions;

/// <summary>Exactly one of the two is set. The global transaction ID is known to the merchant only after the outcome.</summary>
public sealed record GetTransactionQuery(string? MerchantOrderId, string? GlobalTransactionId);

/// <summary>Tells the merchant how its transaction stands, e.g. when a webhook did not arrive (special cases 2, 3 and 5).</summary>
public sealed class GetTransactionHandler(PspDbContext db, AmountSigner amountSigner, ILogger<GetTransactionHandler> logger)
{
    public async Task<Result<TransactionDetails>> Handle(Guid clientId, GetTransactionQuery query, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(query.MerchantOrderId) == string.IsNullOrEmpty(query.GlobalTransactionId))
        {
            return new Error(ErrorType.Validation, "invalid_request", "Exactly one of merchantOrderId and globalTransactionId is required.");
        }

        // Another merchant's transaction looks the same as one that does not exist, so the answer reveals nothing.
        var ownTransactions = db.Transactions.AsNoTracking().Where(t => t.ClientId == clientId);
        var found = await (string.IsNullOrEmpty(query.MerchantOrderId)
                ? ownTransactions.Where(t => t.GlobalTransactionId == query.GlobalTransactionId)
                : ownTransactions.Where(t => t.MerchantOrderId == query.MerchantOrderId))
            .Select(t => new
            {
                Transaction = t,
                MethodCode = db.PaymentMethods.Where(m => m.Id == t.PaymentMethodId).Select(m => m.Code).SingleOrDefault(),
                Refund = db.Refunds.Where(r => r.TransactionId == t.Id).OrderByDescending(r => r.RequestedAt).FirstOrDefault(),
            })
            .SingleOrDefaultAsync(ct);
        if (found is null)
        {
            return new Error(ErrorType.NotFound, "unknown_transaction", "The transaction does not exist.");
        }

        // Special case 1: a paid transaction moved to another order in the database must not confirm that order.
        if (!amountSigner.IsUnchanged(found.Transaction))
        {
            logger.LogCritical("The status of transaction {TransactionId} was not given: its amount, currency or order was changed in the database",
                found.Transaction.Id);
            return new Error(ErrorType.Rejected, "transaction_tampered", "The status of the transaction cannot be confirmed.");
        }

        return TransactionDetails.From(found.Transaction, found.MethodCode, found.Refund);
    }
}
