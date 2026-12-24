using System.ComponentModel.DataAnnotations;

namespace GevitasZeiterfassung.Models;

public class Mitarbeiter
{
    public int Id { get; set; }

    [MaxLength(50)]
    public required string Personalnummer { get; set; }

    [MaxLength(100)]
    public required string Nachname { get; set; }

    [MaxLength(100)]
    public required string Vorname { get; set; }

    [MaxLength(100)]
    public string? Abteilung { get; set; }

    public Rolle Rolle { get; set; }

    /// <summary>Disziplinarische Führungskraft, automatisch Genehmiger aller Anträge.</summary>
    public int? VorgesetzterId { get; set; }
    public Mitarbeiter? Vorgesetzter { get; set; }

    /// <summary>Von der Personalabteilung hinterlegte Vertretung für die Genehmigung.</summary>
    public int? AbweichenderGenehmigerId { get; set; }
    public Mitarbeiter? AbweichenderGenehmiger { get; set; }

    public int SollMinutenProTag { get; set; } = 480;
    public int Jahresurlaub { get; set; } = 30;

    /// <summary>
    /// Urlaubstage, die am Tag <see cref="Erfassungsbeginn"/> für dieses Jahr noch übrig waren.
    /// Null, wenn in dem Jahr der volle Anspruch gilt und alle Urlaubstage hier eingetragen sind.
    /// </summary>
    public int? ResturlaubZuBeginn { get; set; }

    public DateOnly Eintrittsdatum { get; set; }

    /// <summary>Ab diesem Tag zählen Sollzeit und Konten, damit für die Zeit davor kein Minus entsteht.</summary>
    public DateOnly ErfassungAb { get; set; }

    /// <summary>Ausgeschiedene behalten ihre Zeiten, können sich aber nicht mehr anmelden.</summary>
    public bool Aktiv { get; set; } = true;

    /// <summary>Passwort-Hash, niemals Klartext.</summary>
    [MaxLength(500)]
    public string PasswortHash { get; set; } = "";

    /// <summary>Beim nächsten Anmelden muss ein eigenes Passwort gesetzt werden.</summary>
    public bool PasswortAendern { get; set; }

    [MaxLength(254)]
    public string? Email { get; set; }

    /// <summary>Per E-Mail erinnern, wenn das Ausstempeln vergessen wurde.</summary>
    public bool ErinnerungAktiv { get; set; } = true;

    /// <summary>Sichtbare Bereiche des Dashboards, durch Komma getrennt (null = Standard).</summary>
    [MaxLength(200)]
    public string? DashboardKacheln { get; set; }

    public DateOnly Erfassungsbeginn => ErfassungAb > Eintrittsdatum ? ErfassungAb : Eintrittsdatum;
    public string AnzeigeName => $"{Nachname}, {Vorname}";
    public string VollerName => $"{Vorname} {Nachname}";
}
