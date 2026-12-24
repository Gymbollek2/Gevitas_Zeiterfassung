using GevitasZeiterfassung.Data;
using GevitasZeiterfassung.Models;
using GevitasZeiterfassung.Services;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace GevitasZeiterfassung.Pages;

/// <summary>Die eigenen Stammdaten zum Nachsehen; ändern kann sie nur die Personalabteilung.</summary>
public class MeineDatenModel(ApplicationDbContext db, MitarbeiterService mitarbeiter) : PageModel
{
    public Mitarbeiter Person { get; private set; } = null!;
    public IReadOnlyList<Mitarbeiter> Team { get; private set; } = [];

    public async Task OnGetAsync()
    {
        var id = User.GetUserId();
        Person = await db.Mitarbeiter.AsNoTracking()
            .Include(m => m.Vorgesetzter)
            .Include(m => m.AbweichenderGenehmiger)
            .SingleAsync(m => m.Id == id);
        Team = await mitarbeiter.UnterstellteAsync(id);
    }
}
