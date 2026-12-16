namespace Parking.Api.Infrastructure.Security;

/// <summary>The cookie that carries the access token. JavaScript cannot read it, and browsers do not send it from other sites.</summary>
public sealed class AuthCookie(IHostEnvironment environment)
{
    public const string Name = "parking_auth";

    public void Append(HttpResponse response, AccessToken token)
    {
        var options = CreateOptions();
        options.Expires = token.ExpiresAtUtc;
        response.Cookies.Append(Name, token.Value, options);
    }

    public void Delete(HttpResponse response) => response.Cookies.Delete(Name, CreateOptions());

    private CookieOptions CreateOptions() => new()
    {
        HttpOnly = true,
        // Development runs over HTTP.
        Secure = !environment.IsDevelopment(),
        SameSite = SameSiteMode.Strict,
        Path = "/",
    };
}
