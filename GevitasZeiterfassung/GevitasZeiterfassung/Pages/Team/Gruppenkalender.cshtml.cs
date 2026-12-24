using GevitasZeiterfassung.Models;
using GevitasZeiterfassung.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace GevitasZeiterfassung.Pages.Team;

public record GruppenkalenderZeile(Mitarbeiter Person, IReadOnlyList<AbwesenheitsStatus?> Tage);

/// <summary>Wer ist wann weg? Die Gründe gehen das Team nichts an und verlassen deshalb den Server nicht.</summary>
public class GruppenkalenderModel(MitarbeiterService mitarbeiter, KalenderService kalender, Arbeitstagkalender arbeitstage, Uhr uhr) : PageModel
{
    [BindProperty(SupportsGet = true)]
    public string? Monat { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? Abteilung { get; set; }

    public DateOnly Heute { get; } = uhr.Heute;
    public DateOnly Monatsbeginn { get; private set; }
    public IReadOnlyList<(DateOnly Datum, bool Frei)> Tage { get; private set; } = [];
    public IReadOnlyList<GruppenkalenderZeile> Zeilen { get; private set; } = [];
    public IReadOnlyList<string> Abteilungen { get; private set; } = [];

    public async Task OnGetAsync()
    {
        Monatsbeginn = Monat.MonatOder(Heute);
        Tage = Enumerable.Range(0, DateTime.DaysInMonth(Monatsbeginn.Year, Monatsbeginn.Month))
            .Select(i => Monatsbeginn.AddDays(i))
            .Select(d => (d, !arbeitstage.IstArbeitstag(d)))
            .ToList();

        var personen = await mitarbeiter.SichtbareAsync(User.GetUserId(), User.GetRolle());
        Abteilungen = personen.Select(p => p.Abteilung).OfType<string>().Distinct().Order().ToList();
        personen = personen.Where(p => string.IsNullOrEmpty(Abteilung) || p.Abteilung == Abteilung).ToList();

        var abwesenheiten = (await kalender.AbwesenheitenAsync(personen.Select(p => p.Id).ToList(), Monatsbeginn, Tage[^1].Datum)).ToLookup(a => a.MitarbeiterId);
        Zeilen = personen
            .Select(p => new GruppenkalenderZeile(p, Tage.Select(t => abwesenheiten[p.Id].FirstOrDefault(a => a.Umfasst(t.Datum))?.Status).ToList()))
            .ToList();
    }
}
