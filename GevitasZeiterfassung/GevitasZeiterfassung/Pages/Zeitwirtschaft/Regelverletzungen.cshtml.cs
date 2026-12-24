using GevitasZeiterfassung.Models;
using GevitasZeiterfassung.Services;
using Microsoft.AspNetCore.Mvc;

namespace GevitasZeiterfassung.Pages.Zeitwirtschaft;

/// <summary>Buchungen mit Besonderheiten. Führungskräfte sehen auch die ihres Teams, quittieren kann jeder nur eigene.</summary>
public class RegelverletzungenModel(MitarbeiterService mitarbeiter, RegelverletzungService regeln, Uhr uhr) : PersonSeite(mitarbeiter)
{
    [BindProperty(SupportsGet = true)]
    public string? Monat { get; set; }

    [BindProperty(SupportsGet = true)]
    public bool Alle { get; set; }

    public DateOnly Monatsbeginn { get; private set; }
    public IReadOnlyList<Regelverletzung> Verletzungen { get; private set; } = [];

    /// <summary>Führungskräfte sehen die Besonderheiten, aber nicht die einzelnen Buchungen ihres Teams.</summary>
    public bool DarfBearbeiten => IstSelbst || User.Mindestens(Rolle.Personal);

    public async Task<IActionResult> OnGetAsync()
    {
        if (!await PersonLadenAsync(Rolle.Fuehrungskraft))
        {
            return Forbid();
        }

        Monatsbeginn = Monat.MonatOder(uhr.Heute);
        Verletzungen = await regeln.ErmittelnAsync(Person.Id, Monatsbeginn, Monatsbeginn.AddMonths(1).AddDays(-1), Alle);
        return Page();
    }

    public async Task<IActionResult> OnPostQuittierenAsync(DateOnly datum, string code, bool quittieren)
    {
        this.Melden(await regeln.QuittierenAsync(User.GetUserId(), datum, code, quittieren));
        return RedirectToPage(new { monat = Monat, alle = Alle ? "true" : null });
    }
}
