using System.Text.Json;
using Psp.Api.Common;
using Psp.Api.Infrastructure.Security;
using Psp.Domain;

namespace Psp.Api.Features.Merchants;

/// <param name="Code">The code of the payment method, e.g. "CARD".</param>
/// <param name="Config">The plug-in's settings for this merchant as a JSON object, e.g. {"bankMerchantId":"BANK-MERCH-001"}.</param>
public sealed record PaymentMethodSubscription(string Code, string Config);

/// <summary>Checks and creates subscriptions, for a new merchant and for one that adds a method later.</summary>
internal static class PaymentMethodSubscriptions
{
    private const int MaxConfigLength = 1000;

    public static Error? Check(PaymentMethodSubscription subscription) =>
        subscription.Config is not { Length: <= MaxConfigLength } || !IsJsonObject(subscription.Config)
            ? new Error(ErrorType.Validation, "invalid_payment_method_config",
                $"The settings of {subscription.Code} must be a JSON object of at most {MaxConfigLength} characters.")
            : null;

    public static ClientPaymentMethod Create(Guid clientId, Guid methodId, string config, SecretProtector protector, DateTime now) => new()
    {
        ClientId = clientId,
        PaymentMethodId = methodId,
        Active = true,
        ConfigEncrypted = protector.Protect(config, SecretPurposes.PaymentMethodConfig(clientId, methodId)),
        SubscribedAt = now,
    };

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
}
