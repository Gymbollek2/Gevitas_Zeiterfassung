namespace GevitasZeiterfassung.Pages;

/// <summary>Daten für das Wochendiagramm (_Woche.cshtml): sieben Tage ab Montag, Arbeitszeit in Minuten.</summary>
public record WocheModel(IReadOnlyList<(DateOnly Datum, int Arbeitszeit)> Tage, DateOnly Heute, int Sollzeit)
{
    public int Summe => Tage.Sum(t => t.Arbeitszeit);
}
