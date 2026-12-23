using Microsoft.EntityFrameworkCore;
using Psp.Api.Infrastructure.Persistence;
using Psp.Domain;

namespace Psp.Api.Features.Payments;

/// <summary>What the customer can do on the payment page.</summary>
public enum PaymentPageState
{
    /// <summary>The customer can choose a payment method.</summary>
    ChooseMethod,

    /// <summary>A method was chosen and the payment service is waiting for the customer.</summary>
    InProgress,

    Paid,
    Failed,
    Error,
    Expired,
}

public sealed record PaymentMethodOption(string Code, string DisplayName);

/// <param name="Methods">The methods to choose from, or only the chosen one while its payment can still go on.</param>
/// <param name="ReturnUrl">Where the customer goes back to the merchant; null while the payment can still go on.</param>
public sealed record PaymentPageView(
    string MerchantName,
    decimal Amount,
    string Currency,
    DateTime ExpiresAt,
    PaymentPageState State,
    IReadOnlyList<PaymentMethodOption> Methods,
    string? ReturnUrl);

/// <summary>
/// Reads the transaction behind a payment page address. The token in the address is the only key: it is random
/// (128 bits), so the page of another transaction cannot be found by guessing.
/// </summary>
public sealed class GetPaymentPageHandler(PspDbContext db, AvailablePaymentMethods availableMethods, TimeProvider clock)
{
    public async Task<PaymentPageView?> Handle(string token, CancellationToken ct)
    {
        var page = await db.Transactions
            .AsNoTracking()
            .Where(t => t.PaymentToken == token)
            .Select(t => new
            {
                t.ClientId,
                t.MerchantOrderId,
                t.Amount,
                t.Currency,
                t.Status,
                t.PaymentMethodId,
                t.ExpiresAt,
                Merchant = db.Clients.Where(c => c.Id == t.ClientId)
                    .Select(c => new { c.Name, c.SuccessUrl, c.FailedUrl, c.ErrorUrl })
                    .Single(),
            })
            .SingleOrDefaultAsync(ct);

        if (page is null)
        {
            return null;
        }

        var now = clock.GetUtcNow().UtcDateTime;
        var state = page.Status switch
        {
            TransactionStatus.Initiated when now >= page.ExpiresAt => PaymentPageState.Expired,
            TransactionStatus.Initiated => PaymentPageState.ChooseMethod,
            TransactionStatus.AwaitingPayment => PaymentPageState.InProgress,
            TransactionStatus.Success or TransactionStatus.RefundPending or TransactionStatus.Refunded => PaymentPageState.Paid,
            TransactionStatus.Failed => PaymentPageState.Failed,
            TransactionStatus.Error => PaymentPageState.Error,
            _ => PaymentPageState.Expired,
        };

        // Before the deadline the customer can choose a method, or go on with the one already chosen.
        IReadOnlyList<PaymentMethodOption> methods =
            state is PaymentPageState.ChooseMethod or PaymentPageState.InProgress && now < page.ExpiresAt
                ? (await availableMethods.For(page.ClientId, page.Currency, ct))
                    .Where(m => page.PaymentMethodId is null || m.Id == page.PaymentMethodId)
                    .Select(m => new PaymentMethodOption(m.Code, m.DisplayName))
                    .ToList()
                : [];

        // The same addresses the merchant agreed on at registration; the redirect only says which order it was.
        var returnBase = state switch
        {
            PaymentPageState.Paid => page.Merchant.SuccessUrl,
            PaymentPageState.Failed or PaymentPageState.Expired => page.Merchant.FailedUrl,
            PaymentPageState.Error => page.Merchant.ErrorUrl,
            _ => null,
        };
        var returnUrl = returnBase is null
            ? null
            : $"{returnBase}{(returnBase.Contains('?') ? '&' : '?')}merchantOrderId={Uri.EscapeDataString(page.MerchantOrderId)}";

        return new PaymentPageView(page.Merchant.Name, page.Amount, page.Currency, page.ExpiresAt, state, methods, returnUrl);
    }
}
