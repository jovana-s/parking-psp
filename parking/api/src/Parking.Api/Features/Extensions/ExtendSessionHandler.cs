using System.Data;
using Microsoft.EntityFrameworkCore;
using Parking.Api.Common;
using Parking.Api.Features.Payments;
using Parking.Api.Infrastructure.Persistence;
using Parking.Domain;

namespace Parking.Api.Features.Extensions;

/// <param name="ExpectedAmount">The price the driver saw. Only compared with the server's price, never charged.</param>
public sealed record ExtendSessionCommand(int Minutes, decimal ExpectedAmount);

/// <summary>
/// Buys more time for an active session: saves a PENDING extension with its own order and asks the PSP for a payment link.
/// The session itself does not change until the payment is confirmed.
/// </summary>
public sealed class ExtendSessionHandler(
    ParkingDbContext db, PaymentStarter payments, TimeProvider clock, ILogger<ExtendSessionHandler> logger)
{
    public async Task<Result<PaymentLinkResponse>> Handle(
        Guid userId, Guid sessionId, string? idempotencyKey, ExtendSessionCommand command, CancellationToken ct)
    {
        if (PaymentStarter.CheckKey(idempotencyKey) is { } keyError)
        {
            return keyError;
        }

        if (await payments.Repeat(idempotencyKey!, userId, sessionId, ct) is { } existing)
        {
            return existing;
        }

        var created = await CreateExtension(userId, sessionId, idempotencyKey!, command, ct);
        if (created.Error is { } error)
        {
            // The same request may have arrived twice at the same moment (a double click), and the other one was saved first.
            db.ChangeTracker.Clear();
            return await payments.Repeat(idempotencyKey!, userId, sessionId, ct) ?? error;
        }

        return await payments.RequestLink(created.Value, ct);
    }

    /// <summary>
    /// Special case 6: the session is locked while the extension is checked and saved. Of two parallel requests the second one
    /// waits, and then sees the extension of the first one. The unique index on pending_session_key is the last protection.
    /// </summary>
    private async Task<Result<ParkingOrder>> CreateExtension(
        Guid userId, Guid sessionId, string idempotencyKey, ExtendSessionCommand command, CancellationToken ct)
    {
        // READ COMMITTED: after the wait, the extension saved by the other request must be visible.
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);

        // Another driver's session looks the same as one that does not exist.
        var session = await db.ParkingSessions
            .FromSql($"SELECT * FROM parking_sessions WHERE id = {sessionId} AND user_id = {userId} FOR UPDATE")
            .SingleOrDefaultAsync(ct);
        if (session is null)
        {
            return new Error(ErrorType.NotFound, "session_not_found", "The parking session does not exist.");
        }

        await db.Entry(session).Collection(s => s.Extensions).LoadAsync(ct);
        var zone = await db.Zones
            .AsNoTracking()
            .Include(z => z.Rule)
            .Include(z => z.Tariffs)
            .SingleAsync(z => z.Id == session.ZoneId, ct);

        var now = clock.GetUtcNow().UtcDateTime;
        var options = ExtensionCalculator.Calculate(session, zone, now);
        if (options.Error is { } extensionError)
        {
            return extensionError.ToError(zone.Rule!);
        }

        var quote = options.Quotes.SingleOrDefault(q => q.Minutes == command.Minutes);
        if (quote is null)
        {
            return new Error(ErrorType.Validation, "duration_not_allowed",
                $"Choose one of these durations in minutes: {string.Join(", ", options.Quotes.Select(q => q.Minutes))}.");
        }

        if (quote.Amount != command.ExpectedAmount)
        {
            return new Error(ErrorType.Conflict, "price_changed",
                $"The price is now {quote.Amount:0.00} {quote.Currency}. Confirm the new price.");
        }

        var order = ParkingOrder.Create(OrderType.Extension, session, zone, quote, idempotencyKey, now);
        var extension = new SessionExtension
        {
            Id = Guid.CreateVersion7(now),
            SessionId = session.Id,
            Order = order,
            AddedMinutes = quote.Minutes,
            EndsAtBefore = session.EndsAt!.Value,
            Status = ExtensionStatus.Pending,
            InitiatedAt = now,
        };
        db.SessionExtensions.Add(extension);
        db.RecordCreation(session.Id, HistoryEntityType.Extension, extension.Id, extension.Status, now);
        db.RecordCreation(session.Id, HistoryEntityType.Order, order.Id, order.Status, now);

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException exception) when (exception.IsDuplicateKey("IX_parking_orders_idempotency_key"))
        {
            // The key was used at the same moment for another session, which this session's lock does not stop.
            return new Error(ErrorType.Conflict, "idempotency_key_reused", "This Idempotency-Key was already used for another request.");
        }

        await transaction.CommitAsync(ct);
        logger.LogInformation("Order {MerchantOrderId} created to extend session {SessionId} by {Minutes} minutes",
            order.MerchantOrderId, session.Id, quote.Minutes);
        return order;
    }
}
