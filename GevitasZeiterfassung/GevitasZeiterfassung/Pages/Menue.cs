using GevitasZeiterfassung.Models;

namespace GevitasZeiterfassung.Pages;

/// <param name="Ab">Rolle, ab der der Punkt erscheint. Den Zugriff selbst regelt Program.cs.</param>
public record Menuepunkt(string Seite, string Text, string Symbol, Rolle Ab = Rolle.Mitarbeiter);

/// <summary>Das Menü der Anwendung; aus denselben Einträgen entstehen auch die Schnellbefehle.</summary>
public static class Menue
{
    public static readonly Menuepunkt Dashboard = new("/Index", "Dashboard", "haus");
    public static readonly Menuepunkt Terminal = new("/Terminal", "Terminal", "uhr");
    public static readonly Menuepunkt Zeitkorrekturen = new("/Zeitwirtschaft/Zeitkorrekturen", "Zeitkorrekturen", "stift");
    public static readonly Menuepunkt Kalender = new("/Zeitwirtschaft/Kalender", "Monatskalender", "kalender");
    public static readonly Menuepunkt Antraege = new("/Antraege/Index", "Anträge", "antrag");

    public static readonly IReadOnlyList<Menuepunkt> Zeitwirtschaft =
    [
        Zeitkorrekturen,
        new("/Zeitwirtschaft/Regelverletzungen", "Regelverletzungen", "achtung"),
        Kalender,
        new("/Zeitwirtschaft/Jahreskalender", "Jahreskalender", "raster"),
        new("/Team/Gruppenkalender", "Gruppenkalender", "team", Rolle.Fuehrungskraft),
        new("/Personal/Gruppenkorrekturen", "Gruppenkorrekturen", "gruppe", Rolle.Personal),
        new("/Personal/Kontokorrekturen", "Kontokorrekturen", "wechsel", Rolle.Personal)
    ];

    public static readonly IReadOnlyList<Menuepunkt> Weitere =
    [
        Antraege,
        new("/Berichte/Index", "Berichte", "bericht"),
        new("/Personal/Mitarbeiter", "Mitarbeiter", "team", Rolle.Personal),
        new("/Admin/Email", "E-Mail", "mail", Rolle.Administrator)
    ];

    public static readonly IReadOnlyList<Menuepunkt> Persoenlich =
    [
        new("/MeineDaten", "Meine Daten", "person"),
        new("/Information", "Information", "info"),
        new("/Einstellungen", "Einstellungen", "regler")
    ];

    public static IEnumerable<Menuepunkt> Alle => [Dashboard, Terminal, .. Zeitwirtschaft, .. Weitere, .. Persoenlich];

    /// <summary>Unterseiten heben im Menü die Seite hervor, zu der sie gehören.</summary>
    public static string Hauptseite(string seite) => seite switch
    {
        "/Antraege/Abwesenheit" or "/Antraege/Loeschen" or "/Team/Genehmigen" => Antraege.Seite,
        "/Personal/MitarbeiterBearbeiten" => "/Personal/Mitarbeiter",
        _ => seite
    };
}
