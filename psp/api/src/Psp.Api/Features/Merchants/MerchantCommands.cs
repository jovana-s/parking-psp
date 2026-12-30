using System.Text.Json;
using Psp.Api.Common;

namespace Psp.Api.Features.Merchants;

/// <summary>
/// Command line onboarding, until the PSP administration exists. Runs instead of the web server:
/// <code>
/// dotnet run --project src/Psp.Api -- register-merchant --merchant-id PARKING-001 --name "Online parking"
///     --success-url ... --failed-url ... --error-url ... --webhook-url ...
///     --payment-method CARD:bankMerchantId=BANK-MERCH-001 [--json]
/// dotnet run --project src/Psp.Api -- add-payment-method --merchant-id PARKING-001
///     --payment-method QR_IPS:bankMerchantId=BANK-MERCH-001 [--json]
/// dotnet run --project src/Psp.Api -- issue-api-key --merchant-id PARKING-001 [--json]
/// </code>
/// The secrets are printed once and never again: the PSP keeps them only encrypted.
/// </summary>
public static class MerchantCommands
{
    private const string Register = "register-merchant";
    private const string AddMethod = "add-payment-method";
    private const string IssueKey = "issue-api-key";

    public static bool IsCommand(string[] args) => args.Length > 0 && args[0] is Register or AddMethod or IssueKey;

    public static async Task<int> Run(IServiceProvider services, string[] args)
    {
        if (!TryParseOptions(args.Skip(1), out var options, out var json))
        {
            return Usage("Options are written as --name value.");
        }

        using var scope = services.CreateScope();
        var ct = CancellationToken.None;

        switch (args[0])
        {
            case Register:
            {
                if (!TryGetRequired(options, out var missing,
                        "merchant-id", "name", "success-url", "failed-url", "error-url", "webhook-url", "payment-method"))
                {
                    return Usage($"Missing option --{missing}.");
                }

                if (!TryParsePaymentMethods(options["payment-method"], out var methods))
                {
                    return Usage("--payment-method is written as CODE or CODE:setting=value,setting=value.");
                }

                var command = new RegisterMerchantCommand(
                    options["merchant-id"][0], options["name"][0], options["success-url"][0], options["failed-url"][0],
                    options["error-url"][0], options["webhook-url"][0], methods);
                var result = await scope.ServiceProvider.GetRequiredService<RegisterMerchantHandler>().Handle(command, ct);
                return Print(result, json, registered =>
                    [
                        ("merchant id", registered.MerchantId),
                        ("api key id", registered.ApiKey.KeyId),
                        ("api key secret", registered.ApiKey.Secret),
                        ("webhook secret", registered.WebhookSecret),
                    ]);
            }

            case AddMethod:
            {
                if (!TryGetRequired(options, out var missing, "merchant-id", "payment-method"))
                {
                    return Usage($"Missing option --{missing}.");
                }

                if (!TryParsePaymentMethods(options["payment-method"], out var methods) || methods.Count != 1)
                {
                    return Usage("--payment-method is written once, as CODE or CODE:setting=value,setting=value.");
                }

                var result = await scope.ServiceProvider.GetRequiredService<AddPaymentMethodHandler>()
                    .Handle(new AddPaymentMethodCommand(options["merchant-id"][0], methods[0]), ct);
                return Print(result, json, code => [("payment method", code)], hasSecrets: false);
            }

            default:
            {
                if (!TryGetRequired(options, out var missing, "merchant-id"))
                {
                    return Usage($"Missing option --{missing}.");
                }

                var result = await scope.ServiceProvider.GetRequiredService<IssueApiKeyHandler>()
                    .Handle(new IssueApiKeyCommand(options["merchant-id"][0]), ct);
                return Print(result, json, issued => [("api key id", issued.KeyId), ("api key secret", issued.Secret)]);
            }
        }
    }

    private static int Print<T>(Result<T> result, bool json, Func<T, (string Name, string Value)[]> fields, bool hasSecrets = true)
    {
        if (!result.IsSuccess)
        {
            Console.Error.WriteLine($"Failed: {result.Error!.Message} ({result.Error.Code})");
            return 1;
        }

        var values = fields(result.Value);
        if (json)
        {
            // For scripts that hand the values over to the merchant's configuration without showing them.
            Console.WriteLine(JsonSerializer.Serialize(values.ToDictionary(v => v.Name.Replace(' ', '_'), v => v.Value)));
            return 0;
        }

        Console.WriteLine(hasSecrets
            ? "Done. Give these values to the merchant now: the secrets are shown only once and cannot be read again."
            : "Done.");
        foreach (var (name, value) in values)
        {
            Console.WriteLine($"  {name,-16} {value}");
        }

        return 0;
    }

    private static bool TryParseOptions(IEnumerable<string> args, out Dictionary<string, List<string>> options, out bool json)
    {
        options = [];
        json = false;
        using var e = args.GetEnumerator();
        while (e.MoveNext())
        {
            if (e.Current == "--json")
            {
                json = true;
                continue;
            }

            if (!e.Current.StartsWith("--", StringComparison.Ordinal))
            {
                return false;
            }

            var name = e.Current[2..];
            if (name.Length == 0 || !e.MoveNext())
            {
                return false;
            }

            // An option can be repeated (e.g. --payment-method for each method).
            if (!options.TryGetValue(name, out var list))
            {
                options[name] = list = [];
            }

            list.Add(e.Current);
        }

        return true;
    }

    private static bool TryGetRequired(Dictionary<string, List<string>> options, out string missing, params string[] names)
    {
        missing = names.FirstOrDefault(n => !options.ContainsKey(n)) ?? string.Empty;
        return missing.Length == 0;
    }

    // CARD:bankMerchantId=BANK-MERCH-001 becomes ("CARD", {"bankMerchantId":"BANK-MERCH-001"}); CARD alone has empty settings.
    private static bool TryParsePaymentMethods(List<string> values, out List<PaymentMethodSubscription> methods)
    {
        methods = [];
        foreach (var value in values)
        {
            var parts = value.Split(':', 2);
            var settings = new Dictionary<string, string>();
            if (parts.Length == 2)
            {
                foreach (var pair in parts[1].Split(',', StringSplitOptions.RemoveEmptyEntries))
                {
                    var keyValue = pair.Split('=', 2);
                    if (keyValue.Length != 2 || keyValue[0].Length == 0)
                    {
                        return false;
                    }

                    settings[keyValue[0]] = keyValue[1];
                }
            }

            methods.Add(new PaymentMethodSubscription(parts[0], JsonSerializer.Serialize(settings)));
        }

        return methods.Count > 0;
    }

    private static int Usage(string problem)
    {
        Console.Error.WriteLine(problem);
        Console.Error.WriteLine($"Usage: {Register} --merchant-id ID --name NAME --success-url URL --failed-url URL --error-url URL "
            + "--webhook-url URL --payment-method CODE[:setting=value,...] (repeatable) [--json]");
        Console.Error.WriteLine($"       {AddMethod} --merchant-id ID --payment-method CODE[:setting=value,...] [--json]");
        Console.Error.WriteLine($"       {IssueKey} --merchant-id ID [--json]");
        return 2;
    }
}
