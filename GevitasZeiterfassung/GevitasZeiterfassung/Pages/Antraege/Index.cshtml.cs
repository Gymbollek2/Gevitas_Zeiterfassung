using GevitasZeiterfassung.Services;
using Microsoft.AspNetCore.Mvc;

namespace GevitasZeiterfassung.Pages.Antraege;

public class IndexModel(AntragsService antraege, Uhr uhr) : AntraegeSeite(antraege, uhr)
{
    public async Task OnGetAsync()
    {
        Antraege = await Service.EigeneAsync(User.GetUserId(), Filter, AbMonat);
        await AnzahlLadenAsync();
    }

    public async Task<IActionResult> OnPostZurueckziehenAsync(int id) => Zurueck(await Service.ZurueckziehenAsync(User.GetUserId(), id));
}
