using System.Globalization;

namespace BedrockClient.Core.Theming;

/// <summary>Prüft und normalisiert Farbangaben im Format <c>#RRGGBB</c>.</summary>
public static class HexColor
{
    /// <summary>
    /// Versucht, eine Eingabe wie <c>"#4ade80"</c>, <c>"4ADE80"</c> oder <c>"#4ad"</c>
    /// in die Normalform <c>"#4ADE80"</c> zu bringen.
    /// </summary>
    public static bool TryNormalize(string? input, out string normalized)
    {
        normalized = string.Empty;
        if (string.IsNullOrWhiteSpace(input))
        {
            return false;
        }

        var hex = input.Trim().TrimStart('#');

        // Kurzform #RGB -> #RRGGBB
        if (hex.Length == 3)
        {
            hex = string.Concat(hex.Select(c => new string(c, 2)));
        }

        if (hex.Length != 6 || !int.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out _))
        {
            return false;
        }

        normalized = "#" + hex.ToUpperInvariant();
        return true;
    }

    /// <summary>Liefert die Farbanteile (Rot, Grün, Blau) einer gültigen Farbangabe.</summary>
    /// <exception cref="FormatException">Wenn die Eingabe keine gültige Farbe ist.</exception>
    public static (byte R, byte G, byte B) ToRgb(string hexColor)
    {
        if (!TryNormalize(hexColor, out var normalized))
        {
            throw new FormatException($"'{hexColor}' ist keine gültige Farbe im Format #RRGGBB.");
        }

        var value = int.Parse(normalized.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        return ((byte)(value >> 16), (byte)(value >> 8), (byte)value);
    }
}
