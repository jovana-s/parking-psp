using System.ComponentModel.DataAnnotations;

namespace Parking.Api.Infrastructure.Security;

/// <summary>Settings for issuing and validating JWT access tokens (configuration section "Jwt").</summary>
public sealed class JwtOptions
{
    public const string SectionName = "Jwt";

    [Required]
    public string Issuer { get; set; } = string.Empty;

    [Required]
    public string Audience { get; set; } = string.Empty;

    /// <summary>Signing key. Must never be committed: it comes from user-secrets or an environment variable.</summary>
    [Required, MinLength(32)]
    public string Secret { get; set; } = string.Empty;

    [Range(1, 1440)]
    public int ExpiresMinutes { get; set; } = 60;
}
