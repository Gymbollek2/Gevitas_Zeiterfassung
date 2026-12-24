using GevitasZeiterfassung.Models;
using GevitasZeiterfassung.Services;
using Microsoft.AspNetCore.Mvc;

namespace GevitasZeiterfassung.Pages.Zeitwirtschaft;

public class JahreskalenderModel(MitarbeiterService mitarbeiter, KalenderService kalender, UrlaubService urlaub, Uhr uhr) : PersonSeite(mitarbeiter)
{
    [BindProperty(SupportsGet = true)]
    public int? Jahr { get; set; }

    public DateOnly Heute { get; } = uhr.Heute;
    public IReadOnlyList<IGrouping<int, KalenderTag>> Monate { get; private set; } = [];
    public UrlaubsUebersicht Urlaub { get; private set; } = null!;

    public async Task<IActionResult> OnGetAsync()
    {
        if (!await PersonLadenAsync(Rolle.Personal))
        {
            return Forbid();
        }

        var jahr = Jahr is > 2000 and < 2100 ? Jahr.Value : Heute.Year;
        Jahr = jahr;
        Monate = (await kalender.TageAsync(Person.Id, new DateOnly(jahr, 1, 1), new DateOnly(jahr, 12, 31))).GroupBy(t => t.Datum.Month).ToList();
        Urlaub = await urlaub.UebersichtAsync(Person.Id, jahr);
        return Page();
    }
}
