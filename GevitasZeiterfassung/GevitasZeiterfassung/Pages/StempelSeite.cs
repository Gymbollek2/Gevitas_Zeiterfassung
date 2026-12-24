using GevitasZeiterfassung.Models;
using GevitasZeiterfassung.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace GevitasZeiterfassung.Pages;

/// <summary>Daten für die Stempeluhr (_Stempeluhr.cshtml).</summary>
/// <param name="Tag">Der laufende Tag; während einer Nachtschicht der, an dem sie begonnen hat.</param>
/// <param name="Prognose">Siehe <see cref="KontenService.Prognose"/>.</param>
/// <param name="Aktionen">Weitere Knöpfe neben Kommen und Gehen.</param>
/// <param name="Geschafft">Gerade ausgestempelt und dabei die Sollzeit erreicht.</param>
public record StempeluhrModel(
    DateTime Jetzt, Zeitbuchung? Offen, TagesAuswertung Tag, IReadOnlyList<(int Nach, int Wert)> Prognose,
    IReadOnlyList<TerminalAktion> Aktionen, bool Geschafft)
{
    /// <summary>Minuten, bis die Sollzeit erreicht ist, einschließlich fehlender Pausen. Null, wenn das heute nicht mehr klappt.</summary>
    public int? MinutenBisSoll
    {
        get
        {
            var soll = Tag.Ergebnis.SollMinuten;
            for (var i = 1; i < Prognose.Count; i++)
            {
                var (nach, wert) = Prognose[i - 1];
                if (Prognose[i].Wert >= soll && Prognose[i].Wert > wert)
                {
                    return nach + (soll - wert) * (Prognose[i].Nach - nach) / (Prognose[i].Wert - wert);
                }
            }

            return null;
        }
    }
}

/// <summary>Gemeinsames von Dashboard und Terminal.</summary>
public abstract class StempelSeite(BuchungsService buchungen, KontenService konten, Uhr uhr) : PageModel
{
    protected BuchungsService Buchungen => buchungen;
    protected Uhr Uhr => uhr;

    public StempeluhrModel Stempeluhr { get; private set; } = null!;

    /// <summary>Die Tage von Montag bis Sonntag, bei einer Nachtschicht in den Montag auch der Sonntag davor.</summary>
    protected IReadOnlyList<TagesAuswertung> Tage { get; private set; } = [];

    public async Task<IActionResult> OnPostStempelnAsync(TerminalAktion aktion)
    {
        var ergebnis = await buchungen.TerminalAsync(User.GetUserId(), aktion);
        this.Melden(ergebnis);
        TempData["Ausgestempelt"] = ergebnis.Erfolg && aktion == TerminalAktion.Gehen;
        return RedirectToPage();
    }

    protected async Task StempeluhrLadenAsync(bool mitKrank, bool mitWegezeit, bool mitWechsel)
    {
        var id = User.GetUserId();
        var heute = uhr.Heute;
        var montag = heute.AddDays(-((int)heute.DayOfWeek + 6) % 7);
        var offen = await buchungen.OffeneBuchungAsync(id);
        Tage = await konten.AuswertenAsync(id, offen?.Datum < montag ? offen.Datum : montag, montag.AddDays(6));

        var tag = Tage.Single(t => t.Datum == (offen?.Datum ?? heute));
        var heuteGebucht = Tage.Single(t => t.Datum == heute).Buchungen;
        var krank = heuteGebucht.Any(b => b.Art == BuchungsArt.KrankUntertaegig);

        List<TerminalAktion> aktionen = [];
        if (mitWechsel && offen is not null)
        {
            aktionen.Add(TerminalAktion.Aendern);
        }

        if (mitWegezeit && !krank)
        {
            aktionen.Add(offen?.Art == BuchungsArt.Wegezeit ? TerminalAktion.WegezeitGehen : TerminalAktion.WegezeitKommen);
        }

        if (mitKrank && !krank && (offen is not null || heuteGebucht.Count > 0))
        {
            aktionen.Add(TerminalAktion.KrankUntertaegig);
        }

        var geschafft = TempData["Ausgestempelt"] is true && tag.Ergebnis.SollMinuten > 0 && tag.Ergebnis.SaldoDelta >= 0;
        Stempeluhr = new StempeluhrModel(uhr.Jetzt, offen, tag, konten.Prognose(tag), aktionen, geschafft);
    }
}
