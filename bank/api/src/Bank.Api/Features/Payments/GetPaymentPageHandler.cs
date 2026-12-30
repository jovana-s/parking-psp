using Bank.Api.Infrastructure.Persistence;
using Bank.Domain;
using Microsoft.EntityFrameworkCore;

namespace Bank.Api.Features.Payments;

/// <summary>What the customer sees on the payment page.</summary>
public enum PaymentPageState
{
    /// <summary>The customer can enter the card data.</summary>
    EnterCard,

    /// <summary>The customer can scan the QR code with the bank's mobile app.</summary>
    ScanQrCode,

    /// <summary>The only attempt is used and the outcome is not known yet.</summary>
    InProgress,

    Paid,
    Declined,
    Expired,
}

/// <param name="Rate">Null when the payment is already in RSD.</param>
public sealed record QrCodeView(string IpsText, decimal AmountRsd, decimal? Rate);

/// <param name="QrCode">Null for a card payment.</param>
/// <param name="ReturnUrl">Where the customer goes back to the PSP: the address the PSP registered, with the payment ID.</param>
public sealed record PaymentPageView(
    string MerchantName, decimal Amount, string Currency, DateTime ExpiresAt, PaymentPageState State, QrCodeView? QrCode, string ReturnUrl);

/// <summary>
/// Reads the payment behind a payment page address. The payment ID in the address is the only key: it is random
/// (128 bits), so the page of another payment cannot be found by guessing.
/// </summary>
public sealed class GetPaymentPageHandler(BankDbContext db, TimeProvider clock)
{
    public async Task<PaymentPageView?> Handle(string paymentId, CancellationToken ct)
    {
        var page = await db.PaymentRequests
            .AsNoTracking()
            .Where(p => p.PaymentId == paymentId)
            .Select(p => new
            {
                Payment = p,
                Merchant = db.Merchants.Where(m => m.Id == p.MerchantRef)
                    .Select(m => new { m.Name, PspReturnUrl = m.PspClient.ReturnUrl })
                    .Single(),
                QrCode = db.QrPayments.Where(q => q.PaymentRequestId == p.Id)
                    .Select(q => new QrCodeView(q.IpsText, q.AmountRsd,
                        db.ExchangeRates.Where(r => r.Id == q.ExchangeRateId).Select(r => (decimal?)r.Rate).SingleOrDefault()))
                    .SingleOrDefault(),
            })
            .SingleOrDefaultAsync(ct);

        if (page is null)
        {
            return null;
        }

        var payment = page.Payment;
        var state = payment.Status switch
        {
            PaymentRequestStatus.Created when clock.GetUtcNow().UtcDateTime < payment.ExpiresAt =>
                payment.PayMethod == PayMethod.Qr ? PaymentPageState.ScanQrCode : PaymentPageState.EnterCard,
            PaymentRequestStatus.InProgress => PaymentPageState.InProgress,
            PaymentRequestStatus.Completed => PaymentPageState.Paid,
            PaymentRequestStatus.Failed => PaymentPageState.Declined,
            _ => PaymentPageState.Expired,
        };

        // The outcome is not in the address: the PSP learns it only from the signed callback.
        var pspReturnUrl = page.Merchant.PspReturnUrl;
        var returnUrl = $"{pspReturnUrl}{(pspReturnUrl.Contains('?') ? '&' : '?')}paymentId={Uri.EscapeDataString(paymentId)}";

        return new PaymentPageView(page.Merchant.Name, payment.Amount, payment.Currency, payment.ExpiresAt, state, page.QrCode, returnUrl);
    }
}
