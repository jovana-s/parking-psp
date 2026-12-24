using Bank.Api.Common;
using Bank.Api.Features;
using Bank.Api.Features.Accounts;
using Bank.Api.Features.Cards;
using Bank.Api.Features.Payments;
using Bank.Api.Features.Registration;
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
builder.Services.AddPspSignatureAuthentication();

builder.Services.AddScoped<RegisterPspHandler>();
builder.Services.AddScoped<IssuePspKeyHandler>();
builder.Services.AddScoped<RegisterMerchantHandler>();
builder.Services.AddScoped<OpenAccountHandler>();
builder.Services.AddScoped<IssueCardHandler>();
builder.Services.AddScoped<OpenPaymentHandler>();

builder.Services.AddErrorHandling();
builder.Services.AddOpenApi();

var app = builder.Build();

// Commands of the bank operator (e.g. "register-psp"): runs the command and exits instead of starting the server.
if (BankCommands.IsCommand(args))
{
    return await BankCommands.Run(app.Services, args);
}

app.UseErrorHandling();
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

app.Run();
return 0;
