using System.ComponentModel.DataAnnotations;

namespace Psp.BankIntegration;

/// <summary>
/// How the PSP reaches the bank. The bank issues the key ID and both secrets to the PSP; they are kept in user-secrets
/// or .env, never in the repository.
/// </summary>
public sealed class BankOptions : IValidatableObject
{
    public const string SectionName = "Bank";

    [Required]
    [Url]
    public string BaseUrl { get; set; } = string.Empty;

    [Required]
    [MaxLength(64)]
    public string KeyId { get; set; } = string.Empty;

    /// <summary>32 random bytes as Base64. Only signs requests; it is never sent.</summary>
    [Required]
    public string Secret { get; set; } = string.Empty;

    /// <summary>32 random bytes as Base64. The bank signs payment outcomes with it, and the PSP checks them.</summary>
    [Required]
    public string CallbackSecret { get; set; } = string.Empty;

    /// <summary>How long the customer waits for the bank before the page offers to try again.</summary>
    [Range(1, 60)]
    public int TimeoutSeconds { get; set; } = 10;

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        foreach (var (name, value) in new[] { (nameof(Secret), Secret), (nameof(CallbackSecret), CallbackSecret) })
        {
            var bytes = new byte[64];
            if (!Convert.TryFromBase64String(value, bytes, out var length) || length != 32)
            {
                yield return new ValidationResult($"Bank:{name} must be 32 bytes written as Base64.", [name]);
            }
        }
    }
}
