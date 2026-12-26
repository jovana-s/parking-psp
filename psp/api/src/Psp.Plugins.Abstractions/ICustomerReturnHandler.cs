namespace Psp.Plugins.Abstractions;

/// <summary>
/// Implemented by the PSP core. A payment service sends the customer back to its plug-in, which knows the transaction only
/// by its ID; the core tells where the customer goes on. A return never says how the payment ended: the core may only ask the payment
/// service about it.
/// </summary>
public interface ICustomerReturnHandler
{
    /// <returns>A path on the PSP, or null if the transaction does not exist.</returns>
    Task<string?> FindNextPage(Guid transactionId, CancellationToken ct);
}
