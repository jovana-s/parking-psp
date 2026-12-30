using Bank.Api.Common;
using Bank.Api.Infrastructure.Persistence;
using Bank.Domain;
using Microsoft.EntityFrameworkCore;

namespace Bank.Api.Features.Mobile;

/// <param name="QrText">The text read from the QR code.</param>
public sealed record ScanQrCodeQuery(string? QrText);

/// <summary>What the customer sees before confirming.</summary>
/// <param name="AccountNumber">The signed-in customer's account, which will be charged.</param>
/// <param name="AvailableRsd">How much can be spent from it.</param>
public sealed record ScannedPayment(string MerchantName, decimal AmountRsd, DateTime ExpiresAt, string AccountNumber, decimal AvailableRsd);

/// <summary>Reads a scanned QR code. Changes nothing, so a customer who gives up can scan the same code again.</summary>
public sealed class ScanQrCodeHandler(BankDbContext db, TimeProvider clock)
{
    public async Task<Result<ScannedPayment>> Handle(Guid customerId, ScanQrCodeQuery query, CancellationToken ct)
    {
        var scanned = await db.FindPayment(query.QrText, ct);
        if (!scanned.IsSuccess)
        {
            return scanned.Error!;
        }

        var qr = scanned.Value;
        var (payment, merchantName) = await db.PaymentRequests.AsNoTracking()
            .Where(p => p.Id == qr.PaymentRequestId)
            .Select(p => new ValueTuple<PaymentRequest, string>(p, db.Merchants.Where(m => m.Id == p.MerchantRef).Select(m => m.Name).Single()))
            .SingleAsync(ct);
        if (!payment.CanBePaid(clock.GetUtcNow().UtcDateTime))
        {
            return payment.Status is PaymentRequestStatus.Created or PaymentRequestStatus.Expired
                ? ScannedQrCode.Expired
                : ScannedQrCode.AlreadyFinished;
        }

        var account = await db.Accounts.AsNoTracking().SingleAsync(a => a.CustomerId == customerId, ct);
        return new ScannedPayment(merchantName, qr.AmountRsd, payment.ExpiresAt, account.AccountNumber, account.Balance - account.Reserved);
    }
}
