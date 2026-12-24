namespace Bank.Api.Features.Callbacks;

public sealed class CallbackOptions
{
    public const string SectionName = "Callbacks";

    public int TimeoutSeconds { get; set; } = 5;

    /// <summary>The wait before the second attempt; the wait before the third one is twice as long.</summary>
    public int RetryDelayMilliseconds { get; set; } = 1000;

    /// <summary>
    /// Development only: in a container "localhost" is the container itself, so a PSP registered with a localhost address is
    /// called through this host instead (host.docker.internal). The signature covers only the path, so it stays valid.
    /// </summary>
    public string? LocalhostAlias { get; set; }

    internal bool IsValid() => TimeoutSeconds is >= 1 and <= 60 && RetryDelayMilliseconds is >= 0 and <= 60_000;
}
