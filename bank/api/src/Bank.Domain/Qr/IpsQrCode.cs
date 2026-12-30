using System.Globalization;
using System.Text.RegularExpressions;

namespace Bank.Domain;

/// <summary>
/// Content of an NBS IPS QR code: what the customer's bank needs to make the payment. It is a text of TAG:value pairs separated
/// by "|". The rules are the recommendations of the National Bank of Serbia (https://ips.nbs.rs/PDF/pdfPreporukeValidacijaEng.pdf).
/// </summary>
/// <param name="PayeeAccount">Tag R: 18 digits without dashes.</param>
/// <param name="PayeeName">Tag N.</param>
/// <param name="AmountRsd">Tag I. IPS payments are always in RSD.</param>
/// <param name="PaymentCode">Tag SF.</param>
/// <param name="Reference">Tag RO, optional in the recommendations: the payee's number of the payment (<see cref="PaymentReference"/>).</param>
public sealed partial record IpsQrCode(string PayeeAccount, string PayeeName, decimal AmountRsd, string PaymentCode, string? Reference)
{
    /// <summary>Payment code for goods and services paid without cash.</summary>
    public const string GoodsAndServices = "221";

    private const int MaxNameLength = 70;
    private const int MaxNameLines = 3;
    private const int MaxPurposeLength = 35;
    private const string SpecialCharacters = "!\"#$%&'()*+,-./:;<=>?@[]^_`{}~‘’“”„";

    /// <summary>Type PR (shown by the payee), version 01, UTF-8. The same at the start of every code.</summary>
    private static readonly string[] Header = ["K:PR", "V:01", "C:1"];

    private static readonly string[] KnownTags = ["R", "N", "I", "P", "SF", "S", "RO"];

    // "RSD", the whole part, a decimal comma and up to two decimals: RSD1025, or RSD1025,1 or RSD1025,12.
    [GeneratedRegex(@"^RSD(\d+),(\d{0,2})\z", RegexOptions.CultureInvariant)]
    private static partial Regex AmountPattern();

    /// <summary>Makes a valid code, or fails: an invalid one can never be shown to a customer.</summary>
    public static IpsQrCode Create(string payeeAccount, string payeeName, decimal amountRsd, string reference)
    {
        var code = new IpsQrCode(payeeAccount, ToTagName(payeeName), amountRsd, GoodsAndServices, reference);
        return TryParse(code.ToText(), out var parsed, out var error) && parsed == code
            ? code
            : throw new ArgumentException($"The payment cannot be written as an IPS QR code: {error}");
    }

    public string ToText()
    {
        var amount = AmountRsd.ToString("0.00", CultureInfo.InvariantCulture).Replace('.', ',');
        string[] tags = [.. Header, $"R:{PayeeAccount}", $"N:{PayeeName}", $"I:RSD{amount}", $"SF:{PaymentCode}"];

        // A tag without a value must be left out.
        return string.Join('|', Reference is null ? tags : [.. tags, $"RO:{Reference}"]);
    }

    /// <summary>Reads a scanned text. Nothing is corrected: a text that breaks a rule is not a valid code.</summary>
    /// <param name="error">What is wrong, for the log.</param>
    public static bool TryParse(string? text, out IpsQrCode? code, out string? error)
    {
        code = null;
        var parts = (text ?? string.Empty).Split('|');
        if (!parts.Take(Header.Length).SequenceEqual(Header))
        {
            error = "The text must start with K:PR|V:01|C:1.";
            return false;
        }

        var tags = new Dictionary<string, string>();
        foreach (var part in parts.Skip(Header.Length))
        {
            var colon = part.IndexOf(':');
            var tag = colon < 0 ? part : part[..colon];
            if (!KnownTags.Contains(tag) || colon == part.Length - 1 || colon < 0 || !tags.TryAdd(tag, part[(colon + 1)..]))
            {
                error = $"Tag '{tag}' is unknown, empty or repeated.";
                return false;
            }
        }

        var amount = AmountPattern().Match(tags.GetValueOrDefault("I", string.Empty));
        error =
            !AccountNumber.IsValid(tags.GetValueOrDefault("R")) ? "Tag R must be an account number of 18 digits with a correct control number."
            : !IsText(tags.GetValueOrDefault("N"), MaxNameLength, MaxNameLines) ? "Tag N must have at most 70 allowed characters in at most 3 lines."
            : !amount.Success || amount.Length is < 5 or > 18 ? "Tag I must be RSD and an amount with a decimal comma, 5 to 18 characters."
            : tags.GetValueOrDefault("SF") is not { Length: 3 } sf || sf[0] is not ('1' or '2') || !sf.All(char.IsAsciiDigit) ? "Tag SF must have 3 digits and start with 1 or 2."
            : tags.TryGetValue("P", out var payer) && !IsText(payer, MaxNameLength, MaxNameLines) ? "Tag P must have at most 70 allowed characters in at most 3 lines."
            : tags.TryGetValue("S", out var purpose) && !IsText(purpose, MaxPurposeLength, maxLines: 1) ? "Tag S must have at most 35 allowed characters in one line."
            : tags.TryGetValue("RO", out var reference) && !PaymentReference.IsValid(reference) ? "Tag RO must be a model and a correct reference number, at most 25 characters."
            : null;
        if (error is not null)
        {
            return false;
        }

        code = new IpsQrCode(tags["R"], tags["N"], decimal.Parse($"{amount.Groups[1].Value}.{amount.Groups[2].Value}0", CultureInfo.InvariantCulture),
            tags["SF"], tags.GetValueOrDefault("RO"));
        return true;
    }

    private static bool IsText(string? text, int maxLength, int maxLines) =>
        !string.IsNullOrWhiteSpace(text)
        && text.Length <= maxLength
        && text.Split('\n') is var lines
        && lines.Length <= maxLines
        && lines.All(line => line.TrimEnd('\r').All(IsAllowed));

    private static bool IsAllowed(char c) => char.IsLetterOrDigit(c) || c == ' ' || SpecialCharacters.Contains(c);

    /// <summary>A registered name may be longer or have a character that would break the code, such as "|".</summary>
    private static string ToTagName(string name)
    {
        var allowed = string.Concat(name.Select(c => IsAllowed(c) ? c : ' ')).Trim();
        return allowed.Length <= MaxNameLength ? allowed : allowed[..MaxNameLength].TrimEnd();
    }
}
