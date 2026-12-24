namespace GevitasZeiterfassung.Services;

public static class TextErweiterungen
{
    /// <summary>Freitext ohne Leerraum am Rand, höchstens so lang wie die Datenbankspalte; null, wenn nichts übrig bleibt.</summary>
    public static string? Bereinigt(this string? text, int maximal = 1000)
    {
        text = text?.Trim();
        return string.IsNullOrEmpty(text) ? null : text.Length > maximal ? text[..maximal] : text;
    }
}
