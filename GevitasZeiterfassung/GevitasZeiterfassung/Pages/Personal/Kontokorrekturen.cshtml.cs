using GevitasZeiterfassung.Models;
using GevitasZeiterfassung.Services;
using Microsoft.AspNetCore.Mvc;

namespace GevitasZeiterfassung.Pages.Personal;

/// <summary>Kontostände anpassen, zum Beispiel Zuschläge zum Monatsabschluss, und fehlerhafte Umbuchungen rückgängig machen.</summary>
public class KontokorrekturenModel(
    MitarbeiterService mitarbeiter, KontenService konten, KontobuchungService kontobuchungen, Uhr uhr) : PersonSeite(mitarbeiter)
{
    public DateOnly Heute { get; } = uhr.Heute;
    public TagesAuswertung Stand { get; private set; } = null!;
    public IReadOnlyList<Kontobuchung> Buchungen { get; private set; } = [];

    public async Task<IActionResult> OnGetAsync()
    {
        if (!await PersonLadenAsync(Rolle.Personal))
        {
            return NotFound();
        }

        Stand = await konten.HeuteAsync(Person.Id);
        Buchungen = await kontobuchungen.ListeAsync(Person.Id);
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(Konto konto, string? stunden, DateOnly datum, string? bemerkung)
    {
        if (!await PersonLadenAsync(Rolle.Personal))
        {
            return NotFound();
        }

        this.Melden(IstSelbst
            ? Ergebnis.Fehler("Dein eigenes Konto muss jemand anderes korrigieren.")
            : ModelState.IsValid && datum.Year is > 2000 and < 2100
                ? await kontobuchungen.KorrigierenAsync(Person.Id, konto, stunden, datum, bemerkung, User.GetUserId())
                : Ergebnis.Fehler("Bitte prüfe das Datum."));
        return RedirectToPage(new { ma = Fremd });
    }

    public async Task<IActionResult> OnPostStornierenAsync(Guid vorgang)
    {
        if (!await PersonLadenAsync(Rolle.Personal))
        {
            return NotFound();
        }

        this.Melden(IstSelbst
            ? Ergebnis.Fehler("Deine eigenen Buchungen muss jemand anderes stornieren.")
            : await kontobuchungen.StornierenAsync(Person.Id, vorgang));
        return RedirectToPage(new { ma = Fremd });
    }
}
