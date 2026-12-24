using GevitasZeiterfassung.Data;
using GevitasZeiterfassung.Models;
using Microsoft.EntityFrameworkCore;

namespace GevitasZeiterfassung.Services;

public record KalenderTag(DateOnly Datum, bool IstArbeitstag, string? Feiertag, Abwesenheit? Abwesenheit);

/// <summary>Liefert Abwesenheiten und Feiertage für Monats-, Jahres- und Gruppenkalender.</summary>
public class KalenderService(ApplicationDbContext db, Arbeitstagkalender kalender)
{
    public async Task<List<Abwesenheit>> AbwesenheitenAsync(IReadOnlyCollection<int> mitarbeiterIds, DateOnly von, DateOnly bis) =>
        await db.Abwesenheiten.AsNoTracking()
            .Include(a => a.Art)
            .Where(a => mitarbeiterIds.Contains(a.MitarbeiterId)
                        && a.Bis >= von && a.Von <= bis
                        && (a.Status == AbwesenheitsStatus.Beantragt || a.Status == AbwesenheitsStatus.Genehmigt))
            .OrderBy(a => a.Von)
            .ToListAsync();

    /// <summary>Eine beantragte oder genehmigte Abwesenheit dieser Person.</summary>
    public Task<Abwesenheit?> AbwesenheitAsync(int mitarbeiterId, int id) =>
        db.Abwesenheiten.AsNoTracking()
            .Include(a => a.Art)
            .SingleOrDefaultAsync(a => a.Id == id && a.MitarbeiterId == mitarbeiterId
                && (a.Status == AbwesenheitsStatus.Beantragt || a.Status == AbwesenheitsStatus.Genehmigt));

    public async Task<List<KalenderTag>> TageAsync(int mitarbeiterId, DateOnly von, DateOnly bis)
    {
        var abwesenheiten = await AbwesenheitenAsync([mitarbeiterId], von, bis);
        var tage = new List<KalenderTag>();
        for (var d = von; d <= bis; d = d.AddDays(1))
        {
            tage.Add(new KalenderTag(d, kalender.IstArbeitstag(d), kalender.Feiertag(d), abwesenheiten.FirstOrDefault(a => a.Umfasst(d))));
        }

        return tage;
    }

    public Task<List<Abwesenheitsart>> ArtenAsync(bool fuerPersonal) =>
        db.Abwesenheitsarten.AsNoTracking().Where(a => a.Aktiv && (fuerPersonal || !a.NurPersonal)).OrderBy(a => a.Sortierung).ToListAsync();
}
