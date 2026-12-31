using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Unicode;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Psp.Api.Common;
using Psp.Api.Features.Merchants;
using Psp.Api.Features.Payments;
using Psp.Api.Features.Refunds;
using Psp.Api.Features.StatusChecks;
using Psp.Api.Features.Transactions;
using Psp.Api.Features.Webhooks;
using Psp.Api.Infrastructure.Persistence;
using Psp.Api.Infrastructure.Security;
using Psp.BankIntegration;
using Psp.Plugins.Abstractions;
using Psp.Plugins.Card;
using Psp.Plugins.Qr;

var builder = WebApplication.CreateBuilder(args);

var connectionString = builder.Configuration.GetConnectionString("Default");
if (string.IsNullOrWhiteSpace(connectionString))
{
    throw new InvalidOperationException(
        "ConnectionStrings:Default is not configured (set the ConnectionStrings__Default environment variable or use user-secrets).");
}

builder.Services.AddDbContext<PspDbContext>(options =>
    options.UseMySql(connectionString, new MySqlServerVersion(new Version(8, 0, 36))));

builder.Services.AddSingleton(TimeProvider.System);

builder.Services
    .AddOptions<PaymentPageOptions>()
    .Bind(builder.Configuration.GetSection(PaymentPageOptions.SectionName))
    .Validate(o => o.IsValid(), "PaymentPage:BaseUrl must be an absolute http or https address.")
    .ValidateOnStart();
builder.Services.AddSecretEncryption(builder.Configuration);
builder.Services.AddSharedFormProtectionKeys();
// Over HTTPS the cookie of the payment form is never sent without it.
builder.Services.AddAntiforgery(options => options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest);
builder.Services.AddMerchantSignatureAuthentication();
builder.Services.AddWebhooks(builder.Configuration);
builder.Services.AddStatusChecks();
builder.Services.AddRefunds();

builder.Services.AddScoped<RegisterMerchantHandler>();
builder.Services.AddScoped<AddPaymentMethodHandler>();
builder.Services.AddScoped<IssueApiKeyHandler>();
builder.Services.AddScoped<InitTransactionHandler>();
builder.Services.AddScoped<GetTransactionHandler>();
builder.Services.AddScoped<AvailablePaymentMethods>();
builder.Services.AddScoped<GetPaymentPageHandler>();
builder.Services.AddScoped<ChoosePaymentMethodHandler>();
builder.Services.AddScoped<PaymentPlugins>();
builder.Services.AddScoped<PaymentOutcomeRecorder>();
builder.Services.AddScoped<IPaymentOutcomeRecorder>(services => services.GetRequiredService<PaymentOutcomeRecorder>());
builder.Services.AddScoped<ICustomerReturnHandler, CustomerReturnHandler>();

// The ways to pay: a new one is a new project and one line here.
builder.Services.AddScoped<IPaymentMethodPlugin, CardPaymentPlugin>();
builder.Services.AddScoped<IPaymentMethodPlugin, QrPaymentPlugin>();
// Shared by the plug-ins that pay through the bank.
builder.Services.AddDbContext<BankDbContext>(options => BankDbContext.Configure(options, connectionString));
builder.Services.AddScoped<BankRequestStore>();
builder.Services.AddScoped<BankPayments>();
builder.Services.AddScoped<BankCallbackHandler>();
builder.Services
    .AddOptions<BankOptions>()
    .Bind(builder.Configuration.GetSection(BankOptions.SectionName))
    .ValidateDataAnnotations()
    .ValidateOnStart();
builder.Services.AddHttpClient<BankClient>((services, http) =>
{
    var bank = services.GetRequiredService<IOptions<BankOptions>>().Value;
    http.BaseAddress = new Uri(bank.BaseUrl.TrimEnd('/') + "/");
    http.Timeout = TimeSpan.FromSeconds(bank.TimeoutSeconds);
});

// The payment page for customers (Razor Pages), with texts from translation files (Resources/PageText.*.resx).
builder.Services.AddRazorPages();
builder.Services.AddLocalization(options => options.ResourcesPath = "Resources");
// Non-English letters (Serbian texts) are written as they are, not as &#x...; codes; HTML is still safely encoded.
builder.Services.AddWebEncoders(options => options.TextEncoderSettings = new TextEncoderSettings(UnicodeRanges.All));

builder.Services.AddErrorHandling();
// Enums as text in capitals ("AWAITING_PAYMENT"), as in the contract, not as numbers.
builder.Services.ConfigureHttpJsonOptions(options => options.SerializerOptions.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseUpper)));
builder.Services.AddOpenApi();

var app = builder.Build();

// Onboarding from the command line (e.g. "register-merchant"): runs the command and exits instead of starting the server.
if (MerchantCommands.IsCommand(args))
{
    return await MerchantCommands.Run(app.Services, args);
}

app.UseErrorHandling();
app.UseRequestLocalization(options => options
    .SetDefaultCulture("sr-Latn")
    .AddSupportedCultures("sr-Latn")
    .AddSupportedUICultures("sr-Latn"));
app.UseAuthentication();
app.UseAuthorization();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi().AllowAnonymous();
}

app.MapGet("/health", async (PspDbContext db, CancellationToken ct) =>
{
    var databaseUp = await db.Database.CanConnectAsync(ct);

    return databaseUp
        ? Results.Ok(new { status = "healthy", service = "psp-api", database = "up" })
        : Results.Json(
            new { status = "unhealthy", service = "psp-api", database = "down" },
            statusCode: StatusCodes.Status503ServiceUnavailable);
}).AllowAnonymous();

app.MapTransactionEndpoints();
app.MapRefundEndpoints();
app.MapBankCallbacks();
app.MapBankReturns();
app.MapRazorPages();

app.Run();
return 0;
