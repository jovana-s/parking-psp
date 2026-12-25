using System.ComponentModel.DataAnnotations;

namespace Parking.Api.Infrastructure.Psp;

/// <summary>
/// How the parking system reaches the PSP. The key ID and both secrets are issued by the PSP when the parking system
/// is registered as a merchant; the secrets are shown only once and kept in user-secrets or .env.
/// </summary>
public sealed class PspOptions : IValidatableObject
{
    public const string SectionName = "Psp";

    [Required]
    [Url]
    public string BaseUrl { get; set; } = string.Empty;

    [Required]
    [MaxLength(64)]
    public string KeyId { get; set; } = string.Empty;

    /// <summary>32 random bytes as Base64. Only signs requests; it is never sent.</summary>
    [Required]
    public string Secret { get; set; } = string.Empty;

    /// <summary>32 random bytes as Base64. The PSP signs webhooks with it, and the parking system checks them.</summary>
    [Required]
    public string WebhookSecret { get; set; } = string.Empty;

    /// <summary>How long to wait for the PSP before the driver is told to try again.</summary>
    [Range(1, 60)]
    public int TimeoutSeconds { get; set; } = 10;

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        foreach (var (name, value) in new[] { (nameof(Secret), Secret), (nameof(WebhookSecret), WebhookSecret) })
        {
            var bytes = new byte[64];
            if (!Convert.TryFromBase64String(value, bytes, out var length) || length != 32)
            {
                yield return new ValidationResult($"Psp:{name} must be 32 bytes written as Base64.", [name]);
            }
        }
    }
}
