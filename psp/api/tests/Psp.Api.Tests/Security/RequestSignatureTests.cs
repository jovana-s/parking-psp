using System.Text;
using Psp.Api.Infrastructure.Security;
using Psp.Plugins.Abstractions;

namespace Psp.Api.Tests.Security;

/// <summary>
/// The test vector from the merchant–PSP API contract. The merchant has its own implementation of the signature,
/// so both sides compute the same only if both reproduce exactly these values.
/// </summary>
public sealed class RequestSignatureTests
{
    public const string Secret = "ICEiIyQlJicoKSorLC0uLzAxMjM0NTY3ODk6Ozw9Pj8=";
    public const string RequestPath = "/api/v1/transactions";
    public const string Timestamp = "1797600600";
    public const string Body =
        """{"merchantOrderId":"4f1c2b9e8d7a4c3b9e1f2a3b4c5d6e7f","amount":110.00,"currency":"RSD","merchantTimestamp":"2026-12-18T13:29:58.004Z","expiresAt":"2026-12-18T13:40:00.000Z"}""";
    public const string Signature = "YMGhFGEdfMesLaOR2ylW4EnGHpYfDy2Hgu6/YV1WVFo=";

    [Fact]
    public void The_contract_test_vector_gives_exactly_the_expected_signature()
    {
        var canonical = RequestSignature.CanonicalString("POST", RequestPath, Timestamp, Encoding.UTF8.GetBytes(Body));

        Assert.Equal(
            "POST\n/api/v1/transactions\n1797600600\nf8f3707051d6b7b7b72ca9a0810604a41738ea85500d882cac1f352ddc742b55",
            canonical);
        Assert.Equal(Signature, RequestSignature.Compute(Convert.FromBase64String(Secret), canonical));
        Assert.True(RequestSignature.Matches(Convert.FromBase64String(Secret), canonical, Signature));
    }
}
