using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Parking.Api.Common;
using Parking.Api.Features.Auth;
using Parking.Api.Features.Extensions;
using Parking.Api.Features.Payments;
using Parking.Api.Features.Refunds;
using Parking.Api.Features.Sessions;
using Parking.Api.Features.StatusChecks;
using Parking.Api.Features.Vehicles;
using Parking.Api.Features.Zones;
using Parking.Api.Infrastructure.Persistence;
using Parking.Api.Infrastructure.Psp;
using Parking.Api.Infrastructure.Security;

var builder = WebApplication.CreateBuilder(args);

var connectionString = builder.Configuration.GetConnectionString("Default");
if (string.IsNullOrWhiteSpace(connectionString))
{
    throw new InvalidOperationException(
        "ConnectionStrings:Default is not configured (set the ConnectionStrings__Default environment variable or use user-secrets).");
}

builder.Services.AddDbContext<ParkingDbContext>(options =>
    options.UseMySql(connectionString, new MySqlServerVersion(new Version(8, 0, 36))));

builder.Services
    .AddOptions<JwtOptions>()
    .Bind(builder.Configuration.GetSection(JwtOptions.SectionName))
    .ValidateDataAnnotations()
    .ValidateOnStart();

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<IPasswordHasher, BcryptPasswordHasher>();
builder.Services.AddSingleton<ITokenService, TokenService>();
builder.Services.AddSingleton<AuthCookie>();
builder.Services.AddCookieAuthentication();

builder.Services.AddScoped<RegisterHandler>();
builder.Services.AddScoped<LoginHandler>();
builder.Services.AddScoped<GetCurrentUserHandler>();
builder.Services.AddScoped<GetVehiclesHandler>();
builder.Services.AddScoped<AddVehicleHandler>();
builder.Services.AddScoped<GetZonesHandler>();
builder.Services.AddScoped<GetPriceHandler>();
builder.Services.AddScoped<StartSessionHandler>();
builder.Services.AddScoped<GetSessionsHandler>();
builder.Services.AddScoped<GetExtensionOptionsHandler>();
builder.Services.AddScoped<ExtendSessionHandler>();
builder.Services.AddScoped<SessionExpiry>();
builder.Services.AddHostedService<SessionExpiryWorker>();
builder.Services.AddScoped<PaymentStarter>();
builder.Services.AddScoped<PaymentOutcome>();
builder.Services.AddScoped<ReceiveWebhookHandler>();
builder.Services.AddScoped<GetPaymentHandler>();
builder.Services.AddStatusChecks();
builder.Services.AddRefunds();

builder.Services
    .AddOptions<PspOptions>()
    .Bind(builder.Configuration.GetSection(PspOptions.SectionName))
    .ValidateDataAnnotations()
    .ValidateOnStart();
builder.Services.AddSingleton<PspSignatureVerifier>();
builder.Services.AddHttpClient<IPspClient, PspClient>((services, http) =>
{
    var psp = services.GetRequiredService<IOptions<PspOptions>>().Value;
    http.BaseAddress = new Uri(psp.BaseUrl.TrimEnd('/') + "/");
    http.Timeout = TimeSpan.FromSeconds(psp.TimeoutSeconds);
});

builder.Services.AddErrorHandling();
// Enums as text ("Zone"), not as numbers.
builder.Services.ConfigureHttpJsonOptions(options => options.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddOpenApi();

var app = builder.Build();

app.UseErrorHandling();
app.UseAuthentication();
app.UseAuthorization();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi().AllowAnonymous();
}

app.MapGet("/health", async (ParkingDbContext db, CancellationToken ct) =>
{
    var databaseUp = await db.Database.CanConnectAsync(ct);

    return databaseUp
        ? Results.Ok(new { status = "healthy", service = "parking-api", database = "up" })
        : Results.Json(
            new { status = "unhealthy", service = "parking-api", database = "down" },
            statusCode: StatusCodes.Status503ServiceUnavailable);
}).AllowAnonymous();

app.MapAuthEndpoints();
app.MapVehicleEndpoints();
app.MapZoneEndpoints();
app.MapSessionEndpoints();
app.MapExtensionEndpoints();
app.MapPaymentEndpoints();

app.Run();
