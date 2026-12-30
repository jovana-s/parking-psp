using Psp.Plugins.Abstractions;

namespace Psp.Api.Tests.Payments;

/// <summary>Stands in for a real plug-in, so the core is tested without any payment service.</summary>
internal sealed class FakePaymentPlugin(string code) : IPaymentMethodPlugin
{
    public string Code => code;

    /// <summary>What the payment service does; by default it does not answer.</summary>
    public Func<PaymentContext, PaymentStart> OnStart { get; set; } = _ => PaymentStart.Unavailable;

    public bool Supports(string currency) => currency == "RSD";

    public Task<PaymentStart> Start(PaymentContext context, CancellationToken ct) => Task.FromResult(OnStart(context));

    public Task<PaymentStatusResult> GetStatus(PaymentContext context, CancellationToken ct) => Task.FromResult(PaymentStatusResult.Pending);

    public Task<RefundResult> Refund(PaymentContext context, RefundRequest refund, CancellationToken ct) => throw new NotSupportedException();
}
