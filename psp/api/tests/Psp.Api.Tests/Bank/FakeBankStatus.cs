using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Web;

namespace Psp.Api.Tests.Bank;

/// <summary>Stands in for the bank's status endpoint. Answers only for the merchants that a test has set up; otherwise it is "down".</summary>
internal sealed class FakeBankStatus : HttpMessageHandler
{
    public ConcurrentDictionary<string, Func<Task<(HttpStatusCode Status, string Body)>>> Answers { get; } = new();

    /// <summary>The merchant IDs that were asked for, one per request.</summary>
    public ConcurrentQueue<string> Requests { get; } = new();

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var merchantId = HttpUtility.ParseQueryString(request.RequestUri!.Query)["merchantId"] ?? "";
        Requests.Enqueue(merchantId);
        var (status, body) = Answers.TryGetValue(merchantId, out var answer) ? await answer() : (HttpStatusCode.ServiceUnavailable, "");
        return new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
    }
}
