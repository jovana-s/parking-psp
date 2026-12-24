namespace Psp.Plugins.Abstractions;

/// <summary>
/// Implemented by the PSP core. A payment service sends the customer back to its plug-in, which knows the transaction only
/// by its ID; the core tells where the customer goes on. A return never says or changes how the payment ended.
/// </summary>
public interface ICustomerReturns
{
    /// <returns>A path on the PSP, or null if the transaction does not exist.</returns>
    Task<string?> FindNextPage(Guid transactionId, CancellationToken ct);
}
