using System.Globalization;
using Bank.Api.Features.Payments;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Bank.Api.Pages;

/// <summary>
/// Where the customer pays: enters the card data (the only such page in all three systems) or scans the QR code. Public: the customer does not sign in, and the random
/// payment ID in the address is what gives access to exactly one payment.
/// </summary>
[AllowAnonymous]
public sealed class PayModel(GetPaymentPageHandler handler, TimeProvider clock) : PageModel
{
    // The customers are in Serbia; the time is shown in their local time.
    private static readonly TimeZoneInfo CustomerTimeZone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Belgrade");

    private const int ReturnAfterSeconds = 3;
    private const int CheckEverySeconds = 3;

    private IReadOnlySet<string> _wrongFields = new HashSet<string>();

    public PaymentPageView? Payment { get; private set; }

    public DateTime LocalDeadline { get; private set; }

    public int MinutesLeft { get; private set; }

    public long MillisecondsLeft { get; private set; }

    public string? HolderName { get; private set; }

    public string? Expiry { get; private set; }

    public bool IsWrong(string field) => _wrongFields.Contains(field);

    public string AriaInvalid(string field) => IsWrong(field) ? "true" : "false";

    public override void OnPageHandlerExecuting(PageHandlerExecutingContext context)
    {
        var headers = Response.Headers;
        // The address and the content belong to this one payment: they are not cached or passed on in the Referer header.
        headers.CacheControl = "no-cache, no-store";
        headers["Referrer-Policy"] = "no-referrer";
        headers.XContentTypeOptions = "nosniff";
        // Only the bank's own files run on the page, the form can be sent only to the bank, and no other site can show
        // the page in a frame. A script planted by someone else could otherwise read the card number while it is typed.
        headers.ContentSecurityPolicy =
            "default-src 'none'; script-src 'self'; style-src 'self'; img-src 'self'; form-action 'self'; frame-ancestors 'none'; base-uri 'none'";
    }

    public async Task OnGetAsync(string paymentId, CancellationToken ct)
    {
        Payment = await handler.Handle(paymentId, ct);
        if (Payment is null)
        {
            Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        var left = Payment.ExpiresAt - clock.GetUtcNow().UtcDateTime;
        LocalDeadline = TimeZoneInfo.ConvertTimeFromUtc(Payment.ExpiresAt, CustomerTimeZone);
        MinutesLeft = (int)Math.Ceiling(Math.Max(0, left.TotalMinutes));
        MillisecondsLeft = (long)Math.Max(0, left.TotalMilliseconds);

        // After the outcome the customer reads it here and is then taken back to the PSP. This is a new visit and not a redirect
        // of the form, because the page's policy (form-action) lets the form with the card data end only on the bank.
        if (Payment.State is PaymentPageState.Paid or PaymentPageState.Declined or PaymentPageState.Expired)
        {
            Response.Headers["Refresh"] = $"{ReturnAfterSeconds}; url={Payment.ReturnUrl}";
        }
        else if (Payment.State is PaymentPageState.ScanQrCode)
        {
            // The customer pays on the phone, so this page opens itself again until the outcome is known.
            Response.Headers["Refresh"] = CheckEverySeconds.ToString(CultureInfo.InvariantCulture);
        }
    }

    /// <summary>
    /// Pays with the entered card. The customer is then sent back to this page (Post/Redirect/Get), which shows the outcome:
    /// refreshing it never sends the card data again.
    /// </summary>
    public async Task<IActionResult> OnPostAsync(
        string paymentId, [FromForm] CardForm form, [FromServices] PayByCardHandler payByCard, CancellationToken ct)
    {
        await OnGetAsync(paymentId, ct);
        if (Payment is { State: not PaymentPageState.EnterCard })
        {
            // E.g. the deadline passed while the customer was typing: the page is opened again and shows the real state.
            return RedirectToPage(new { paymentId });
        }

        _wrongFields = form.Validate(clock.GetUtcNow().UtcDateTime, out var card);
        if (Payment is null || card is null)
        {
            HolderName = form.HolderName;
            Expiry = form.Expiry;
            return Page();
        }

        await payByCard.Handle(paymentId, card, ct);
        return RedirectToPage(new { paymentId });
    }
}
