using System.ComponentModel.DataAnnotations;

namespace Parking.Api.Infrastructure.Psp;

/// <summary>
/// How the parking system reaches the PSP. The key ID and the secret are issued by the PSP when the parking system
/// is registered as a merchant; the secret is shown only once and kept in user-secrets or .env.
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

    /// <summary>How long to wait for the PSP before the driver is told to try again.</summary>
    [Range(1, 60)]
    public int TimeoutSeconds { get; set; } = 10;

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        var bytes = new byte[64];
        if (!Convert.TryFromBase64String(Secret, bytes, out var length) || length != 32)
        {
            yield return new ValidationResult("Psp:Secret must be 32 bytes written as Base64.", [nameof(Secret)]);
        }
    }
}
