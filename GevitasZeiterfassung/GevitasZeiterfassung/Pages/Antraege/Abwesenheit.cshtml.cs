using GevitasZeiterfassung.Models;
using GevitasZeiterfassung.Services;
using Microsoft.AspNetCore.Mvc;

namespace GevitasZeiterfassung.Pages.Antraege;

public class AbwesenheitModel(
    MitarbeiterService mitarbeiter, AntragsService antraege, KalenderService kalender, UrlaubService urlaub, Uhr uhr) : PersonSeite(mitarbeiter)
{
    [BindProperty(SupportsGet = true)]
    public DateOnly? Von { get; set; }

    [BindProperty(SupportsGet = true)]
    public DateOnly? Bis { get; set; }

    [BindProperty]
    public string? Art { get; set; }

    [BindProperty]
    public string? Bemerkung { get; set; }

    public IReadOnlyList<Abwesenheitsart> Arten { get; private set; } = [];
    public UrlaubsUebersicht Urlaub { get; private set; } = null!;
    public string Genehmiger { get; private set; } = "";

    public async Task<IActionResult> OnGetAsync()
    {
        if (!await PersonLadenAsync(Rolle.Personal))
        {
            return Forbid();
        }

        Von ??= uhr.Heute;
        Bis ??= Von;
        await LadenAsync();
        return Page();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        if (!await PersonLadenAsync(Rolle.Personal))
        {
            return Forbid();
        }

        // Die Personalabteilung trägt für andere direkt ein; die eigene Abwesenheit beantragt auch sie.
        var ergebnis = Von is { Year: > 2000 and < 2100 } von && Bis is { Year: > 2000 and < 2100 } bis
            ? await antraege.AbwesenheitBeantragenAsync(Person.Id, von, bis, Art, Bemerkung, durchPersonal: !IstSelbst)
            : Ergebnis.Fehler("Bitte gib Beginn und Ende an.");
        if (!ergebnis.Erfolg)
        {
            ModelState.Clear();
            ModelState.AddModelError("", ergebnis.Meldung);
            await LadenAsync();
            return Page();
        }

        this.Melden(ergebnis);
        return RedirectToPage("/Zeitwirtschaft/Kalender", new { monat = Format.MonatIso(Von!.Value), ma = Fremd });
    }

    private async Task LadenAsync()
    {
        Arten = await kalender.ArtenAsync(fuerPersonal: !IstSelbst);
        Urlaub = await urlaub.UebersichtAsync(Person.Id);
        Genehmiger = await antraege.GenehmigerNameAsync(Person);
    }
}
