using GevitasZeiterfassung.Models;
using GevitasZeiterfassung.Options;
using GevitasZeiterfassung.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace GevitasZeiterfassung.Pages.Zeitwirtschaft;

/// <summary>Monatsübersicht und alles, was sich an einem einzelnen Tag ändern oder beantragen lässt.</summary>
public class ZeitkorrekturenModel(
    MitarbeiterService mitarbeiter, BuchungsService buchungen, KontenService konten, KontobuchungService kontobuchungen,
    AntragsService antraege, Uhr uhr, IOptions<ZeiterfassungOptions> optionen) : PersonSeite(mitarbeiter)
{
    [BindProperty(SupportsGet = true)]
    public string? Monat { get; set; }

    [BindProperty(SupportsGet = true)]
    public DateOnly? Tag { get; set; }

    public DateOnly Heute { get; } = uhr.Heute;
    public DateOnly Monatsbeginn { get; private set; }
    public IReadOnlyList<TagesAuswertung> Tage { get; private set; } = [];
    public int? LaufendeId { get; private set; }

    /// <summary>Der geöffnete Tag. In anderen Monaten als dem laufenden erst, nachdem einer angeklickt wurde.</summary>
    public TagesAuswertung? Auswahl { get; private set; }
    public IReadOnlyList<BuchungEingabe> Zeilen { get; private set; } = [];
    public bool Bearbeitbar { get; private set; }
    public IReadOnlyList<Buchungsprotokoll> Verlauf { get; private set; } = [];
    public IReadOnlyList<Antrag> Freigaben { get; private set; } = [];
    public bool UebertragMoeglich { get; private set; }
    public bool UebertragBeantragt { get; private set; }
    public UrlaubOptions Urlaub => optionen.Value.Urlaub;
    public int RueckwirkendeTage => buchungen.MaxRueckwirkendeTage;

    private bool OhneZeitgrenze => User.Mindestens(Rolle.Personal);

    public bool IstBearbeitbar(DateOnly datum) => buchungen.IstBearbeitbar(datum, OhneZeitgrenze);

    public async Task<IActionResult> OnGetAsync()
    {
        if (!await PersonLadenAsync(Rolle.Personal))
        {
            return Forbid();
        }

        await LadenAsync();
        return Page();
    }

    public async Task<IActionResult> OnPostSpeichernAsync(List<BuchungEingabe> zeilen, string? bemerkung)
    {
        if (Tag is not { } tag || !await PersonLadenAsync(Rolle.Personal))
        {
            return Forbid();
        }

        var ergebnis = ModelState.IsValid
            ? await buchungen.SpeichernAsync(Person.Id, tag, zeilen, bemerkung, User.GetUserId(), OhneZeitgrenze)
            : Ergebnis.Fehler("Bitte prüfe die Uhrzeiten.");
        if (ergebnis.Erfolg)
        {
            return Zurueck(ergebnis);
        }

        // Die Eingaben bleiben stehen, damit man nur den Fehler ausbessern muss.
        ModelState.Clear();
        ModelState.AddModelError("", ergebnis.Meldung);
        await LadenAsync();
        Zeilen = zeilen;
        return Page();
    }

    /// <summary>Eine einzelne Uhrzeit, direkt in der Monatsliste geändert. site.js zeigt die Antwort an und lädt die Liste neu.</summary>
    public async Task<IActionResult> OnPostZeitAsync(int id, bool ende, TimeOnly? zeit) =>
        await PersonLadenAsync(Rolle.Personal)
            ? new JsonResult(ModelState.IsValid
                ? await buchungen.UhrzeitAendernAsync(Person.Id, id, ende, zeit, User.GetUserId(), OhneZeitgrenze)
                : Ergebnis.Fehler("Bitte prüfe die Uhrzeit."))
            : Forbid();

    public async Task<IActionResult> OnPostBemerkungAsync(string? text) =>
        Tag is { } tag && await PersonLadenAsync(Rolle.Personal)
            ? Zurueck(await buchungen.BemerkungSpeichernAsync(Person.Id, tag, text))
            : Forbid();

    // Alles Weitere beantragt oder bucht jeder nur für sich selbst.

    public async Task<IActionResult> OnPostFreigabeAsync(AntragsArt[] arten, string? bemerkung) =>
        Tag is { } tag && await NurSelbstAsync()
            ? Zurueck(await antraege.FreigabeBeantragenAsync(Person.Id, tag, arten, bemerkung))
            : Forbid();

    public async Task<IActionResult> OnPostUebertragAsync(string? bemerkung) =>
        await NurSelbstAsync() ? Zurueck(await antraege.UebertragBeantragenAsync(Person.Id, bemerkung)) : Forbid();

    public async Task<IActionResult> OnPostUmbuchenAsync(Konto quelle, string? stunden, DateOnly datum, string? bemerkung) =>
        await NurSelbstAsync()
            ? Zurueck(ModelState.IsValid
                ? await kontobuchungen.UmbuchenAsync(Person.Id, quelle, stunden, datum, bemerkung, Person.Id)
                : Ergebnis.Fehler("Bitte prüfe das Datum."))
            : Forbid();

    private async Task<bool> NurSelbstAsync() => await PersonLadenAsync(Rolle.Personal) && IstSelbst;

    private RedirectToPageResult Zurueck(Ergebnis ergebnis)
    {
        this.Melden(ergebnis);
        return RedirectToPage(new { tag = Tag is { } tag ? Format.Iso(tag) : null, ma = Fremd });
    }

    private async Task LadenAsync()
    {
        if (Tag is { Year: <= 2000 or >= 2100 })
        {
            Tag = null;
        }

        Monatsbeginn = Tag is { } t ? new DateOnly(t.Year, t.Month, 1) : Monat.MonatOder(Heute);
        if (Tag is null && Monatsbeginn.Year == Heute.Year && Monatsbeginn.Month == Heute.Month)
        {
            Tag = Heute;
        }

        Tage = await konten.AuswertenAsync(Person.Id, Monatsbeginn, Monatsbeginn.AddMonths(1).AddDays(-1));
        LaufendeId = (await buchungen.OffeneBuchungAsync(Person.Id))?.Id;
        if (Tag is not { } tag)
        {
            return;
        }

        Auswahl = Tage.Single(a => a.Datum == tag);
        Bearbeitbar = IstBearbeitbar(tag);
        Verlauf = await buchungen.VerlaufAsync(Person.Id, tag);
        Freigaben = await antraege.FreigabenAsync(Person.Id, tag);
        UebertragMoeglich = IstSelbst && tag == Heute && antraege.UebertragMoeglich;
        UebertragBeantragt = UebertragMoeglich && await antraege.UebertragBeantragtAsync(Person.Id);
        Zeilen = Auswahl.Buchungen
            .Select(b => new BuchungEingabe { Id = b.Id, Beginn = b.Beginn, Ende = b.Ende, Art = b.Art })
            .DefaultIfEmpty(new BuchungEingabe())
            .ToList();
    }
}
