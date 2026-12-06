using System.Text.RegularExpressions;

namespace Vogel.Client.Services;

/// <summary>
/// Normaliza nombres o rutas relativas de íconos SVG hacia el catálogo oficial <c>icons/*.svg</c>
/// aplicando una allowlist estricta (OWASP ASVS V5.1) que rechaza cualquier ruta externa,
/// protocol-relative, traversal, query string o esquema no autorizado.
/// </summary>
public static partial class IconPathHelper
{
    [GeneratedRegex("^[a-zA-Z0-9_-]+$")]
    private static partial Regex SafeIconNameRegex();

    [GeneratedRegex(@"^/?icons/([a-zA-Z0-9_-]+)\.svg$", RegexOptions.IgnoreCase)]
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

        var catalogMatch = SafeCatalogPathRegex().Match(trimmed);
        if (catalogMatch.Success)
        {
            return $"icons/{catalogMatch.Groups[1].Value}.svg";
        }

        return string.Empty;
    }
}
