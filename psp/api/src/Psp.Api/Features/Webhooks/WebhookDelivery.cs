using System.Data;
using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Psp.Api.Infrastructure.Persistence;
using Psp.Api.Infrastructure.Security;
using Psp.Domain;
using Psp.Plugins.Abstractions;

namespace Psp.Api.Features.Webhooks;

/// <summary>
/// Sends one merchant its waiting messages, signed as defined in the contract. Every message is delivered at least once:
/// if the PSP stops after the merchant's answer but before saving it, the message is sent again with the same event ID.
/// </summary>
public sealed class WebhookDelivery(
    HttpClient http,
    PspDbContext db,
    SecretProtector protector,
    IOptions<WebhookOptions> options,
    TimeProvider clock,
    ILogger<WebhookDelivery> logger)
{
    /// <summary>Also the most messages one instance sends to one merchant at the same time.</summary>
    private const int BatchSize = 10;

    /// <returns>How many messages were due. Zero means that there is nothing more to send now.</returns>
    public async Task<int> SendDue(Guid clientId, CancellationToken ct)
    {
        // Three separate steps, so that no database lock waits for the merchant: claim, send, save the results.
        var messages = await Claim(clientId, ct);
        if (messages.Count == 0)
        {
            return 0;
        }

        var merchant = await db.Clients.AsNoTracking().SingleAsync(c => c.Id == clientId, ct);
        var secret = Convert.FromBase64String(
            protector.Unprotect(merchant.WebhookSecretEncrypted, SecretPurposes.WebhookSecret(merchant.Id)));

        var answers = await Task.WhenAll(messages.Select(m => TrySend(merchant, secret, m.Payload, ct)));

        var now = clock.GetUtcNow().UtcDateTime;
        foreach (var (message, answer) in messages.Zip(answers))
        {
            if (answer.IsConfirmed)
            {
                message.MarkDelivered(now);
                logger.LogInformation("Webhook {EventId} was delivered to {MerchantId} (attempt {Attempt})",
                    message.Id, merchant.MerchantId, message.Attempts);
                continue;
            }

            message.MarkAttemptFailed(now);
            logger.Log(message.Status == WebhookStatus.Failed ? LogLevel.Error : LogLevel.Warning,
                "Webhook {EventId} to {MerchantId} failed (attempt {Attempt}, {Answer}): {Status}, next attempt {NextAttemptAt:O}",
                message.Id, merchant.MerchantId, message.Attempts, answer.Description, message.Status, message.NextAttemptAt);
        }

        await db.SaveChangesAsync(ct);
        return messages.Count;
    }

    /// <summary>
    /// Takes the messages that are due, so that no other PSP instance sends them at the same time. SKIP LOCKED: rows that
    /// another instance is just taking are skipped instead of waited for.
    /// </summary>
    private async Task<List<WebhookMessage>> Claim(Guid clientId, CancellationToken ct)
    {
        // READ COMMITTED locks only the rows it returns, not the gaps between them, so new messages can be added meanwhile.
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        var now = clock.GetUtcNow().UtcDateTime;
        var messages = await db.WebhookMessages
            .FromSql($"""
                SELECT * FROM webhook_outbox
                WHERE client_id = {clientId} AND status = 'PENDING' AND next_attempt_at <= {now}
                ORDER BY next_attempt_at
                LIMIT {BatchSize}
                FOR UPDATE SKIP LOCKED
                """)
            .ToListAsync(ct);

        messages.ForEach(m => m.Claim(now));
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return messages;
    }

    private async Task<(bool IsConfirmed, string Description)> TrySend(Client merchant, byte[] secret, string payload, CancellationToken ct)
    {
        var address = Address(merchant.WebhookUrl);
        var body = Encoding.UTF8.GetBytes(payload);
        // Signed again in every attempt, because the merchant refuses an old signature time.
        var timestamp = clock.GetUtcNow().ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);

        using var message = new HttpRequestMessage(HttpMethod.Post, address) { Content = new ByteArrayContent(body) };
        message.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        message.Headers.Add(RequestSignature.KeyIdHeader, merchant.MerchantId);
        message.Headers.Add(RequestSignature.TimestampHeader, timestamp);
        message.Headers.Add(RequestSignature.SignatureHeader, RequestSignature.Compute(
            secret, RequestSignature.CanonicalString("POST", address.PathAndQuery, timestamp, body)));

        try
        {
            using var response = await http.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, ct);
            return (response.IsSuccessStatusCode, $"HTTP {(int)response.StatusCode}");
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            return (false, "no answer");
        }
    }

    private Uri Address(string webhookUrl)
    {
        var address = new UriBuilder(webhookUrl);
        if (address.Host == "localhost" && !string.IsNullOrEmpty(options.Value.LocalhostAlias))
        {
            address.Host = options.Value.LocalhostAlias;
        }

        return address.Uri;
    }
}
