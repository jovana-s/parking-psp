using Bank.Api.Common;
using Bank.Api.Infrastructure.Persistence;
using Bank.Domain;
using Microsoft.EntityFrameworkCore;

namespace Bank.Api.Features.Mobile;

/// <summary>Finds the payment of a scanned QR code. The same check is made when the code is scanned and again when it is paid.</summary>
internal static class ScannedQrCode
{
    public static readonly Error Expired = new(ErrorType.Rejected, "payment_expired", "The deadline for this payment has passed.");
    public static readonly Error AlreadyFinished = new(ErrorType.Conflict, "payment_finished", "This payment is already finished.");

    public static async Task<Result<QrPayment>> FindPayment(this BankDbContext db, string? qrText, CancellationToken ct)
    {
        if (!IpsQrCode.TryParse(qrText, out var code, out _))
        {
            return new Error(ErrorType.Validation, "invalid_qr_code", "This is not a valid IPS QR code.");
        }

        var payment = code!.Reference is null
            ? null
            : await db.QrPayments.AsNoTracking().SingleOrDefaultAsync(q => q.Reference == code.Reference, ct);
        if (payment is null)
        {
            return new Error(ErrorType.NotFound, "unknown_payment", "The bank does not know this payment.");
        }

        // The bank made the code, so the scanned text must be the same to the last character. With another account, name or amount
        // the customer would confirm one thing, and the bank would charge another.
        return qrText == payment.IpsText
            ? payment
            : new Error(ErrorType.Rejected, "qr_code_changed", "The QR code is not the one the bank made for this payment.");
    }
}
