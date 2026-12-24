using GevitasZeiterfassung.Models;
using GevitasZeiterfassung.Options;
using GevitasZeiterfassung.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace GevitasZeiterfassung.Pages.Zeitwirtschaft;

/// <summary>
/// Die Monatstabelle. Alles, was sich an einem Tag ändern oder beantragen lässt, geht direkt in seiner Zeile:
/// site.js schickt es an die Handler hier, zeigt deren <see cref="Ergebnis"/> an und lädt danach nur die Tabelle neu.
/// </summary>
public class ZeitkorrekturenModel(
    MitarbeiterService mitarbeiter, BuchungsService buchungen, KontenService konten, KontobuchungService kontobuchungen,
    AntragsService antraege, KalenderService kalender, Uhr uhr, IOptions<ZeiterfassungOptions> optionen) : PersonSeite(mitarbeiter)
{
    public static readonly IReadOnlyList<(AntragsArt Art, string Code, string Name)> Freigabearten =
    [
        (AntragsArt.ArbeitUeber10Stunden, Regelcodes.ArbeitUeber10Stunden, "Über 10 Std."),
        (AntragsArt.ArbeitVorRahmen, Regelcodes.ArbeitVorRahmen, "Vor Rahmen"),
        (AntragsArt.ArbeitNachRahmen, Regelcodes.ArbeitNachRahmen, "Nach Rahmen")
    ];

    [BindProperty(SupportsGet = true)]
    public string? Monat { get; set; }

    /// <summary>In Links der Tag, der hervorgehoben wird. Beim Speichern der Tag, um den es geht.</summary>
    [BindProperty(SupportsGet = true)]
    public DateOnly? Tag { get; set; }

    public DateOnly Heute { get; } = uhr.Heute;
    public DateOnly Monatsbeginn { get; private set; }
    public IReadOnlyList<TagesAuswertung> Tage { get; private set; } = [];
    public int? LaufendeId { get; private set; }
    public IReadOnlyList<Abwesenheitsart> Arten { get; private set; } = [];
    public bool UebertragMoeglich { get; private set; }
    public UrlaubOptions Urlaub => optionen.Value.Urlaub;
    public int RueckwirkendeTage => buchungen.MaxRueckwirkendeTage;

    /// <summary>Nur für die Einzelheiten eines Tages.</summary>
    public TagesAuswertung? Auswahl { get; private set; }
    public IReadOnlyList<Buchungsprotokoll> Verlauf { get; private set; } = [];

    private List<Abwesenheit> _abwesenheiten = [];
    private List<Antrag> _freigaben = [];

    private bool OhneZeitgrenze => User.Mindestens(Rolle.Personal);

    public bool IstBearbeitbar(DateOnly datum) => buchungen.IstBearbeitbar(datum, OhneZeitgrenze);

    public Abwesenheit? AbwesenheitAm(DateOnly datum) =>
        _abwesenheiten.Where(a => a.Umfasst(datum)).MaxBy(a => a.Status == AbwesenheitsStatus.Genehmigt);

    /// <summary>Der neueste Antrag je Freigabeart, ohne zurückgezogene.</summary>
    public IEnumerable<(string Name, Antrag Antrag)> FreigabenAm(DateOnly datum) =>
        from f in Freigabearten
        let antrag = _freigaben.FirstOrDefault(a => a.Von == datum && a.Art == f.Art)
        where antrag is not null && antrag.Status != AntragsStatus.Zurueckgezogen
        select (f.Name, antrag);

    public async Task<IActionResult> OnGetAsync()
    {
        if (!await PersonLadenAsync(Rolle.Personal))
        {
            return Forbid();
        }

        if (Tag is { Year: <= 2000 or >= 2100 })
        {
            Tag = null;
        }

        Monatsbeginn = Tag is { } t ? new DateOnly(t.Year, t.Month, 1) : Monat.MonatOder(Heute);
        var monatsende = Monatsbeginn.AddMonths(1).AddDays(-1);
        Tage = await konten.AuswertenAsync(Person.Id, Monatsbeginn, monatsende);
        LaufendeId = (await buchungen.OffeneBuchungAsync(Person.Id))?.Id;
        Arten = await kalender.ArtenAsync(fuerPersonal: !IstSelbst);
        _abwesenheiten = await kalender.AbwesenheitenAsync([Person.Id], Monatsbeginn, monatsende);
        _freigaben = await antraege.FreigabenAsync(Person.Id, Monatsbeginn, monatsende);
        UebertragMoeglich = IstSelbst && antraege.UebertragMoeglich && !await antraege.UebertragBeantragtAsync(Person.Id);
        return Page();
    }

    /// <summary>Berechnung, Kontostände und Buchungsverlauf eines Tages.</summary>
    public async Task<IActionResult> OnGetDetailsAsync()
    {
        if (Tag is not { Year: > 2000 and < 2100 } tag || !await PersonLadenAsync(Rolle.Personal))
        {
            return Forbid();
        }

        Auswahl = (await konten.AuswertenAsync(Person.Id, tag, tag)).Single();
        Verlauf = await buchungen.VerlaufAsync(Person.Id, tag);
        return Partial("_Details", this);
    }

    /// <summary>Alle geänderten, neuen und gelöschten Buchungen eines Tages.</summary>
    /// <param name="grund">Fragt die Seite nur bei fremden Zeiten ab. Er steht im Verlauf und in der Mail an die Person.</param>
    public Task<IActionResult> OnPostSpeichernAsync(List<BuchungEingabe> zeilen, string? grund) =>
        AntwortenAsync(tag => buchungen.SpeichernAsync(Person.Id, tag, zeilen, grund, User.GetUserId(), OhneZeitgrenze));

    public Task<IActionResult> OnPostBemerkungAsync(string? text) =>
        AntwortenAsync(tag => buchungen.BemerkungSpeichernAsync(Person.Id, tag, text));

    public Task<IActionResult> OnPostAbwesenheitAsync(DateOnly von, DateOnly bis, string? art, string? bemerkung) =>
        AntwortenAsync(_ => antraege.AbwesenheitBeantragenAsync(Person.Id, von, bis, art, bemerkung, durchPersonal: !IstSelbst));

    public Task<IActionResult> OnPostAbwesenheitLoeschenAsync(int id, DateOnly von, DateOnly bis, string? bemerkung) =>
        AntwortenAsync(_ => antraege.AbwesenheitLoeschenAsync(Person.Id, id, von, bis, bemerkung, durchPersonal: !IstSelbst));

    // Alles Weitere beantragt oder bucht jeder nur für sich selbst.

    public Task<IActionResult> OnPostFreigabeAsync(AntragsArt[] arten, string? bemerkung) =>
        AntwortenAsync(tag => antraege.FreigabeBeantragenAsync(Person.Id, tag, arten, bemerkung), nurSelbst: true);

    public Task<IActionResult> OnPostUmbuchenAsync(Konto quelle, string? stunden, string? bemerkung) =>
        AntwortenAsync(tag => kontobuchungen.UmbuchenAsync(Person.Id, quelle, stunden, tag, bemerkung, Person.Id), nurSelbst: true);

    public Task<IActionResult> OnPostUebertragAsync(string? bemerkung) =>
        AntwortenAsync(_ => antraege.UebertragBeantragenAsync(Person.Id, bemerkung), nurSelbst: true);

    private async Task<IActionResult> AntwortenAsync(Func<DateOnly, Task<Ergebnis>> aktion, bool nurSelbst = false) =>
        !await PersonLadenAsync(Rolle.Personal) || (nurSelbst && !IstSelbst) ? Forbid()
        : new JsonResult(ModelState.IsValid && Tag is { } tag ? await aktion(tag) : Ergebnis.Fehler("Bitte prüfe deine Eingaben."));
}
