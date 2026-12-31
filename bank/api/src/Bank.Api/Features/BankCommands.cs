using System.Globalization;
using System.Text.Json;
using Bank.Api.Common;
using Bank.Api.Features.Accounts;
using Bank.Api.Features.Cards;
using Bank.Api.Features.Customers;
using Bank.Api.Features.Registration;
using Bank.Api.Infrastructure.Audit;
using Bank.Api.Infrastructure.Persistence;
using Bank.Domain;

namespace Bank.Api.Features;

/// <summary>
/// Commands of the bank operator, until the bank administration exists. Runs instead of the web server:
/// <code>
/// dotnet run --project src/Bank.Api -- register-psp --psp-id PSP-001 --name "Online PSP" --callback-url ... --return-url ... [--json]
/// dotnet run --project src/Bank.Api -- issue-psp-key --psp-id PSP-001 [--json]
/// dotnet run --project src/Bank.Api -- register-merchant --merchant-id BANK-MERCH-001 --name "Online parking" --psp-id PSP-001 --currency RSD [--json]
/// dotnet run --project src/Bank.Api -- open-account --currency RSD --balance 10000 [--json]
/// dotnet run --project src/Bank.Api -- issue-card --account-number ... --holder-name "Ana Anic" --brand VISA --expiry 12/29 [--json]
/// dotnet run --project src/Bank.Api -- register-customer --username ana --full-name "Ana Anic" --password ... --account-number ... [--json]
/// dotnet run --project src/Bank.Api -- issue-cards --count 50 --balance 10000 --currency RSD --holder-name "Load Test Driver" --brand VISA --expiry 12/29 --json
/// dotnet run --project src/Bank.Api -- verify-audit-log [--json]
/// </code>
/// Secrets, card numbers and CVVs are printed once and never again. Every command is recorded in the audit log.
/// </summary>
public static class BankCommands
{
    private const string RegisterPsp = "register-psp";
    private const string IssueKey = "issue-psp-key";
    private const string RegisterMerchant = "register-merchant";
    private const string OpenAccount = "open-account";
    private const string IssueCard = "issue-card";
    private const string RegisterCustomer = "register-customer";
    private const string IssueCards = "issue-cards";
    private const string VerifyAuditLog = "verify-audit-log";

    private static readonly Dictionary<string, string[]> RequiredOptions = new()
    {
        [RegisterPsp] = ["psp-id", "name", "callback-url", "return-url"],
        [IssueKey] = ["psp-id"],
        [RegisterMerchant] = ["merchant-id", "name", "psp-id", "currency"],
        [OpenAccount] = ["currency", "balance"],
        [IssueCard] = ["account-number", "holder-name", "brand", "expiry"],
        [RegisterCustomer] = ["username", "full-name", "password", "account-number"],
        [IssueCards] = ["count", "currency", "balance", "holder-name", "brand", "expiry"],
        [VerifyAuditLog] = [],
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
                var result = await Audited(scope, AuditAction.PspRegistered, $"psp:{command.PspId}", (RegisterPspHandler h) => h.Handle(command, ct), ct);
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
                var command = new IssuePspKeyCommand(options["psp-id"]);
                var result = await Audited(scope, AuditAction.PspKeyIssued, $"psp:{command.PspId}", (IssuePspKeyHandler h) => h.Handle(command, ct), ct);
                return Print(result, json, issued => [("key id", issued.KeyId), ("key secret", issued.Secret)]);
            }

            case RegisterMerchant:
            {
                var command = new RegisterMerchantCommand(options["merchant-id"], options["name"], options["psp-id"], options["currency"]);
                var result = await Audited(scope, AuditAction.MerchantRegistered, $"merchant:{command.MerchantId}", (RegisterMerchantHandler h) => h.Handle(command, ct), ct);
                return Print(result, json, registered =>
                    [
                        ("merchant id", registered.MerchantId),
                        ("account number", registered.AccountNumber),
                    ]);
            }

            case OpenAccount:
            {
                if (!TryParseBalance(options, out var balance))
                {
                    return Usage("--balance is written as a number, e.g. 10000.00.");
                }

                var result = await Open(scope, new OpenAccountCommand(options["currency"], balance), ct);
                return Print(result, json, opened =>
                    [
                        ("account number", opened.AccountNumber),
                        ("balance", string.Create(CultureInfo.InvariantCulture, $"{opened.Balance:0.00} {opened.Currency}")),
                    ]);
            }

            case RegisterCustomer:
            {
                var command = new RegisterCustomerCommand(
                    options["username"], options["full-name"], options["password"], options["account-number"]);
                var result = await Audited(scope, AuditAction.CustomerRegistered, $"customer:{Customer.NormalizeUsername(command.Username)}",
                    (RegisterCustomerHandler h) => h.Handle(command, ct), ct);
                return Print(result, json, registered =>
                    [
                        ("username", registered.Username),
                        ("account number", registered.AccountNumber),
                    ]);
            }

