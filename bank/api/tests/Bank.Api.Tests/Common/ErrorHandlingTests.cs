using System.Net;
using System.Net.Http.Json;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Bank.Api.Common;

namespace Bank.Api.Tests.Common;

public sealed class ErrorHandlingTests : IAsyncLifetime
{
    private sealed record Body(int Number);

    private WebApplication _app = null!;

    public async Task InitializeAsync()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = Environments.Development });
        builder.WebHost.UseTestServer();
        builder.Services.AddErrorHandling();

        _app = builder.Build();
        _app.UseErrorHandling();
        _app.MapGet("/crash", IResult () => throw new InvalidOperationException("secret detail"));
        _app.MapGet("/concurrent", IResult () => throw new DbUpdateConcurrencyException("secret detail"));
        _app.MapGet("/conflict", () => new Error(ErrorType.Conflict, "order_conflict", "The order already exists with different data.").ToHttpResult());
        _app.MapPost("/body", (Body body) => Results.Ok(body));
        await _app.StartAsync();
    }

    public async Task DisposeAsync() => await _app.DisposeAsync();

    [Theory]
    [InlineData("/crash", HttpStatusCode.InternalServerError)]
    [InlineData("/concurrent", HttpStatusCode.Conflict)]
    public async Task Exception_details_are_not_sent_to_the_client(string path, HttpStatusCode expected)
    {
        var response = await _app.GetTestClient().GetAsync(path);

        Assert.Equal(expected, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("traceId", body);
        Assert.DoesNotContain("secret detail", body);
        Assert.DoesNotContain("Exception", body);
    }

    [Fact]
    public async Task Expected_error_has_a_message_and_a_code()
    {
        var response = await _app.GetTestClient().GetAsync("/conflict");

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        Assert.Equal("The order already exists with different data.", problem!.Title);
        Assert.Equal("order_conflict", problem.Extensions["code"]?.ToString());
    }

    [Fact]
    public async Task Malformed_json_is_a_bad_request()
    {
        var response = await _app.GetTestClient().PostAsync("/body", new StringContent("{", Encoding.UTF8, "application/json"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }
}
