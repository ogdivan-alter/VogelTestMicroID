using System.Text.RegularExpressions;

namespace Vogel.Client.Services;

/// <summary>
/// Normaliza nombres o rutas relativas de íconos SVG exclusivamente hacia el catálogo oficial <c>icons/*.svg</c>
/// mediante lista blanca estricta (OWASP ASVS), rechazando cualquier protocolo, traversal o ruta arbitraria.
/// </summary>
public static partial class IconPathHelper
{
    [GeneratedRegex("^[a-zA-Z0-9_-]+$")]
    private static partial Regex SafeIconNameRegex();

    [GeneratedRegex("^/?icons/[a-zA-Z0-9_-]+\\.svg$", RegexOptions.IgnoreCase)]
    private static partial Regex SafeCatalogPathRegex();

    public static string ResolveIconSrc(string? rawIcon)
    {
        if (string.IsNullOrWhiteSpace(rawIcon))
        {
            return string.Empty;
        }

        var trimmed = rawIcon.Trim();

        if (SafeIconNameRegex().IsMatch(trimmed))
        {
            return $"icons/{trimmed}.svg";
        }

        if (SafeCatalogPathRegex().IsMatch(trimmed))
        {
            return trimmed.TrimStart('/');
        }

        return string.Empty;
    }
}
