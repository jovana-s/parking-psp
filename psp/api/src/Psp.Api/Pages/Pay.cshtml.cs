using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Psp.Api.Common;
using Psp.Api.Features.Payments;

namespace Psp.Api.Pages;

/// <summary>
/// The page the merchant sends the customer to. Public: the customer has no account, and the random token in the
/// address is what gives access to exactly one transaction.
/// </summary>
[AllowAnonymous]
public sealed class PayModel(GetPaymentPageHandler handler, TimeProvider clock) : PageModel
{
    // The customers are in Serbia; the time is shown in their local time.
    private static readonly TimeZoneInfo CustomerTimeZone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Belgrade");

    private const int CheckAgainSeconds = 3;

    public PaymentPageView? Payment { get; private set; }

    public DateTime LocalDeadline { get; private set; }

    public int MinutesLeft { get; private set; }

    /// <param name="returned">
    /// The customer comes back from the place of payment: they go on to the merchant as soon as the outcome is known. Until
    /// then the page asks again every few seconds. Without it the page only shows the state (e.g. the link was opened again).
    /// </param>
    public async Task<IActionResult> OnGetAsync(string token, bool returned, CancellationToken ct)
    {
        await Load(token, ct);
        if (returned && Payment?.ReturnUrl is { } merchant)
        {
            return Redirect(merchant);
        }

        // While the payment can go on the outcome may still come; methods are offered only until the deadline.
        if (returned && Payment is { State: PaymentPageState.InProgress, Methods.Count: > 0 })
        {
            Response.Headers["Refresh"] = CheckAgainSeconds.ToString(CultureInfo.InvariantCulture);
        }

        return Page();
    }

    private async Task Load(string token, CancellationToken ct)
    {
        // The token is a secret of this one payment: the page must not be cached or passed on in the Referer header.
        Response.Headers.CacheControl = "no-store";
        Response.Headers["Referrer-Policy"] = "no-referrer";

        Payment = await handler.Handle(token, ct);
        if (Payment is null)
        {
            Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        LocalDeadline = TimeZoneInfo.ConvertTimeFromUtc(Payment.ExpiresAt, CustomerTimeZone);
        MinutesLeft = (int)Math.Ceiling(Math.Max(0, (Payment.ExpiresAt - clock.GetUtcNow().UtcDateTime).TotalMinutes));
    }

    /// <summary>
    /// The customer chose a method and goes on to where the payment is made. If that is not possible, the customer is sent
    /// back to this page (Post/Redirect/Get), which shows the real state: refreshing it never sends the choice again.
    /// </summary>
    public async Task<IActionResult> OnPostAsync(string token, string? method, [FromServices] ChoosePaymentMethodHandler chooser, CancellationToken ct)
    {
        var result = await chooser.Handle(new ChoosePaymentMethodCommand(token, method), ct);
        if (result.Error?.Type == ErrorType.NotFound)
        {
            await Load(token, ct);
            return Page();
        }

        if (result.IsSuccess && result.Value.RedirectUrl is { } paymentPlace)
        {
            // 303: the browser opens the next page with GET and never sends this form there.
            Response.Headers.Location = paymentPlace.AbsoluteUri;
            return StatusCode(StatusCodes.Status303SeeOther);
        }

        return RedirectToPage(new { token });
    }
}
