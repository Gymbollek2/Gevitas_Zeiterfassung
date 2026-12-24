using GevitasZeiterfassung.Services;
using Microsoft.AspNetCore.Mvc;

namespace GevitasZeiterfassung.Pages.Team;

public class GenehmigenModel(AntragsService antraege, Uhr uhr) : AntraegeSeite(antraege, uhr)
{
    public async Task OnGetAsync()
    {
        Antraege = await Service.ZuGenehmigendeAsync(User.GetUserId(), User.GetRolle(), Filter, AbMonat);
        await AnzahlLadenAsync();
    }

    public async Task<IActionResult> OnPostAsync(int id, bool genehmigen, string? bemerkung) =>
        Zurueck(await Service.EntscheidenAsync(User.GetUserId(), User.GetRolle(), id, genehmigen, bemerkung));
}
