namespace GevitasZeiterfassung.Services.Email;

/// <summary>Inhalt einer Mail. Daraus entstehen die gestaltete Fassung und eine schlichte Textfassung.</summary>
public record Mailinhalt(string Titel, string Text)
{
    /// <summary>Betreffzeile, wenn sie mehr sagen soll als der Titel.</summary>
    public string? Betreff { get; init; }

    public string? Anrede { get; init; }

    /// <summary>Kleine Zeile über dem Titel, zum Beispiel „Antrag“.</summary>
    public string Rubrik { get; init; } = "Zeiterfassung";

    /// <summary>Kurzer Stand neben der Rubrik, zum Beispiel „Genehmigt“. Die Farbe bestimmt <see cref="Ton"/>.</summary>
    public string? Status { get; init; }

    public Mailton Ton { get; init; }

    /// <summary>Erscheint als Kalenderblätter, darunter steht der Zusatz (etwa „3 Arbeitstage“).</summary>
    public (DateOnly Von, DateOnly Bis, string? Zusatz)? Zeitraum { get; init; }

    /// <summary>Ein Wert, auf den es ankommt, groß gesetzt.</summary>
    public (string Wert, string Name)? Zahl { get; init; }

    /// <summary>Was jetzt nacheinander zu tun ist.</summary>
    public IReadOnlyList<string> Schritte { get; init; } = [];

    /// <summary>Beschriftete Einzelheiten.</summary>
    public IReadOnlyList<(string Name, string Wert)> Angaben { get; init; } = [];

    /// <summary>Internetadresse zum Lesen und Anklicken, steht vor den Einzelheiten.</summary>
    public (string Name, string Url)? Adresse { get; init; }

    /// <summary>Was jemand dazu geschrieben hat.</summary>
    public (string Von, string Text)? Zitat { get; init; }

    public (string Text, string Url)? Knopf { get; init; }

    /// <summary>Kleingedrucktes unter dem Knopf.</summary>
    public string? Hinweis { get; init; }
}

public enum Mailton
{
    Neutral,
    Offen,
    Gut,
    Schlecht
}
