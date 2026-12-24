using GevitasZeiterfassung.Models;
using GevitasZeiterfassung.Services;
using Microsoft.AspNetCore.Mvc;

namespace GevitasZeiterfassung.Pages.Zeitwirtschaft;

public class KalenderModel(MitarbeiterService mitarbeiter, KalenderService kalender, AntragsService antraege, Uhr uhr) : PersonSeite(mitarbeiter)
{
    [BindProperty(SupportsGet = true)]
    public string? Monat { get; set; }

    public DateOnly Heute { get; } = uhr.Heute;
    public DateOnly Monatsbeginn { get; private set; }
    public IReadOnlyList<KalenderTag> Tage { get; private set; } = [];

    public IEnumerable<Abwesenheit> Abwesenheiten => Tage.Select(t => t.Abwesenheit).OfType<Abwesenheit>().DistinctBy(a => a.Id);

    public async Task<IActionResult> OnGetAsync()
    {
        if (!await PersonLadenAsync(Rolle.Personal))
        {
            return Forbid();
        }

        Monatsbeginn = Monat.MonatOder(Heute);
        Tage = await kalender.TageAsync(Person.Id, Monatsbeginn, Monatsbeginn.AddMonths(1).AddDays(-1));
        return Page();
    }

    /// <summary>Nur für die Personalabteilung: „Krank mit eAU“ wird zu „Krank mit Attest“.</summary>
    public async Task<IActionResult> OnPostUmbuchenAsync(int id)
    {
        if (!User.Mindestens(Rolle.Personal))
        {
            return Forbid();
        }

        this.Melden(await antraege.UmbuchenAsync(id));
        return RedirectToPage(new { monat = Monat, ma = Ma });
    }
}
