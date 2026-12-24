using GevitasZeiterfassung.Models;
using GevitasZeiterfassung.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace GevitasZeiterfassung.Pages;

/// <summary>Seite über eine Person: normalerweise die eigene, mit passender Rolle auch eine andere (?ma=…).</summary>
public abstract class PersonSeite(MitarbeiterService mitarbeiter) : PageModel
{
    [BindProperty(SupportsGet = true)]
    public int? Ma { get; set; }

    public Mitarbeiter Person { get; private set; } = null!;

    /// <summary>Alle, zwischen denen gewechselt werden kann. Ohne Auswahl zeigt die Seite keine Personenwahl.</summary>
    public IReadOnlyList<Mitarbeiter> Personen { get; private set; } = [];

    public bool IstSelbst => Person.Id == User.GetUserId();

    /// <summary>Wert für ?ma=…, bei der eigenen Person leer.</summary>
    public int? Fremd => IstSelbst ? null : Person.Id;

    /// <param name="mindestens">Rolle, ab der andere Personen gewählt werden dürfen.</param>
    protected async Task<bool> PersonLadenAsync(Rolle mindestens)
    {
        var rolle = User.GetRolle();
        if (await mitarbeiter.AuswaehlenAsync(User.GetUserId(), rolle, Ma, mindestens) is not { } person)
        {
            return false;
        }

        Person = person;
        if (rolle >= mindestens)
        {
            var sichtbare = await mitarbeiter.SichtbareAsync(User.GetUserId(), rolle);
            Personen = sichtbare.Any(m => m.Id == person.Id) ? sichtbare : [person, .. sichtbare];
        }

        return true;
    }
}

/// <summary>Daten für die Monatsauswahl (_Monatswahl.cshtml).</summary>
/// <param name="Heute">Tag, zu dem „Heute“ springt. Ohne Angabe öffnet der Knopf nur den laufenden Monat.</param>
public record MonatswahlModel(DateOnly Monat, int? Ma = null, string? Heute = null);
