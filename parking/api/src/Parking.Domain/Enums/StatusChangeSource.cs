namespace Parking.Domain;

/// <summary>What caused a status change.</summary>
public enum StatusChangeSource
{
    PspWebhook,
    StatusCheck,
    System,
    User,
}
