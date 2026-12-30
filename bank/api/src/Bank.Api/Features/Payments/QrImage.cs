using System.Text;
using QRCoder;

namespace Bank.Api.Features.Payments;

public static class QrImage
{
    /// <summary>Draws the text as a QR code that is part of the page (SVG), so it is sharp on every screen.</summary>
    public static string ToSvg(string text)
    {
        // Level M: the code can be read even when about 15% of it is covered or damaged.
        using var data = QRCodeGenerator.GenerateQrCode(text, QRCodeGenerator.ECCLevel.M, forceUtf8: true);

        var modules = data.ModuleMatrix;
        var path = new StringBuilder();
        for (var y = 0; y < modules.Count; y++)
        {
            for (var x = 0; x < modules.Count; x++)
            {
                if (modules[y][x])
                {
                    path.Append($"M{x} {y}h1v1h-1z");
                }
            }
        }

        // The matrix already has the white margin that a scanner needs.
        return $"""<svg viewBox="0 0 {modules.Count} {modules.Count}" shape-rendering="crispEdges" aria-hidden="true"><path fill="#fff" d="M0 0h{modules.Count}v{modules.Count}H0z"/><path d="{path}"/></svg>""";
    }
}
