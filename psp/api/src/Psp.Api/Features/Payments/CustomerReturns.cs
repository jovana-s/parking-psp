using Microsoft.EntityFrameworkCore;
using Psp.Api.Infrastructure.Persistence;
using Psp.Plugins.Abstractions;

namespace Psp.Api.Features.Payments;

/// <summary>A returning customer goes to the payment page, which sends them on to the merchant once the outcome is known.</summary>
public sealed class CustomerReturns(PspDbContext db) : ICustomerReturns
{
    public async Task<string?> FindNextPage(Guid transactionId, CancellationToken ct)
    {
        var token = await db.Transactions
            .Where(t => t.Id == transactionId)
            .Select(t => t.PaymentToken)
            .SingleOrDefaultAsync(ct);
        return token is null ? null : $"/pay/{token}?returned=true";
    }
}
