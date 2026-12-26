using System.Collections.Concurrent;
using System.Net;
using System.Text;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Psp.Api.Features.Merchants;
using Psp.Api.Features.Webhooks;
using Psp.Api.Infrastructure.Security;
using Psp.Api.Tests.Persistence;
using Psp.Api.Tests.Security;
using Psp.Domain;
using Psp.Plugins.Abstractions;

namespace Psp.Api.Tests.Webhooks;

/// <summary>Sending the outbox to merchants. The merchants are replaced by <see cref="FakeMerchants"/>, the database is real.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class WebhookTests(DatabaseFixture database)
{
    private const string Payload = """{"eventId":"test","transaction":{"status":"SUCCESS"}}""";
    private static readonly DateTimeOffset Now = new(2026, 12, 24, 10, 0, 0, TimeSpan.Zero);

    private readonly FakeTimeProvider _clock = new(Now);
    private readonly SecretProtector _protector = TestKeys.Protector();
    private readonly FakeMerchants _merchants = new();

    [Fact]
    public async Task A_message_is_sent_once_signed_with_the_merchants_webhook_secret()
    {
        var merchant = await RegisterMerchant();
        var id = await AddMessage(merchant);

        await SendDue(merchant);
        await SendDue(merchant);

        var sent = Assert.Single(_merchants.Requests);
        Assert.Equal(($"POST https://{merchant.Host}/webhooks", Payload, merchant.MerchantId), (sent.Address, sent.Body, sent.KeyId));
        Assert.True(RequestSignature.Matches(Convert.FromBase64String(merchant.WebhookSecret),
            RequestSignature.CanonicalString("POST", "/webhooks", sent.Timestamp, Encoding.UTF8.GetBytes(sent.Body)), sent.Signature));
        Assert.Equal((WebhookStatus.Delivered, 1), await Load(id));
    }

    [Fact]
    public async Task A_failed_message_is_sent_again_later_and_given_up_after_24_hours()
    {
        var merchant = await RegisterMerchant();
        var id = await AddMessage(merchant);
        _merchants.Answer = _ => Task.FromResult(HttpStatusCode.InternalServerError);

        await SendDue(merchant);
        _clock.Advance(TimeSpan.FromSeconds(9));
        await SendDue(merchant);
        Assert.Single(_merchants.Requests); // too early

        _clock.Advance(TimeSpan.FromSeconds(1));
        await SendDue(merchant);
        Assert.Equal((WebhookStatus.Pending, 2), await Load(id));

        _clock.Advance(TimeSpan.FromHours(24));
        await SendDue(merchant);
        _clock.Advance(TimeSpan.FromHours(2));
        await SendDue(merchant);
        Assert.Equal((WebhookStatus.Failed, 3), await Load(id));
        Assert.Single(_merchants.Requests.Select(r => r.Body).Distinct());
    }

    [Fact]
    public async Task Several_psp_instances_never_send_the_same_message_at_the_same_time()
    {
        var merchant = await RegisterMerchant();
        for (var i = 0; i < 40; i++)
        {
            await AddMessage(merchant, payload: $$"""{"eventId":"{{i}}"}""");
        }

        await Task.WhenAll(Enumerable.Range(0, 4).Select(async _ =>
        {
            while (await SendDue(merchant) > 0)
            {
            }
        }));

        Assert.Equal(40, _merchants.Requests.Count);
        Assert.Equal(40, _merchants.Requests.Select(r => r.Body).Distinct().Count());
    }

    [Fact]
    public async Task A_message_of_an_instance_that_stopped_while_sending_is_sent_again()
    {
        var merchant = await RegisterMerchant();
        var id = await AddMessage(merchant);
        using var stopped = new CancellationTokenSource();
        _merchants.Answer = async _ =>
        {
            await stopped.CancelAsync();
            throw new TaskCanceledException();
        };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => SendDue(merchant, stopped.Token));

        _merchants.Answer = _ => Task.FromResult(HttpStatusCode.OK);
        await SendDue(merchant); // still belongs to the stopped instance
        Assert.Equal((WebhookStatus.Pending, 1), await Load(id));

        _clock.Advance(WebhookMessage.ClaimDuration);
        await SendDue(merchant);
        Assert.Equal((WebhookStatus.Delivered, 2), await Load(id));
    }

    [Fact]
    public async Task A_merchant_that_does_not_answer_does_not_hold_back_the_others()
    {
        var (slow, fast) = (await RegisterMerchant(), await RegisterMerchant());
        var slowMessage = await AddMessage(slow);
        var fastMessage = await AddMessage(fast);
        var slowAnswer = new TaskCompletionSource<HttpStatusCode>();
        _merchants.Answer = host => host == slow.Host ? slowAnswer.Task : Task.FromResult(HttpStatusCode.OK);

        // The whole application with its background job.
        await using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(host =>
        {
            host.UseEnvironment("Production");
            host.UseSetting("ConnectionStrings:Default", database.ConnectionString);
            host.UseSetting("Bank:KeyId", "psp-001-test");
            host.UseSetting("Bank:Secret", TestKeys.BankSecret);
            host.UseSetting("Bank:CallbackSecret", TestKeys.BankCallbackSecret);
            host.UseSetting("SecretEncryption:CurrentKeyId", TestKeys.CurrentKeyId);
            host.UseSetting($"SecretEncryption:Keys:{TestKeys.CurrentKeyId}", TestKeys.MasterKey);
            host.ConfigureTestServices(services =>
            {
                services.AddSingleton<TimeProvider>(_clock);
                services.RemoveStatusWorker();
                services.AddHttpClient<WebhookDelivery>().ConfigurePrimaryHttpMessageHandler(() => _merchants);
            });
        });
        factory.CreateClient();

        for (var i = 0; i < 100 && (await Load(fastMessage)).Status != WebhookStatus.Delivered; i++)
        {
            _clock.Advance(TimeSpan.FromSeconds(1));
            await Task.Delay(100);
        }

        Assert.Equal(WebhookStatus.Delivered, (await Load(fastMessage)).Status);
        Assert.Contains(_merchants.Requests, r => r.Address.Contains(slow.Host));
        Assert.Equal(WebhookStatus.Pending, (await Load(slowMessage)).Status);
        slowAnswer.SetResult(HttpStatusCode.OK);
    }

    private async Task<int> SendDue(Merchant merchant, CancellationToken ct = default)
    {
        await using var db = database.CreateContext();
        return await new WebhookDelivery(new HttpClient(_merchants, disposeHandler: false), db, _protector,
            Options.Create(new WebhookOptions()), _clock, NullLogger<WebhookDelivery>.Instance).SendDue(merchant.Id, ct);
    }

    private async Task<(WebhookStatus Status, int Attempts)> Load(Guid id)
    {
        await using var db = database.CreateContext();
        var message = await db.WebhookMessages.SingleAsync(m => m.Id == id);
        return (message.Status, message.Attempts);
    }

    private async Task<Merchant> RegisterMerchant()
    {
        await using var db = database.CreateContext();
        var merchantId = $"M-{Guid.NewGuid():N}"[..32].ToUpperInvariant();
        var host = $"{merchantId.ToLowerInvariant()}.test";
        var registered = await new RegisterMerchantHandler(db, _protector, _clock).Handle(
            new RegisterMerchantCommand(merchantId, "Online parking", "https://merchant.test/success", "https://merchant.test/failed",
                "https://merchant.test/error", $"https://{host}/webhooks", [new PaymentMethodSubscription("CARD", "{}")]),
            CancellationToken.None);
        var id = await db.Clients.Where(c => c.MerchantId == merchantId).Select(c => c.Id).SingleAsync();
        return new Merchant(id, merchantId, host, registered.Value.WebhookSecret);
    }

    private async Task<Guid> AddMessage(Merchant merchant, string payload = Payload)
    {
        var now = _clock.GetUtcNow().UtcDateTime;
        var transaction = Transaction.Create(
            merchant.Id, Guid.NewGuid().ToString("N"), 110.00m, "RSD", now, now.AddMinutes(10), Guid.NewGuid().ToString("N"), now);
        var message = new WebhookMessage(Guid.NewGuid(), transaction.Id, merchant.Id, payload, now);
        await using var db = database.CreateContext();
        db.AddRange(transaction, message);
        await db.SaveChangesAsync();
        return message.Id;
    }

    private sealed record Merchant(Guid Id, string MerchantId, string Host, string WebhookSecret);

    private sealed record SentRequest(string Address, string Body, string KeyId, string Timestamp, string Signature);

    private sealed class FakeMerchants : HttpMessageHandler
    {
        /// <summary>Gets the host of the called merchant.</summary>
        public Func<string, Task<HttpStatusCode>> Answer { get; set; } = _ => Task.FromResult(HttpStatusCode.OK);

        public ConcurrentQueue<SentRequest> Requests { get; } = new();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            string Header(string name) => request.Headers.GetValues(name).Single();
            Requests.Enqueue(new SentRequest($"{request.Method} {request.RequestUri}", await request.Content!.ReadAsStringAsync(ct),
                Header(RequestSignature.KeyIdHeader), Header(RequestSignature.TimestampHeader), Header(RequestSignature.SignatureHeader)));
            return new HttpResponseMessage(await Answer(request.RequestUri!.Host).WaitAsync(ct));
        }
    }
}
