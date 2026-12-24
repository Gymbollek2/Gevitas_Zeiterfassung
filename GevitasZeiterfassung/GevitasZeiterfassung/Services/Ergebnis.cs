namespace GevitasZeiterfassung.Services;

/// <summary>Ausgang einer Aktion mit einer Meldung, die so angezeigt werden kann.</summary>
public record Ergebnis(bool Erfolg, string Meldung)
{
    public static Ergebnis Ok(string meldung) => new(true, meldung);
    public static Ergebnis Fehler(string meldung) => new(false, meldung);
}
