using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Psp.Api.Common;
using Psp.Api.Infrastructure.Persistence;
using Psp.Api.Infrastructure.Security;
using Psp.Domain;

namespace Psp.Api.Features.Merchants;

/// <param name="Config">The plug-in's settings for this merchant as a JSON object, e.g. {"bankMerchantId":"BANK-MERCH-001"}.</param>
public sealed record PaymentMethodSubscription(string Code, string Config);

public sealed record RegisterMerchantCommand(
    string MerchantId,
    string Name,
    string SuccessUrl,
    string FailedUrl,
    string ErrorUrl,
    string WebhookUrl,
    IReadOnlyList<PaymentMethodSubscription> PaymentMethods);

/// <summary>Everything the merchant must receive. The secrets are shown only once.</summary>
public sealed record RegisteredMerchant(string MerchantId, IssuedApiKey ApiKey, string WebhookSecret);

/// <summary>
/// Onboards a merchant: the merchant, its first API key, its webhook secret and its payment method subscriptions,
/// all in one database transaction. Used by the command line now and by the PSP administration later.
/// </summary>
public sealed class RegisterMerchantHandler(PspDbContext db, SecretProtector protector, TimeProvider clock)
{
    private const int MaxUrlLength = 500;
    private const int MaxConfigLength = 1000;

    public async Task<Result<RegisteredMerchant>> Handle(RegisterMerchantCommand command, CancellationToken ct)
    {
        if (Validate(command) is { } invalid)
        {
            return invalid;
        }

        var codes = command.PaymentMethods.Select(m => m.Code).ToList();
        var methods = await db.PaymentMethods.Where(m => codes.Contains(m.Code) && m.Enabled).ToListAsync(ct);
        if (methods.Count != codes.Distinct().Count())
        {
            return new Error(ErrorType.Validation, "unknown_payment_method",
                $"Every payment method must be one of the enabled methods and appear once: {string.Join(", ", codes)}.");
        }

        var now = clock.GetUtcNow().UtcDateTime;
        var clientId = Guid.CreateVersion7(now);
        var webhookSecret = ApiKeys.NewSecret();
        var (key, issued) = ApiKeys.Create(clientId, command.MerchantId, protector, now);

        var client = new Client
        {
            Id = clientId,
            MerchantId = command.MerchantId,
            Name = command.Name.Trim(),
            Status = ClientStatus.Active,
            SuccessUrl = command.SuccessUrl,
            FailedUrl = command.FailedUrl,
            ErrorUrl = command.ErrorUrl,
            WebhookUrl = command.WebhookUrl,
            WebhookSecretEncrypted = protector.Protect(webhookSecret, SecretPurposes.WebhookSecret(clientId)),
            CreatedAt = now,
            ApiKeys = [key],
            PaymentMethods = methods.Select(method => new ClientPaymentMethod
            {
                ClientId = clientId,
                PaymentMethodId = method.Id,
                Active = true,
                ConfigEncrypted = protector.Protect(
                    command.PaymentMethods.Single(m => m.Code == method.Code).Config,
                    SecretPurposes.PaymentMethodConfig(clientId, method.Id)),
                SubscribedAt = now,
            }).ToList(),
        };
        db.Clients.Add(client);

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException exception) when (exception.IsDuplicateKey("IX_clients_merchant_id"))
        {
            return new Error(ErrorType.Conflict, "merchant_exists", $"Merchant {command.MerchantId} is already registered.");
        }

        return new RegisteredMerchant(client.MerchantId, issued, webhookSecret);
    }

    private static Error? Validate(RegisterMerchantCommand command)
    {
        if (!IsValidMerchantId(command.MerchantId))
        {
            return new Error(ErrorType.Validation, "invalid_merchant_id",
                "The merchant ID must have 3 to 32 capital letters, digits and hyphens, e.g. PARKING-001.");
        }

        if (string.IsNullOrWhiteSpace(command.Name) || command.Name.Trim().Length > 200)
        {
            return new Error(ErrorType.Validation, "invalid_name", "The name must have 1 to 200 characters.");
        }

        foreach (var url in new[] { command.SuccessUrl, command.FailedUrl, command.ErrorUrl, command.WebhookUrl })
        {
            if (url is not { Length: <= MaxUrlLength }
                || !Uri.TryCreate(url, UriKind.Absolute, out var uri)
                || uri.Scheme is not ("https" or "http"))
            {
                return new Error(ErrorType.Validation, "invalid_url", $"'{url}' is not an absolute http or https address.");
            }
        }

        // A merchant always has at least one active payment method.
        if (command.PaymentMethods is not { Count: > 0 })
        {
            return new Error(ErrorType.Validation, "no_payment_method", "Subscribe the merchant to at least one payment method.");
        }

        foreach (var method in command.PaymentMethods)
        {
            if (method.Config is not { Length: <= MaxConfigLength } || !IsJsonObject(method.Config))
            {
                return new Error(ErrorType.Validation, "invalid_payment_method_config",
                    $"The settings of {method.Code} must be a JSON object of at most {MaxConfigLength} characters.");
            }
        }

        return null;
    }

    private static bool IsJsonObject(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            return document.RootElement.ValueKind == JsonValueKind.Object;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    // 3 to 32 capital letters, digits and hyphens, starting with a letter or a digit (e.g. PARKING-001).
    private static bool IsValidMerchantId(string? merchantId) =>
        merchantId is { Length: >= 3 and <= 32 }
        && merchantId[0] != '-'
        && merchantId.All(c => char.IsAsciiLetterUpper(c) || char.IsAsciiDigit(c) || c == '-');
}
