using System.Globalization;

namespace GevitasZeiterfassung.Services;

/// <summary>Zeiten als Stunden:Minuten (10:50 sind 10 Stunden und 50 Minuten) und Daten in deutscher Schreibweise.</summary>
public static class Zeitformat
{
    // Fest verdrahtet, weil Server in Azure standardmäßig auf Englisch laufen.
    public static readonly CultureInfo Deutsch = CultureInfo.GetCultureInfo("de-DE");

    public static string Dauer(int minuten) =>
        $"{(minuten < 0 ? "-" : "")}{Math.Abs(minuten) / 60}:{Math.Abs(minuten) % 60:00}";

    public static string Uhrzeit(TimeOnly? zeit) => zeit?.ToString("HH:mm", CultureInfo.InvariantCulture) ?? "";

    /// <param name="minuten">Minuten seit Mitternacht; über 1440 liegt die Zeit am Folgetag.</param>
    public static string Uhrzeit(int minuten) => $"{minuten / 60 % 24:00}:{minuten % 60:00}";

    public static string Datum(DateOnly datum) => datum.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);

    public static string DatumMitWochentag(DateOnly datum) => datum.ToString("ddd, dd.MM.yyyy", Deutsch);

    public static string Zeitraum(DateOnly von, DateOnly bis) => von == bis ? Datum(von) : $"{Datum(von)} – {Datum(bis)}";

    public static string Zeitpunkt(DateTime zeitpunkt) => zeitpunkt.ToString("dd.MM.yyyy, HH:mm", CultureInfo.InvariantCulture);

    public static string Tage(decimal tage) => tage.ToString("0.#", Deutsch);

    public static int Minuten(TimeOnly zeit) => zeit.Hour * 60 + zeit.Minute;

    /// <summary>Liest eine Dauer wie "2:30", "-1:15" oder "3" (ganze Stunden).</summary>
    public static bool TryParseDauer(string? text, out int minuten)
    {
        minuten = 0;
        text = text?.Trim() ?? "";
        var negativ = text.StartsWith('-');
        var teile = (negativ ? text[1..] : text).Split(':');
        var min = 0;
        if (teile.Length > 2
            || !int.TryParse(teile[0], NumberStyles.None, CultureInfo.InvariantCulture, out var stunden)
            || stunden > 9999
            || (teile.Length == 2
                && (teile[1].Length != 2 || !int.TryParse(teile[1], NumberStyles.None, CultureInfo.InvariantCulture, out min) || min > 59)))
        {
            return false;
        }

        minuten = (stunden * 60 + min) * (negativ ? -1 : 1);
        return true;
    }
}
