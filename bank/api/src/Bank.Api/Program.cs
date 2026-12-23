using Bank.Api.Common;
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
builder.Services.AddSecretEncryption(builder.Configuration);

builder.Services.AddScoped<RegisterPspHandler>();
builder.Services.AddScoped<IssuePspKeyHandler>();
builder.Services.AddScoped<RegisterMerchantHandler>();

builder.Services.AddErrorHandling();
builder.Services.AddOpenApi();

var app = builder.Build();

// Registration from the command line (e.g. "register-psp"): runs the command and exits instead of starting the server.
if (RegistrationCommands.IsCommand(args))
{
    return await RegistrationCommands.Run(app.Services, args);
}

app.UseErrorHandling();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.MapGet("/health", async (BankDbContext db, CancellationToken ct) =>
{
    var databaseUp = await db.Database.CanConnectAsync(ct);

    return databaseUp
        ? Results.Ok(new { status = "healthy", service = "bank-api", database = "up" })
        : Results.Json(
            new { status = "unhealthy", service = "bank-api", database = "down" },
            statusCode: StatusCodes.Status503ServiceUnavailable);
});

app.Run();
return 0;
