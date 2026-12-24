using GevitasZeiterfassung.Models;
using GevitasZeiterfassung.Services;
using Microsoft.AspNetCore.Mvc;

namespace GevitasZeiterfassung.Pages.Antraege;

public class LoeschenModel(MitarbeiterService mitarbeiter, AntragsService antraege, KalenderService kalender) : PersonSeite(mitarbeiter)
{
    [BindProperty(SupportsGet = true)]
    public int Id { get; set; }

    [BindProperty(SupportsGet = true)]
    public DateOnly? Von { get; set; }

    [BindProperty(SupportsGet = true)]
    public DateOnly? Bis { get; set; }

    public Abwesenheit Abwesenheit { get; private set; } = null!;

    public async Task<IActionResult> OnGetAsync()
    {
        if (!await PersonLadenAsync(Rolle.Personal))
        {
            return Forbid();
        }

        if (await kalender.AbwesenheitAsync(Person.Id, Id) is not { } abwesenheit)
        {
            return NotFound();
        }

        Abwesenheit = abwesenheit;

        // Aus dem Kalender kommt der angeklickte Zeitraum, der auch über den Eintrag hinausgehen kann.
        Von = Von is { } von && abwesenheit.Umfasst(von) ? von : abwesenheit.Von;
        Bis = Bis is { } bis && abwesenheit.Umfasst(bis) && bis >= Von ? bis : abwesenheit.Bis;
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(string? bemerkung)
    {
        if (!await PersonLadenAsync(Rolle.Personal))
        {
            return Forbid();
        }

        this.Melden(await antraege.AbwesenheitLoeschenAsync(Person.Id, Id, Von ?? default, Bis ?? default, bemerkung, durchPersonal: !IstSelbst));
        return RedirectToPage("/Zeitwirtschaft/Kalender", new { monat = Von is { } von ? Format.MonatIso(von) : null, ma = Fremd });
    }
}
