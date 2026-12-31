using System.Text.Encodings.Web;
using System.Text.Unicode;
using Bank.Api.Common;
using Bank.Api.Features;
using Bank.Api.Features.Accounts;
using Bank.Api.Features.Callbacks;
using Bank.Api.Features.Cards;
using Bank.Api.Features.Customers;
using Bank.Api.Features.ExchangeRates;
using Bank.Api.Features.Mobile;
using Bank.Api.Features.Payments;
using Bank.Api.Features.Refunds;
using Bank.Api.Features.Registration;
using Bank.Api.Infrastructure.Audit;
using Bank.Api.Infrastructure.ExchangeRates;
using Bank.Api.Infrastructure.Persistence;
using Bank.Api.Infrastructure.Security;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

var connectionString = builder.Configuration.GetConnectionString("Default");
if (string.IsNullOrWhiteSpace(connectionString))
{
    throw new InvalidOperationException(
        "ConnectionStrings:Default is not configured (set the ConnectionStrings__Default environment variable or use user-secrets).");
}

builder.Services.AddDbContext<BankDbContext>(options =>
    options.UseMySql(connectionString, new MySqlServerVersion(new Version(8, 0, 36))));

builder.Services.AddSingleton(TimeProvider.System);

builder.Services
    .AddOptions<PaymentPageOptions>()
    .Bind(builder.Configuration.GetSection(PaymentPageOptions.SectionName))
    .Validate(o => o.IsValid(), "PaymentPage:BaseUrl must be an absolute http or https address.")
    .ValidateOnStart();
builder.Services.AddSecretEncryption(builder.Configuration);
builder.Services.AddCardSecurity(builder.Configuration);
builder.Services.AddAuditLog();
builder.Services.AddPspSignatureAuthentication();
builder.Services.AddCustomerAuthentication(builder.Configuration);
builder.Services.AddPspCallbacks(builder.Configuration);
builder.Services.AddExchangeRateClient(builder.Configuration);

builder.Services.AddScoped<RegisterPspHandler>();
builder.Services.AddScoped<IssuePspKeyHandler>();
builder.Services.AddScoped<RegisterMerchantHandler>();
builder.Services.AddScoped<OpenAccountHandler>();
builder.Services.AddScoped<IssueCardHandler>();
builder.Services.AddScoped<RegisterCustomerHandler>();
builder.Services.AddScoped<CurrentExchangeRate>();
builder.Services.AddScoped<OpenPaymentHandler>();
builder.Services.AddScoped<GetPaymentStatusHandler>();
builder.Services.AddScoped<GetPaymentPageHandler>();
builder.Services.AddScoped<PayByCardHandler>();
builder.Services.AddScoped<PaymentCompletion>();
builder.Services.AddScoped<LoginHandler>();
builder.Services.AddScoped<ScanQrCodeHandler>();
builder.Services.AddScoped<PayByQrCodeHandler>();
builder.Services.AddScoped<RefundPaymentHandler>();

// The payment page for customers (Razor Pages), with texts from translation files (Resources/PageText.*.resx).
builder.Services.AddRazorPages();
builder.Services.AddLocalization(options => options.ResourcesPath = "Resources");
// Non-English letters (Serbian texts) are written as they are, not as &#x...; codes; HTML is still safely encoded.
builder.Services.AddWebEncoders(options => options.TextEncoderSettings = new TextEncoderSettings(UnicodeRanges.All));
// Browsers share cookies between ports of one host, so on localhost the default name could be the same as the PSP's.
builder.Services.AddAntiforgery(options =>
{
    options.Cookie.Name = "bank-antiforgery";
    // Over HTTPS the cookie is never sent without it.
    options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
});

builder.Services.AddErrorHandling();
builder.Services.AddOpenApi();

var app = builder.Build();

// Commands of the bank operator (e.g. "register-psp"): runs the command and exits instead of starting the server.
if (BankCommands.IsCommand(args))
{
    return await BankCommands.Run(app.Services, args);
}

app.UseErrorHandling();
// Styles, scripts and card logos of the payment page. Before authentication, because they are public.
app.UseStaticFiles();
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

app.MapGet("/health", async (BankDbContext db, CancellationToken ct) =>
{
    var databaseUp = await db.Database.CanConnectAsync(ct);

    return databaseUp
        ? Results.Ok(new { status = "healthy", service = "bank-api", database = "up" })
        : Results.Json(
            new { status = "unhealthy", service = "bank-api", database = "down" },
            statusCode: StatusCodes.Status503ServiceUnavailable);
}).AllowAnonymous();

app.MapPaymentEndpoints();
app.MapRefundEndpoints();
app.MapMobileEndpoints();
app.MapRazorPages();

app.Run();
return 0;
