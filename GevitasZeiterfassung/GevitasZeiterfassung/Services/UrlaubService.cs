using GevitasZeiterfassung.Data;
using GevitasZeiterfassung.Models;
using GevitasZeiterfassung.Options;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace GevitasZeiterfassung.Services;

/// <summary>Lädt die Urlaubsdaten aus der Datenbank und rechnet mit dem <see cref="UrlaubsRechner"/>.</summary>
public class UrlaubService(ApplicationDbContext db, Arbeitstagkalender kalender, Uhr uhr, IOptions<ZeiterfassungOptions> optionen)
{
    private readonly UrlaubOptions _optionen = optionen.Value.Urlaub;

    public async Task<UrlaubsUebersicht> UebersichtAsync(int mitarbeiterId, int? jahr = null)
    {
        var (mitarbeiter, tage, verlaengert) = await LadenAsync(mitarbeiterId);
        return UrlaubsRechner.Berechnen(mitarbeiter, tage, verlaengert, _optionen,
            jahr ?? uhr.Heute.Year, uhr.Heute);
    }

    /// <summary>Prüft, ob für den Zeitraum genügend Urlaub vorhanden ist. Liefert null, wenn ja, sonst die Fehlermeldung.</summary>
    public async Task<string?> PruefenAsync(int mitarbeiterId, DateOnly von, DateOnly bis)
    {
        var (mitarbeiter, tage, verlaengert) = await LadenAsync(mitarbeiterId);
        var neu = UrlaubstageImZeitraum(mitarbeiter, von, bis);
        var alle = tage.Concat(neu).ToList();

        foreach (var jahr in neu.Select(t => t.Year).Distinct())
        {
            var uebersicht = UrlaubsRechner.Berechnen(mitarbeiter, alle, verlaengert, _optionen,
                jahr, new DateOnly(jahr, 1, 1).AddDays(-1));

            // Verfügbar sind der Jahresanspruch und – bis zum Verfall – der Übertrag aus dem Vorjahr
            var verfuegbar = uebersicht.Anspruch + uebersicht.Uebertrag;
            var benoetigt = alle.Count(t => t.Year == jahr);
            if (uebersicht.ResturlaubPlan < 0 || benoetigt > verfuegbar)
            {
                return $"Dein Urlaub reicht nicht: Für {jahr} brauchst du {benoetigt} Tage, verfügbar sind {Zeitformat.Tage(verfuegbar)}. Resturlaub aus dem Vorjahr verfällt nach dem {Zeitformat.Datum(uebersicht.Verfall)}.";
            }
        }

        return null;
    }

    public List<DateOnly> UrlaubstageImZeitraum(Mitarbeiter mitarbeiter, DateOnly von, DateOnly bis)
    {
        var tage = new List<DateOnly>();
        for (var d = von; d <= bis; d = d.AddDays(1))
        {
            if (kalender.SollMinuten(mitarbeiter, d) > 0)
            {
                tage.Add(d);
            }
        }

        return tage;
    }

    private async Task<(Mitarbeiter Mitarbeiter, List<DateOnly> Tage, HashSet<int> Verlaengert)> LadenAsync(int mitarbeiterId)
    {
        var mitarbeiter = await db.Mitarbeiter.AsNoTracking().FirstAsync(m => m.Id == mitarbeiterId);
        var abwesenheiten = await db.Abwesenheiten.AsNoTracking()
            .Where(a => a.MitarbeiterId == mitarbeiterId
                        && a.Art!.ZaehltAlsUrlaub
                        && (a.Status == AbwesenheitsStatus.Beantragt || a.Status == AbwesenheitsStatus.Genehmigt))
            .ToListAsync();
        var tage = abwesenheiten.SelectMany(a => UrlaubstageImZeitraum(mitarbeiter, a.Von, a.Bis)).ToList();

        var verlaengert = (await db.Antraege.AsNoTracking()
                .Where(a => a.AntragstellerId == mitarbeiterId && a.Art == AntragsArt.UrlaubsUebertrag && a.Status == AntragsStatus.Genehmigt)
                .Select(a => a.Von)
                .ToListAsync())
            .Select(d => d.Year)
            .ToHashSet();

        return (mitarbeiter, tage, verlaengert);
    }
}
