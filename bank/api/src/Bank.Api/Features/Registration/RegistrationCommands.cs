using System.Text.Json;
using Bank.Api.Common;

namespace Bank.Api.Features.Registration;

/// <summary>
/// Command line registration, until the bank administration exists. Runs instead of the web server:
/// <code>
/// dotnet run --project src/Bank.Api -- register-psp --psp-id PSP-001 --name "Online PSP" --callback-url ... --return-url ... [--json]
/// dotnet run --project src/Bank.Api -- issue-psp-key --psp-id PSP-001 [--json]
/// dotnet run --project src/Bank.Api -- register-merchant --merchant-id BANK-MERCH-001 --name "Online parking" --psp-id PSP-001 --currency RSD [--json]
/// </code>
/// The secrets are printed once and never again: the bank keeps them only encrypted.
/// </summary>
public static class RegistrationCommands
{
    private const string RegisterPsp = "register-psp";
    private const string IssueKey = "issue-psp-key";
    private const string RegisterMerchant = "register-merchant";

    private static readonly Dictionary<string, string[]> RequiredOptions = new()
    {
        [RegisterPsp] = ["psp-id", "name", "callback-url", "return-url"],
        [IssueKey] = ["psp-id"],
        [RegisterMerchant] = ["merchant-id", "name", "psp-id", "currency"],
    };

    public static bool IsCommand(string[] args) => args.Length > 0 && RequiredOptions.ContainsKey(args[0]);

    public static async Task<int> Run(IServiceProvider services, string[] args)
    {
        if (!TryParseOptions(args.Skip(1), out var options, out var json))
        {
            return Usage("Options are written as --name value, each once.");
        }

        if (RequiredOptions[args[0]].FirstOrDefault(name => !options.ContainsKey(name)) is { } missing)
        {
            return Usage($"Missing option --{missing}.");
        }

        using var scope = services.CreateScope();
        var ct = CancellationToken.None;

        switch (args[0])
        {
            case RegisterPsp:
            {
                var command = new RegisterPspCommand(options["psp-id"], options["name"], options["callback-url"], options["return-url"]);
                var result = await scope.ServiceProvider.GetRequiredService<RegisterPspHandler>().Handle(command, ct);
                return Print(result, json, registered =>
                    [
                        ("psp id", registered.PspId),
                        ("key id", registered.Key.KeyId),
                        ("key secret", registered.Key.Secret),
                        ("callback secret", registered.CallbackSecret),
                    ]);
            }

            case IssueKey:
            {
                var result = await scope.ServiceProvider.GetRequiredService<IssuePspKeyHandler>()
                    .Handle(new IssuePspKeyCommand(options["psp-id"]), ct);
                return Print(result, json, issued => [("key id", issued.KeyId), ("key secret", issued.Secret)]);
            }

            default:
            {
                var command = new RegisterMerchantCommand(options["merchant-id"], options["name"], options["psp-id"], options["currency"]);
                var result = await scope.ServiceProvider.GetRequiredService<RegisterMerchantHandler>().Handle(command, ct);
                return Print(result, json, registered =>
                    [
                        ("merchant id", registered.MerchantId),
                        ("account number", registered.AccountNumber),
                    ]);
            }
        }
    }

    private static int Print<T>(Result<T> result, bool json, Func<T, (string Name, string Value)[]> fields)
    {
        if (!result.IsSuccess)
        {
            Console.Error.WriteLine($"Failed: {result.Error!.Message} ({result.Error.Code})");
            return 1;
        }

        var values = fields(result.Value);
        if (json)
        {
            // For scripts that hand the values over to the other system's configuration without showing them.
            Console.WriteLine(JsonSerializer.Serialize(values.ToDictionary(v => v.Name.Replace(' ', '_'), v => v.Value)));
            return 0;
        }

        Console.WriteLine("Done. Hand these values over now: secrets are shown only once and cannot be read again.");
        foreach (var (name, value) in values)
        {
            Console.WriteLine($"  {name,-16} {value}");
        }

        return 0;
    }

    private static bool TryParseOptions(IEnumerable<string> args, out Dictionary<string, string> options, out bool json)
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
            if (name.Length == 0 || !e.MoveNext() || !options.TryAdd(name, e.Current))
            {
                return false;
            }
        }

        return true;
    }

    private static int Usage(string problem)
    {
        Console.Error.WriteLine(problem);
        foreach (var (command, options) in RequiredOptions)
        {
            Console.Error.WriteLine($"Usage: {command} {string.Join(' ', options.Select(o => $"--{o} VALUE"))} [--json]");
        }

        return 2;
    }
}
