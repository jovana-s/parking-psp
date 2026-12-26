using Microsoft.EntityFrameworkCore;
using Psp.Api.Features.StatusChecks;
using Psp.Api.Infrastructure.Persistence;
using Psp.Domain;
using Psp.Plugins.Abstractions;

namespace Psp.Api.Features.Payments;

/// <summary>
/// A returning customer goes to the payment page, which sends them on to the merchant once the outcome is known. It is usually
/// known already; if not, the payment service is asked at once, so the customer does not wait for the background job.
/// </summary>
public sealed class CustomerReturnHandler(PspDbContext db, TransactionStatusChecker statusChecker) : ICustomerReturnHandler
{
    public async Task<string?> FindNextPage(Guid transactionId, CancellationToken ct)
    {
        var transaction = await db.Transactions
            .Where(t => t.Id == transactionId)
            .Select(t => new { t.PaymentToken, t.Status })
            .SingleOrDefaultAsync(ct);
        if (transaction is null)
        {
            return null;
        }

        if (transaction.Status == TransactionStatus.AwaitingPayment)
        {
            await statusChecker.Check(transactionId, ct);
        }

        return $"/pay/{transaction.PaymentToken}?returned=true";
    }
}
