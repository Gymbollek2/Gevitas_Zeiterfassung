using GevitasZeiterfassung.Models;
using GevitasZeiterfassung.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace GevitasZeiterfassung.Pages.Personal;

/// <summary>Ein Tag, alle Personen: Übersicht und gemeinsames Nachbuchen, zum Beispiel nach einer Schulung.</summary>
public class GruppenkorrekturenModel(MitarbeiterService mitarbeiter, KontenService konten, BuchungsService buchungen, Uhr uhr) : PageModel
{
    [BindProperty(SupportsGet = true)]
    public DateOnly? Tag { get; set; }

    public DateOnly Heute { get; } = uhr.Heute;
    public DateOnly Datum => Tag is { Year: > 2000 } tag && tag <= Heute ? tag : Heute;
    public IReadOnlyList<(Mitarbeiter Person, TagesAuswertung Tag)> Zeilen { get; private set; } = [];

    public async Task OnGetAsync()
    {
        var personen = await mitarbeiter.AktiveAsync();
        var tage = await konten.AuswertenAsync(personen.Select(p => p.Id).ToList(), Datum, Datum);
        Zeilen = personen.Select(p => (p, tage[p.Id].Single())).ToList();
    }

    public async Task<IActionResult> OnPostAsync(int[] ids, BuchungEingabe zeile, string? bemerkung)
    {
        var personen = (await mitarbeiter.AktiveAsync()).Where(p => ids.Contains(p.Id)).ToList();
        if (personen.Count == 0 || !ModelState.IsValid)
        {
            this.Fehler(personen.Count == 0 ? "Bitte wähle mindestens eine Person aus." : "Bitte prüfe die Uhrzeiten.");
            return RedirectToPage(new { tag = Format.Iso(Datum) });
        }

        List<string> fehler = [];
        foreach (var person in personen)
        {
            // Immer als neue Zeile: Bestehende Buchungen ändert man bei der Person selbst.
            var neu = new BuchungEingabe { Beginn = zeile.Beginn, Ende = zeile.Ende, Art = zeile.Art };
            var ergebnis = neu.Beginn is null
                ? Ergebnis.Fehler("Bitte trage einen Beginn ein.")
                : await buchungen.SpeichernAsync(person.Id, Datum, [neu], bemerkung, User.GetUserId(), ohneZeitgrenze: true);
            if (!ergebnis.Erfolg)
            {
                fehler.Add($"{person.VollerName}: {ergebnis.Meldung}");
            }
        }

        var gebucht = personen.Count - fehler.Count;
        if (gebucht > 0)
        {
            this.Meldung($"Für {gebucht} {(gebucht == 1 ? "Person" : "Personen")} gebucht.");
        }

        if (fehler.Count > 0)
        {
            this.Fehler($"Nicht gebucht. {string.Join(" ", fehler)}");
        }

        return RedirectToPage(new { tag = Format.Iso(Datum) });
    }
}
