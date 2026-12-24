using System.Text;
using Bank.Api.Infrastructure.Security;

namespace Bank.Api.Tests.Security;

/// <summary>
/// The test vectors from the PSP–bank API contract. The PSP has its own implementation of the signature,
/// so both sides compute the same only if both reproduce exactly these values.
/// </summary>
public sealed class RequestSignatureTests
{
    public const string Secret = "AAECAwQFBgcICQoLDA0ODxAREhMUFRYXGBkaGxwdHh8=";
    public const string RequestPath = "/api/v1/payments";
    public const string Timestamp = "1797600600";
    public const string Body =
        """{"merchantId":"BANK-MERCH-001","stan":"004512","pspTimestamp":"2026-12-18T13:30:00.123Z","amount":110.00,"currency":"RSD","paymentMethod":"CARD","expiresAt":"2026-12-18T13:40:00.000Z"}""";
    public const string Signature = "0iTVAL4cL5wwLiMzJMW0etWmLNBE5n5vjSkDomULg9o=";

    [Theory]
    [InlineData("POST", RequestPath, Body, Signature)]
    [InlineData("GET", "/api/v1/payments/status?merchantId=BANK-MERCH-001&stan=004512&pspTimestamp=2026-12-18T13%3A30%3A00.123Z", "", "XyRBwlOOw1PKTW4nGe6bQQI6IaeYJEi2vP+oW5ZJ4zE=")]
    public void The_contract_test_vectors_give_exactly_the_expected_signatures(string method, string pathAndQuery, string body, string signature)
    {
        var canonical = RequestSignature.CanonicalString(method, pathAndQuery, Timestamp, Encoding.UTF8.GetBytes(body));

        Assert.Equal(signature, RequestSignature.Compute(Convert.FromBase64String(Secret), canonical));
        Assert.True(RequestSignature.Matches(Convert.FromBase64String(Secret), canonical, signature));
    }
}
