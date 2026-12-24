namespace GevitasZeiterfassung.Models;

/// <summary>Protokoll aller Änderungen an Zeitbuchungen (Buchungsverlauf des Tages).</summary>
public class Buchungsprotokoll
{
    public int Id { get; set; }
    public int MitarbeiterId { get; set; }
    public DateOnly Datum { get; set; }
    public string Details { get; set; } = "";
    public string? Bemerkung { get; set; }
    public DateTime Zeitpunkt { get; set; }
    public string AusgefuehrtVonName { get; set; } = "";
}

public class Tagesbemerkung
{
    public int Id { get; set; }
    public int MitarbeiterId { get; set; }
    public DateOnly Datum { get; set; }
    public string Text { get; set; } = "";
    public DateTime GeaendertAm { get; set; }
}

public class Abwesenheitsart
{
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";

    /// <summary>Name einer Farbe aus site.css (.farbe-…).</summary>
    public string Farbe { get; set; } = "grau";
    public AbwesenheitsWirkung Wirkung { get; set; }
    public bool ZaehltAlsUrlaub { get; set; }
    public int? MaxKalendertage { get; set; }
    public bool NachweisErforderlich { get; set; }

    /// <summary>Kann nur die Personalabteilung eintragen (Krank mit Attest).</summary>
    public bool NurPersonal { get; set; }

    /// <summary>In diese Art bucht die Personalabteilung um, sobald der Nachweis da ist.</summary>
    public string? UmbuchenNach { get; set; }

    public int Sortierung { get; set; }
    public bool Aktiv { get; set; } = true;
}

public class Abwesenheit
{
    public int Id { get; set; }
    public int MitarbeiterId { get; set; }
    public Mitarbeiter? Mitarbeiter { get; set; }
    public string ArtCode { get; set; } = "";
    public Abwesenheitsart? Art { get; set; }
    public DateOnly Von { get; set; }
    public DateOnly Bis { get; set; }
    public AbwesenheitsStatus Status { get; set; } = AbwesenheitsStatus.Beantragt;
    public string? Bemerkung { get; set; }
    public DateTime ErstelltAm { get; set; }

    public bool IstWirksam => Status is AbwesenheitsStatus.Beantragt or AbwesenheitsStatus.Genehmigt;
    public bool Umfasst(DateOnly datum) => datum >= Von && datum <= Bis;
}

public class Antrag
{
    public int Id { get; set; }
    public int AntragstellerId { get; set; }
    public Mitarbeiter? Antragsteller { get; set; }
    public AntragsArt Art { get; set; }
    public AntragsStatus Status { get; set; } = AntragsStatus.Offen;
    public DateOnly Von { get; set; }
    public DateOnly Bis { get; set; }
    public int? AbwesenheitId { get; set; }
    public Abwesenheit? Abwesenheit { get; set; }
    public string? Bemerkung { get; set; }

    /// <summary>Aktuell zuständiger Genehmiger (null = Personalabteilung).</summary>
    public int? GenehmigerId { get; set; }
    public Mitarbeiter? Genehmiger { get; set; }

    /// <summary>Aktuelle Genehmigungsstufe (1-basiert) und Anzahl der Stufen.</summary>
    public int Stufe { get; set; } = 1;
    public int Stufen { get; set; } = 1;

    public string? Entscheidungsbemerkung { get; set; }
    public int? EntschiedenVonId { get; set; }
    public Mitarbeiter? EntschiedenVon { get; set; }
    public DateTime ErstelltAm { get; set; }
    public DateTime? EntschiedenAm { get; set; }

    public string StatusText => Status == AntragsStatus.Offen && Stufe > 1 ? $"Beantragt (Stufe {Stufe} von {Stufen})" : Status.Text();
}

/// <summary>Tagesbezogene Freigaben (Arbeit &gt; 10 Std., vor/nach Rahmen). Werden bei Antragstellung sofort gesetzt.</summary>
public class Tagesberechtigung
{
    public int Id { get; set; }
    public int MitarbeiterId { get; set; }
    public DateOnly Datum { get; set; }
    public bool ArbeitUeber10Stunden { get; set; }
    public bool ArbeitVorRahmen { get; set; }
    public bool ArbeitNachRahmen { get; set; }

    public bool Hat(AntragsArt art) => art switch
    {
        AntragsArt.ArbeitUeber10Stunden => ArbeitUeber10Stunden,
        AntragsArt.ArbeitVorRahmen => ArbeitVorRahmen,
        AntragsArt.ArbeitNachRahmen => ArbeitNachRahmen,
        _ => false
    };

    public void Setzen(AntragsArt art, bool erlaubt)
    {
        switch (art)
        {
            case AntragsArt.ArbeitUeber10Stunden:
                ArbeitUeber10Stunden = erlaubt;
                break;
            case AntragsArt.ArbeitVorRahmen:
                ArbeitVorRahmen = erlaubt;
                break;
            case AntragsArt.ArbeitNachRahmen:
                ArbeitNachRahmen = erlaubt;
                break;
        }
    }
}

/// <summary>Manuelle Buchung auf ein Konto (Umbuchung, Korrektur der Personalabteilung).</summary>
public class Kontobuchung
{
    public int Id { get; set; }
    public int MitarbeiterId { get; set; }
    public DateOnly Datum { get; set; }
    public Konto Konto { get; set; }
    public int Minuten { get; set; }
    public string Text { get; set; } = "";
    public string? Bemerkung { get; set; }
    public Guid Vorgang { get; set; }
    public bool Storniert { get; set; }
    public int ErstelltVonId { get; set; }
    public DateTime ErstelltAm { get; set; }
}

public class Regelquittierung
{
    public int Id { get; set; }
    public int MitarbeiterId { get; set; }
    public DateOnly Datum { get; set; }
    public string Regelcode { get; set; } = "";
    public DateTime QuittiertAm { get; set; }
}

public class Benachrichtigung
{
    public int Id { get; set; }
    public int MitarbeiterId { get; set; }
    public string Titel { get; set; } = "";
    public string Text { get; set; } = "";
    public string? Link { get; set; }
    public DateTime ErstelltAm { get; set; }
    public bool Gelesen { get; set; }
}
