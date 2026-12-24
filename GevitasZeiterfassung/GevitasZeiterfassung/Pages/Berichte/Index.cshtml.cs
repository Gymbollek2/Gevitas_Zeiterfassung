using GevitasZeiterfassung.Models;
using GevitasZeiterfassung.Services;
using Microsoft.AspNetCore.Mvc;

namespace GevitasZeiterfassung.Pages.Berichte;

/// <summary>
/// Übersicht der Berichte und der gewählte Bericht. Führungskräfte sehen von ihrem Team nur Kontostände,
/// einzelne Buchungen sieht außer einem selbst nur die Personalabteilung.
/// </summary>
public class IndexModel(MitarbeiterService mitarbeiter, BerichtService berichte, Uhr uhr) : PersonSeite(mitarbeiter)
{
    [BindProperty(SupportsGet = true)]
    public int? Nummer { get; set; }

    [BindProperty(SupportsGet = true)]
    public DateOnly? Von { get; set; }

    [BindProperty(SupportsGet = true)]
    public DateOnly? Bis { get; set; }

    [BindProperty(SupportsGet = true)]
    public int? Jahr { get; set; }

    public BerichtDaten? Bericht { get; private set; }

    /// <summary>Die Saldo-Ampel zeigt gleich alle, da gibt es niemanden auszuwählen.</summary>
    public bool FuerAlle => Nummer == BerichtService.SaldoAmpel;
    public bool MitJahr => Nummer == BerichtService.Urlaubsuebersicht;

    public async Task<IActionResult> OnGetAsync() => Nummer is null ? Page() : await ErstellenAsync() ?? Page();

    public async Task<IActionResult> OnGetCsvAsync() =>
        await ErstellenAsync() ?? File(BerichtService.AlsCsv(Bericht!), "text/csv", $"{Bericht!.Definition.Bezeichnung} {Format.Iso(uhr.Heute)}.csv");

    /// <returns>Null, wenn der Bericht fertig ist, sonst die Antwort mit dem Fehler.</returns>
    private async Task<IActionResult?> ErstellenAsync()
    {
        if (Nummer is not { } nummer || BerichtService.Definition(nummer) is not { } definition)
        {
            return NotFound();
        }

        if (!await PersonLadenAsync(definition.NurSalden ? Rolle.Fuehrungskraft : Rolle.Personal))
        {
            return Forbid();
        }

        var heute = uhr.Heute;
        Jahr = Jahr is > 2000 and < 2100 ? Jahr : heute.Year;
        Von = Von is { Year: > 2000 and < 2100 } ? Von : new DateOnly(heute.Year, heute.Month, 1);
        Bis = Bis is { } bis && bis >= Von ? bis : Von.Value.AddMonths(1).AddDays(-1);
        if (Bis > Von.Value.AddYears(1))
        {
            Bis = Von.Value.AddYears(1);
        }

        var personen = FuerAlle && Personen.Count > 0 ? Personen : [Person];
        Bericht = await berichte.ErstellenAsync(definition, personen, MitJahr ? new DateOnly(Jahr.Value, 1, 1) : Von.Value, Bis.Value);
        return null;
    }
}
