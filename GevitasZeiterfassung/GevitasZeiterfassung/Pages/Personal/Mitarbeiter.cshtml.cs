using GevitasZeiterfassung.Data;
using GevitasZeiterfassung.Models;
using GevitasZeiterfassung.Options;
using GevitasZeiterfassung.Services;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace GevitasZeiterfassung.Pages.Personal;

public class MitarbeiterModel(ApplicationDbContext db, Uhr uhr, IOptions<ZeiterfassungOptions> options) : PageModel
{
    public IReadOnlyList<(Mitarbeiter Person, bool IstDa)> Mitarbeiter { get; private set; } = [];

    public async Task OnGetAsync()
    {
        var gestern = uhr.Heute.AddDays(-1);
        var offene = await db.Zeitbuchungen.AsNoTracking().Where(b => b.Ende == null && b.Datum >= gestern).ToListAsync();
        var anwesend = offene.Where(b => b.Laeuft(uhr.Jetzt, options.Value.MaximaleSchicht)).Select(b => b.MitarbeiterId).ToHashSet();

        var personen = await db.Mitarbeiter.AsNoTracking().Include(m => m.Vorgesetzter)
            .OrderByDescending(m => m.Aktiv).ThenBy(m => m.Nachname).ThenBy(m => m.Vorname).ToListAsync();
        Mitarbeiter = personen.Select(p => (p, anwesend.Contains(p.Id))).ToList();
    }
}
