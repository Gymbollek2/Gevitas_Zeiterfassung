using System.Globalization;
using GevitasZeiterfassung.Models;

namespace GevitasZeiterfassung.Options;

/// <summary>Die Regeln der Zeiterfassung. Alle Werte lassen sich in appsettings.json ändern.</summary>
public class ZeiterfassungOptions
{
    public const string Section = "Zeiterfassung";

    /// <summary>Azure-Server laufen in UTC, gestempelt wird aber in dieser Zeitzone.</summary>
    public string Zeitzone { get; set; } = "Europe/Berlin";

    /// <summary>Vorgabe für neue Mitarbeiter, je Person änderbar.</summary>
    public TimeSpan SollzeitProTag { get; set; } = TimeSpan.FromHours(8);

    /// <summary>Arbeitstage der Woche mit englischem Namen; leer bedeutet Montag bis Freitag.</summary>
    public List<DayOfWeek> Arbeitstage { get; set; } = [];

    /// <summary>Danach gilt ein offener Eintrag als vergessen und blockiert kein neues "Kommen" mehr.</summary>
    public TimeSpan MaximaleSchicht { get; set; } = TimeSpan.FromHours(16);

    /// <summary>So lange nach dem Einstempeln wird an das Ausstempeln erinnert.</summary>
    public TimeSpan ErinnerungNach { get; set; } = TimeSpan.FromHours(10);

    public RahmenarbeitszeitOptions Rahmenarbeitszeit { get; set; } = new();

    /// <summary>Darüber wird die tägliche Arbeitszeit ohne Freigabe gekappt.</summary>
    public int MaxArbeitszeitMinuten { get; set; } = 600;

    public PausenOptions Pausen { get; set; } = new();

    /// <summary>So viele Tage rückwirkend dürfen Mitarbeiter ihre Zeiten selbst erfassen.</summary>
    public int MaxRueckwirkendeTage { get; set; } = 9;

    /// <summary>Mindestruhezeit zwischen zwei Arbeitstagen (Arbeitszeitgesetz: 11 Stunden).</summary>
    public int MinRuhezeitMinuten { get; set; } = 660;

    public SaldoOptions Saldo { get; set; } = new();
    public UrlaubOptions Urlaub { get; set; } = new();

    /// <summary>Arbeitsfreie Feiertage, Schlüssel siehe FeiertagsService.</summary>
    public List<string> Feiertage { get; set; } = [];

    public List<AbwesenheitsartOptions> Abwesenheitsarten { get; set; } = [];

    /// <summary>Gelesene Benachrichtigungen werden nach dieser Zeit gelöscht.</summary>
    public int BenachrichtigungenAufbewahrenTage { get; set; } = 180;

    public SupportOptions Support { get; set; } = new();
}

public class RahmenarbeitszeitOptions
{
    public string Beginn { get; set; } = "06:00";
    public string Ende { get; set; } = "20:00";

    public TimeOnly BeginnZeit => TimeOnly.ParseExact(Beginn, "HH:mm", CultureInfo.InvariantCulture);
    public TimeOnly EndeZeit => TimeOnly.ParseExact(Ende, "HH:mm", CultureInfo.InvariantCulture);
}

public class PausenOptions
{
    /// <summary>Eine Unterbrechung zählt erst ab dieser Dauer als Ruhepause.</summary>
    public int MinPauseMinuten { get; set; } = 15;
    public int Schwelle1Minuten { get; set; } = 360;
    public int Pause1Minuten { get; set; } = 30;
    public int Schwelle2Minuten { get; set; } = 540;
    public int Pause2Minuten { get; set; } = 45;

    /// <summary>Länger als diese Dauer darf ohne Pause nicht am Stück gearbeitet werden.</summary>
    public int MaxBlockOhnePauseMinuten { get; set; } = 360;
    public int BlockPauseMinuten { get; set; } = 15;
}

public class SaldoOptions
{
    public int UntergrenzeMinuten { get; set; } = -2400;
    public int ObergrenzeMinuten { get; set; } = 4800;

    /// <summary>Saldo-Ampel: ab diesem Betrag (positiv oder negativ) gelb.</summary>
    public int AmpelGelbAbMinuten { get; set; } = 1200;

    /// <summary>Saldo-Ampel: ab diesem Betrag (positiv oder negativ) rot.</summary>
    public int AmpelRotAbMinuten { get; set; } = 2400;
}

public class UrlaubOptions
{
    public int StandardJahresurlaub { get; set; } = 30;

    /// <summary>Resturlaub des Vorjahres verfällt nach diesem Tag (Format MM-TT).</summary>
    public string Verfall { get; set; } = "03-31";

    /// <summary>Verfallstag bei genehmigter Übertragung (Format MM-TT).</summary>
    public string VerlaengerterVerfall { get; set; } = "05-31";

    /// <summary>Zeitraum, in dem die Übertragung beantragt werden kann (Format MM-TT).</summary>
    public string UebertragAntragVon { get; set; } = "01-01";
    public string UebertragAntragBis { get; set; } = "03-01";

    public static DateOnly Datum(int jahr, string monatTag)
    {
        var teile = monatTag.Split('-');
        return new DateOnly(jahr, int.Parse(teile[0], CultureInfo.InvariantCulture), int.Parse(teile[1], CultureInfo.InvariantCulture));
    }
}

public class AbwesenheitsartOptions
{
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string Farbe { get; set; } = "grau";

    public AbwesenheitsWirkung Wirkung { get; set; }

    public bool ZaehltAlsUrlaub { get; set; }
    public int? MaxKalendertage { get; set; }
    public bool NachweisErforderlich { get; set; }
    public bool NurPersonal { get; set; }
    public string? UmbuchenNach { get; set; }
}

public class SupportOptions
{
    public string PersonalabteilungEmail { get; set; } = "personalabteilung@gevitas.de";
    public string ItSupportHinweis { get; set; } = "Bei technischen Problemen bitte ein Ticket bei der IT erstellen (Kategorie: Software/Zeiterfassung).";
}
