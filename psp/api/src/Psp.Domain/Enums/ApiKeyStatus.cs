namespace Psp.Domain;

public enum ApiKeyStatus
{
    Active,
    /// <summary>Requests signed with the key are rejected. Kept for the history of who signed what.</summary>
    Revoked,
}
