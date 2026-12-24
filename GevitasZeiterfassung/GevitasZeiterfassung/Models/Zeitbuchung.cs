namespace GevitasZeiterfassung.Models;

public class Zeitbuchung
{
    public int Id { get; set; }
    public int MitarbeiterId { get; set; }
    public Mitarbeiter Mitarbeiter { get; set; } = null!;

    /// <summary>Tag, an dem die Arbeit begonnen hat.</summary>
    public DateOnly Datum { get; set; }

    public TimeOnly Beginn { get; set; }

    /// <summary>Null, solange noch nicht ausgestempelt wurde, und immer bei „Krank untertägig“.</summary>
    public TimeOnly? Ende { get; set; }

    public BuchungsArt Art { get; set; }

    /// <summary>Beginn nicht gestempelt, sondern eingetippt. Die Seiten zeigen solche Zeiten in einer anderen Farbe.</summary>
    public bool BeginnVonHand { get; set; }
    public bool EndeVonHand { get; set; }
    public DateTime GeaendertAm { get; set; }
    public bool ErinnerungGesendet { get; set; }

    public DateTime Start => Datum.ToDateTime(Beginn);

    /// <summary>Nachtschicht: Das Ende liegt am Tag nach <see cref="Datum"/>.</summary>
    public bool EndetAmFolgetag => Ende < Beginn;

    /// <summary>Eingestempelt und noch nicht so lange her, dass das Ausstempeln vergessen wurde.</summary>
    public bool Laeuft(DateTime jetzt, TimeSpan maximaleSchicht) =>
        Ende is null && Art != BuchungsArt.KrankUntertaegig && Start <= jetzt && jetzt - Start < maximaleSchicht;
}
