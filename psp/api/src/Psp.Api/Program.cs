using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Psp.Api.Common;
using Psp.Api.Features.Merchants;
using Psp.Api.Infrastructure.Persistence;
using Psp.Api.Infrastructure.Security;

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

builder.Services.AddSecretEncryption(builder.Configuration);
builder.Services.AddMerchantSignatureAuthentication();

builder.Services.AddScoped<RegisterMerchantHandler>();
builder.Services.AddScoped<IssueApiKeyHandler>();

builder.Services.AddErrorHandling();
// Enums as text ("SUCCESS"), not as numbers.
builder.Services.ConfigureHttpJsonOptions(options => options.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddOpenApi();

var app = builder.Build();

// Onboarding from the command line (e.g. "register-merchant"): runs the command and exits instead of starting the server.
if (MerchantCommands.IsCommand(args))
{
    return await MerchantCommands.Run(app.Services, args);
}

app.UseErrorHandling();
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

app.Run();
return 0;
