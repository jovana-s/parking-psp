using Microsoft.EntityFrameworkCore;
using MySqlConnector;

namespace Psp.BankIntegration;

/// <summary>Creates and finds the bank requests of transactions.</summary>
public sealed class BankRequestStore(BankDbContext db, TimeProvider clock)
{
    private const int MaxStan = 999_999;

    /// <summary>
    /// Returns the transaction's request, or creates it. However many times it is called, also at the same moment,
    /// the transaction keeps one STAN and timestamp, so the bank always sees the same payment.
    /// </summary>
    public async Task<BankRequest> GetOrCreate(Guid transactionId, string bankMerchantId, CancellationToken ct)
    {
        if (await Find(transactionId, ct) is { } existing)
        {
            return existing;
        }

        var request = new BankRequest
        {
            TransactionId = transactionId,
            BankMerchantId = bankMerchantId,
            Stan = ToStan(await NextNumber(ct)),
            PspTimestamp = Now(),
        };
        db.BankRequests.Add(request);

        try
        {
            await db.SaveChangesAsync(ct);
            return request;
        }
        catch (DbUpdateException exception)
            when (exception.InnerException is MySqlException { ErrorCode: MySqlErrorCode.DuplicateKeyEntry })
        {
            // A parallel request (a double click) saved it first. Its STAN is used and this one is skipped.
            db.ChangeTracker.Clear();
            return await Find(transactionId, ct) ?? throw new InvalidOperationException(
                "The bank request that caused the duplicate key was not found.", exception);
        }
    }

    /// <summary>Finds a request by the key the bank knows the payment by.</summary>
    public Task<BankRequest?> Find(string bankMerchantId, string stan, DateTime pspTimestamp, CancellationToken ct) =>
        db.BankRequests.AsNoTracking()
            .SingleOrDefaultAsync(r => r.BankMerchantId == bankMerchantId && r.Stan == stan && r.PspTimestamp == pspTimestamp, ct);

    /// <summary>Finds a request by the bank's ID of the payment.</summary>
    public Task<BankRequest?> FindByPaymentId(string paymentId, CancellationToken ct) =>
        db.BankRequests.AsNoTracking().SingleOrDefaultAsync(r => r.PaymentId == paymentId, ct);

    public async Task SaveAnswer(BankRequest request, string paymentId, Uri paymentUrl, CancellationToken ct)
    {
        // Parallel requests get the same payment from the bank, so it does not matter which one is saved last.
        request.PaymentId = paymentId;
        request.PaymentUrl = paymentUrl.AbsoluteUri;
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Six digits, from 000001 to 999999 and then from the beginning.</summary>
    public static string ToStan(long number) => ((number - 1) % MaxStan + 1).ToString("D6");

    private Task<BankRequest?> Find(Guid transactionId, CancellationToken ct) =>
        db.BankRequests.SingleOrDefaultAsync(r => r.TransactionId == transactionId, ct);

    // Every request adds its own row and MySQL gives it the next number, so two requests, also from two instances, never get
    // the same one. There is no shared row to wait for: with one, hundreds of payments at the same time stood in a queue.
    // A number of a failed request is skipped, which is fine: a STAN must be unique, not without gaps.
    private async Task<long> NextNumber(CancellationToken ct)
    {
        await db.Database.OpenConnectionAsync(ct);
        try
        {
            await db.Database.ExecuteSqlAsync($"INSERT INTO stan_numbers () VALUES ()", ct);
            return await db.Database.SqlQuery<long>($"SELECT CAST(LAST_INSERT_ID() AS SIGNED) AS Value").SingleAsync(ct);
        }
        finally
        {
            await db.Database.CloseConnectionAsync();
        }
    }

    private DateTime Now()
    {
        var utc = clock.GetUtcNow().UtcDateTime;
        return new DateTime(utc.Ticks - utc.Ticks % TimeSpan.TicksPerMillisecond, DateTimeKind.Utc);
    }
}
