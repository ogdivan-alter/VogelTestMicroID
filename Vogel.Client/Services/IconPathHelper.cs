using System.Text.RegularExpressions;

namespace Vogel.Client.Services;

/// <summary>
/// Normaliza nombres o rutas relativas de íconos SVG hacia el catálogo oficial <c>icons/*.svg</c>,
/// bloqueando rutas externas, esquemas peligrosos o traversal (<c>..</c>).
/// </summary>
public static partial class IconPathHelper
{
    [GeneratedRegex("^[a-zA-Z0-9_-]+$")]
    private static partial Regex SafeIconNameRegex();

    public static string ResolveIconSrc(string? rawIcon)
    {
        if (string.IsNullOrWhiteSpace(rawIcon))
        {
            return string.Empty;
        }

        var trimmed = rawIcon.Trim();

        if (trimmed.Contains("..", StringComparison.Ordinal) ||
            trimmed.Contains("://", StringComparison.Ordinal) ||
            trimmed.StartsWith("javascript:", StringComparison.OrdinalIgnoreCase) ||
            trimmed.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
        {
            return string.Empty;
        }

        if (SafeIconNameRegex().IsMatch(trimmed))
        {
            return $"icons/{trimmed}.svg";
        }

        return trimmed;
    }
}
