using GevitasZeiterfassung.Data;
using GevitasZeiterfassung.Models;
using GevitasZeiterfassung.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace GevitasZeiterfassung.Pages;

/// <summary>Bereiche des Dashboards, die jeder für sich ein- und ausblenden kann.</summary>
public enum Kachel
{
    Woche,
    Konten,
    Benachrichtigungen,
    Wegezeit,
    KrankUntertaegig
}

public class IndexModel(
    ApplicationDbContext db, BuchungsService buchungen, KontenService konten, UrlaubService urlaub, AntragsService antraege,
    RegelverletzungService regeln, BenachrichtigungsService benachrichtigungen, Uhr uhr) : StempelSeite(buchungen, konten, uhr)
{
    private static readonly HashSet<Kachel> Standard = [Kachel.Woche, Kachel.Konten, Kachel.Benachrichtigungen];

    public string Vorname { get; private set; } = "";
    public HashSet<Kachel> Kacheln { get; private set; } = [];
    public WocheModel Woche { get; private set; } = null!;
    public TagesAuswertung Heute { get; private set; } = null!;
    public int SaldoGestern { get; private set; }
    public UrlaubsUebersicht Urlaub { get; private set; } = null!;
    public int OffeneGenehmigungen { get; private set; }

    /// <summary>Tage der letzten Zeit, an denen etwas fehlt oder nicht passt und die man noch selbst ändern kann.</summary>
    public IReadOnlyList<DateOnly> Auffaellig { get; private set; } = [];
    public IReadOnlyList<Benachrichtigung> Neuigkeiten { get; private set; } = [];

    public async Task OnGetAsync()
    {
        var id = User.GetUserId();
        var person = await db.Mitarbeiter.AsNoTracking().SingleAsync(m => m.Id == id);
        Vorname = person.Vorname;
        Kacheln = person.DashboardKacheln is null
            ? Standard
            : person.DashboardKacheln.Split(',').Select(k => Enum.TryParse<Kachel>(k, out var kachel) ? kachel : (Kachel?)null).OfType<Kachel>().ToHashSet();

        await StempeluhrLadenAsync(Kacheln.Contains(Kachel.KrankUntertaegig), Kacheln.Contains(Kachel.Wegezeit), mitWechsel: false);
        var heute = Uhr.Heute;
        Heute = Tage.Single(t => t.Datum == heute);
        SaldoGestern = Heute.Saldo - Heute.Ergebnis.SaldoDelta;
        Woche = new WocheModel(
            Tage.TakeLast(7).Select(t => (t.Datum, t.IstZukunft ? 0 : t.Ergebnis.ArbeitszeitMinuten)).ToList(), heute, person.SollMinutenProTag);

        if (Kacheln.Contains(Kachel.Konten))
        {
            Urlaub = await urlaub.UebersichtAsync(id);
        }

        if (Kacheln.Contains(Kachel.Benachrichtigungen))
        {
            Neuigkeiten = await benachrichtigungen.NeuesteAsync(id, 4, nurUngelesene: true);
        }

        OffeneGenehmigungen = await antraege.AnzahlZuGenehmigenAsync(id, User.GetRolle());
        var auffaellig = await regeln.ErmittelnAsync(id, heute.AddDays(-Buchungen.MaxRueckwirkendeTage), heute, mitQuittierten: false);
        Auffaellig = auffaellig.Select(r => r.Datum).Distinct().ToList();
    }

    public async Task<IActionResult> OnPostAnpassenAsync(Kachel[] kacheln)
    {
        var id = User.GetUserId();
        var person = await db.Mitarbeiter.SingleAsync(m => m.Id == id);
        person.DashboardKacheln = string.Join(',', kacheln.Distinct());
        await db.SaveChangesAsync();
        this.Meldung("Dein Dashboard ist angepasst.");
        return RedirectToPage();
    }
}
