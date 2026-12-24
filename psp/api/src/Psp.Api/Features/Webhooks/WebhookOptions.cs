namespace Psp.Api.Features.Webhooks;

public sealed class WebhookOptions
{
    public const string SectionName = "Webhooks";

    /// <summary>How long the merchant has to answer.</summary>
    public int TimeoutSeconds { get; set; } = 10;

    /// <summary>
    /// Development only: in a container "localhost" is the container itself, so a merchant registered with a localhost
    /// address is called through this host instead (host.docker.internal). The signature covers only the path, so it stays valid.
    /// </summary>
    public string? LocalhostAlias { get; set; }

    // An attempt must end before its claim does, or another instance would send the same message at the same time.
    internal bool IsValid() => TimeoutSeconds is >= 1 and <= 30;
}
