using Bank.Api.Common;

namespace Bank.Api.Features.Registration;

/// <summary>Input checks shared by the registration handlers.</summary>
internal static class RegistrationRules
{
    private const int MaxNameLength = 200;
    private const int MaxUrlLength = 500;

    // 3 to 32 capital letters, digits and hyphens, starting with a letter or a digit (e.g. PSP-001).
    public static bool IsValidId(string? id) =>
        id is { Length: >= 3 and <= 32 }
        && id[0] != '-'
        && id.All(c => char.IsAsciiLetterUpper(c) || char.IsAsciiDigit(c) || c == '-');

    public static Error? CheckName(string? name) =>
        string.IsNullOrWhiteSpace(name) || name.Trim().Length > MaxNameLength
            ? new Error(ErrorType.Validation, "invalid_name", $"The name must have 1 to {MaxNameLength} characters.")
            : null;

    public static Error? CheckUrl(string? url) =>
        url is { Length: <= MaxUrlLength } && Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme is ("https" or "http")
            ? null
            : new Error(ErrorType.Validation, "invalid_url", $"'{url}' is not an absolute http or https address.");
}
