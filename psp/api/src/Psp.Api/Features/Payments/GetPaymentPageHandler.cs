using Microsoft.EntityFrameworkCore;
using Psp.Api.Infrastructure.Persistence;
using Psp.Api.Infrastructure.Security;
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
public sealed class GetPaymentPageHandler(
    PspDbContext db, AvailablePaymentMethods availableMethods, AmountSigner amountSigner, TimeProvider clock)
{
    public async Task<PaymentPageView?> Handle(string token, CancellationToken ct)
    {
        var page = await db.Transactions
            .AsNoTracking()
            .Where(t => t.PaymentToken == token)
            .Select(t => new
            {
                Transaction = t,
                Merchant = db.Clients.Where(c => c.Id == t.ClientId)
                    .Select(c => new { c.Name, c.SuccessUrl, c.FailedUrl, c.ErrorUrl })
                    .Single(),
            })
            .SingleOrDefaultAsync(ct);

        if (page is null)
        {
            return null;
        }

        var transaction = page.Transaction;
        var now = clock.GetUtcNow().UtcDateTime;
        var state = transaction.Status switch
        {
            TransactionStatus.Initiated when now >= transaction.ExpiresAt => PaymentPageState.Expired,
            // Changed in the database: no payment can be opened, so the customer is not offered one.
            TransactionStatus.Initiated when !amountSigner.IsUnchanged(transaction) => PaymentPageState.Error,
            TransactionStatus.Initiated => PaymentPageState.ChooseMethod,
            TransactionStatus.AwaitingPayment => PaymentPageState.InProgress,
            TransactionStatus.Success or TransactionStatus.RefundPending or TransactionStatus.Refunded => PaymentPageState.Paid,
            TransactionStatus.Failed => PaymentPageState.Failed,
            TransactionStatus.Error => PaymentPageState.Error,
            _ => PaymentPageState.Expired,
        };

        // Before the deadline the customer can choose a method, or go on with the one already chosen.
        IReadOnlyList<PaymentMethodOption> methods =
            state is PaymentPageState.ChooseMethod or PaymentPageState.InProgress && now < transaction.ExpiresAt
                ? (await availableMethods.For(transaction.ClientId, transaction.Currency, ct))
                    .Where(m => transaction.PaymentMethodId is null || m.Id == transaction.PaymentMethodId)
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
            : $"{returnBase}{(returnBase.Contains('?') ? '&' : '?')}merchantOrderId={Uri.EscapeDataString(transaction.MerchantOrderId)}";

        return new PaymentPageView(page.Merchant.Name, transaction.Amount, transaction.Currency, transaction.ExpiresAt, state, methods, returnUrl);
    }
}
