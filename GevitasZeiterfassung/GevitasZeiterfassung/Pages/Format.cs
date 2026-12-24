using GevitasZeiterfassung.Models;
using GevitasZeiterfassung.Services;

namespace GevitasZeiterfassung.Pages;

/// <summary>Schreibweisen, die nur auf den Seiten gebraucht werden. Siehe auch <see cref="Zeitformat"/>.</summary>
public static class Format
{
    /// <summary>Dauer mit Vorzeichen, damit Plus und Minus nicht nur an der Farbe hängen.</summary>
    public static string Saldo(int minuten) =>
        (minuten < 0 ? "−" : minuten > 0 ? "+" : "±") + Zeitformat.Dauer(Math.Abs(minuten));

    public static string SaldoKlasse(int minuten) => minuten < 0 ? "minus" : "plus";

    public static string Iso(DateOnly datum) => datum.ToString("yyyy-MM-dd");

    public static string MonatIso(DateOnly datum) => datum.ToString("yyyy-MM");

    public static string Tag(DateOnly datum) => datum.ToString("ddd, dd.MM.", Zeitformat.Deutsch);

    public static string Wochentag(DateOnly datum) => datum.ToString("dddd", Zeitformat.Deutsch);

    public static string WochentagKurz(DateOnly datum) => datum.ToString("ddd", Zeitformat.Deutsch);

    public static string TagLang(DateOnly datum) => datum.ToString("dddd, d. MMMM yyyy", Zeitformat.Deutsch);

    public static string Monat(DateOnly datum) => datum.ToString("MMMM yyyy", Zeitformat.Deutsch);

    public static string Gruss(DateTime jetzt) => jetzt.Hour switch
    {
        >= 5 and < 11 => "Guten Morgen",
        >= 11 and < 18 => "Guten Tag",
        _ => "Guten Abend"
    };

    /// <summary>Anfangsbuchstaben des ersten und letzten Namens für den Avatar.</summary>
    public static string Initialen(string? name)
    {
        var teile = (name ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return teile.Length switch
        {
            0 => "?",
            1 => teile[0][..1].ToUpper(Zeitformat.Deutsch),
            _ => $"{teile[0][0]}{teile[^1][0]}".ToUpper(Zeitformat.Deutsch)
        };
    }

    /// <summary>Höchstens zwei Zeichen, damit das Kürzel auch in die Felder des Jahreskalenders passt.</summary>
    public static string Kuerzel(string code) => code.Length > 2 ? code[..2] : code;

    /// <summary>CSS-Klassen für die Farbe einer Abwesenheit; Beantragtes ist schraffiert.</summary>
    public static string Farbe(string farbe, bool genehmigt) => $"farbe-{farbe}{(genehmigt ? "" : " beantragt")}";

    public static string StatusKlasse(AntragsStatus status) => status switch
    {
        AntragsStatus.Genehmigt => "laeuft",
        AntragsStatus.Abgelehnt => "fehlt",
        AntragsStatus.Offen => "wartet",
        _ => ""
    };

    public static string Spanne(Zeitbuchung b) =>
        $"{Zeitformat.Uhrzeit(b.Beginn)} – {(b.Ende is null ? "offen" : Zeitformat.Uhrzeit(b.Ende))}";
}