            case IssueCards:
            {
                if (!TryParseBalance(options, out var balance) || !int.TryParse(options["count"], NumberStyles.None, CultureInfo.InvariantCulture, out var count))
                {
                    return Usage("--count is a whole number and --balance a number, e.g. 10000.00.");
                }

                return await IssueManyCards(services, count, balance, options, json, ct);
            }

            case VerifyAuditLog:
                return await VerifyLog(scope, json, ct);

            default:
            {
                var command = new IssueCardCommand(options["account-number"], options["holder-name"], options["brand"], options["expiry"]);
                var result = await Issue(scope, command, ct);
                return Print(result, json, CardFields);
            }
        }
    }

    /// <summary>
    /// Runs one command and records it, also when it is refused. Both are one database transaction, so nothing is done without a trace.
    /// </summary>
    /// <param name="target">What the command is about.</param>
    /// <param name="targetOf">The same, when it is known only afterwards (e.g. a new account number).</param>
    private static async Task<Result<T>> Audited<THandler, T>(
        IServiceScope scope, AuditAction action, string? target, Func<THandler, Task<Result<T>>> run, CancellationToken ct,
        Func<T, string>? targetOf = null) where THandler : notnull
    {
        var db = scope.ServiceProvider.GetRequiredService<BankDbContext>();
        await using var transaction = await db.Database.BeginTransactionAsync(ct);

        var result = await run(scope.ServiceProvider.GetRequiredService<THandler>());
        // Rows of a refused command must not be saved together with the audit log.
        db.ChangeTracker.Clear();
        if (result.IsSuccess && targetOf is not null)
        {
            target = targetOf(result.Value);
        }

        await scope.ServiceProvider.GetRequiredService<AuditLog>().Add(action, Operator, target, result.IsSuccess, result.Error?.Code, ct);
        await transaction.CommitAsync(ct);
        return result;
    }

    // Commands have no sign-in: whoever may start them already has access to the server, under this account.
    private static string Operator => $"console:{Environment.UserName}";

    private static Task<Result<OpenedAccount>> Open(IServiceScope scope, OpenAccountCommand command, CancellationToken ct) =>
        Audited(scope, AuditAction.AccountOpened, null, (OpenAccountHandler h) => h.Handle(command, ct), ct,
            opened => $"account:{opened.AccountNumber}");

    private static Task<Result<IssuedCard>> Issue(IServiceScope scope, IssueCardCommand command, CancellationToken ct) =>
        Audited(scope, AuditAction.CardIssued, $"account:{command.AccountNumber}", (IssueCardHandler h) => h.Handle(command, ct), ct,
            issued => $"card:****{issued.Pan[^4..]}");

    /// <summary>Ends with exit code 1 when the log was changed. The check is recorded too.</summary>
    private static async Task<int> VerifyLog(IServiceScope scope, bool json, CancellationToken ct)
    {
        var check = await scope.ServiceProvider.GetRequiredService<AuditLogVerifier>().Verify(ct);
        await scope.ServiceProvider.GetRequiredService<AuditLog>()
            .Add(AuditAction.AuditLogVerified, Operator, null, check.Problem is null, check.Problem, ct);

        if (json)
        {
            Console.WriteLine(JsonSerializer.Serialize(new { valid = check.Problem is null, entries = check.EntryCount, problem = check.Problem }));
        }
        else
        {
            Console.WriteLine(check.Problem is null
                ? $"The audit log is complete and unchanged ({check.EntryCount} entries)."
                : $"THE AUDIT LOG WAS CHANGED: {check.Problem}");
        }

        return check.Problem is null ? 0 : 1;
    }

    /// <summary>Test customers for the load tests: every one gets their own account and card. Stops at the first failure.</summary>
    private static async Task<int> IssueManyCards(
        IServiceProvider services, int count, decimal balance, Dictionary<string, string> options, bool json, CancellationToken ct)
    {
        for (var i = 0; i < count; i++)
        {
            // A new scope for every customer, so that the DbContext does not keep all of them in memory.
            using var scope = services.CreateScope();
            var opened = await Open(scope, new OpenAccountCommand(options["currency"], balance), ct);
            var issued = opened.IsSuccess
                ? await Issue(scope, new IssueCardCommand(opened.Value.AccountNumber, options["holder-name"], options["brand"], options["expiry"]), ct)
                : opened.Error!;

            var exitCode = Print(issued, json, CardFields);
            if (exitCode != 0)
            {
                return exitCode;
            }
        }

        return 0;
    }

    private static (string Name, string Value)[] CardFields(IssuedCard issued) =>
    [
        ("card number", issued.Pan),
        ("holder name", issued.HolderName),
        ("expiry", issued.Expiry),
        ("cvv", issued.Cvv),
    ];

    private static bool TryParseBalance(Dictionary<string, string> options, out decimal balance) =>
        decimal.TryParse(options["balance"], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out balance);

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

        Console.WriteLine("Done. Hand these values over now: secrets and card data are shown only once.");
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
