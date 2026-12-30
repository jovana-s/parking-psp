namespace Bank.Domain;

/// <summary>A person with an account in the bank, who signs in to the mobile app. Paying with a card does not need a customer.</summary>
public class Customer
{
    public const int MinPasswordLength = 12;
    public const int MaxPasswordLength = 128;

    /// <summary>Wrong passwords in a row after which the sign-in is locked, and for how long.</summary>
    public const int MaxFailedAttempts = 5;
    public static readonly TimeSpan LockDuration = TimeSpan.FromMinutes(30);

    public Guid Id { get; set; }
    /// <summary>Always in small letters (<see cref="NormalizeUsername"/>).</summary>
    public string Username { get; set; } = string.Empty;
    public string PasswordHash { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
    public int FailedAttempts { get; private set; }
    /// <summary>Null when the sign-in was never locked since the last successful one.</summary>
    public DateTime? LockedUntil { get; private set; }
    public DateTime CreatedAt { get; set; }

    public static string NormalizeUsername(string? username) => (username ?? string.Empty).Trim().ToLowerInvariant();

    /// <summary>While locked, even the correct password is refused. Otherwise it could be found by guessing.</summary>
    public bool IsLocked(DateTime now) => now < LockedUntil;

    public void SignInFailed(DateTime now)
    {
        if (IsLocked(now))
        {
            return;
        }

        // The previous lock has passed, so the counting starts again.
        FailedAttempts = LockedUntil is null ? FailedAttempts + 1 : 1;
        LockedUntil = FailedAttempts >= MaxFailedAttempts ? now + LockDuration : null;
    }

    public void SignInSucceeded()
    {
        FailedAttempts = 0;
        LockedUntil = null;
    }
}
