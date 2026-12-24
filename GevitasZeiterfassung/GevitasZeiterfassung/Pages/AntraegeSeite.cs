using GevitasZeiterfassung.Models;
using GevitasZeiterfassung.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace GevitasZeiterfassung.Pages;

/// <summary>Gemeinsames der beiden Antragslisten: eigene Anträge und die, über die man entscheidet.</summary>
public abstract class AntraegeSeite(AntragsService antraege, Uhr uhr) : PageModel
{
    [BindProperty(SupportsGet = true)]
    public AntragsFilter Filter { get; set; }

    /// <summary>Erledigte Anträge erscheinen ab diesem Monat.</summary>
    [BindProperty(SupportsGet = true)]
    public string? Ab { get; set; }

    public DateOnly AbMonat => Ab.MonatOder(uhr.Heute.AddMonths(-2));
    public IReadOnlyList<Antrag> Antraege { get; protected set; } = [];
    public int AnzahlZuGenehmigen { get; private set; }

    protected AntragsService Service => antraege;

    protected async Task AnzahlLadenAsync() => AnzahlZuGenehmigen = await antraege.AnzahlZuGenehmigenAsync(User.GetUserId(), User.GetRolle());

    protected RedirectToPageResult Zurueck(Ergebnis ergebnis)
    {
        this.Melden(ergebnis);
        return RedirectToPage(new { filter = Filter, ab = Ab });
    }
}
