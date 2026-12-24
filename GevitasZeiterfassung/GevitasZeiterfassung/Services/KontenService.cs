using GevitasZeiterfassung.Data;
using GevitasZeiterfassung.Models;
using GevitasZeiterfassung.Options;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace GevitasZeiterfassung.Services;

/// <summary>Ein ausgewerteter Tag. Die Kontostände gelten für das Ende des Tages.</summary>
public class TagesAuswertung
{
    public required DateOnly Datum { get; init; }
    public required TagesEingabe Eingabe { get; init; }
    public required TagesErgebnis Ergebnis { get; init; }
    public bool IstArbeitstag { get; init; }
    public bool IstZukunft { get; init; }
    public string? Feiertag { get; init; }
    public string? Bemerkung { get; init; }
    public IReadOnlyList<Zeitbuchung> Buchungen { get; init; } = [];
    public Tagesberechtigung? Berechtigung { get; init; }
    public int Saldo { get; init; }
    public int Wegezeit { get; init; }
    public int Sonderarbeitszeit { get; init; }
}

/// <summary>
/// Wertet Zeitbuchungen tageweise aus und schreibt die Konten Gleitzeitsaldo, Wegezeit und Sonderarbeitszeit fort.
/// </summary>
public class KontenService(ApplicationDbContext db, Arbeitstagkalender kalender, Tagesberechnung berechnung, Uhr uhr, IOptions<ZeiterfassungOptions> optionen)
{
    private readonly ZeiterfassungOptions _optionen = optionen.Value;

    public async Task<List<TagesAuswertung>> AuswertenAsync(int mitarbeiterId, DateOnly von, DateOnly bis) =>
        (await AuswertenAsync([mitarbeiterId], von, bis))[mitarbeiterId];

    /// <summary>
    /// Die Kontostände werden ab dem Erfassungsbeginn fortgeschrieben, auch wenn er vor dem Zeitraum liegt.
    /// Alle Personen werden zusammen geladen, damit Teamübersichten nicht für jede einzeln abfragen.
    /// </summary>
    public async Task<Dictionary<int, List<TagesAuswertung>>> AuswertenAsync(IReadOnlyCollection<int> mitarbeiterIds, DateOnly von, DateOnly bis)
    {
        var personen = await db.Mitarbeiter.AsNoTracking().Where(m => mitarbeiterIds.Contains(m.Id)).ToListAsync();
        var start = personen.Select(p => p.Erfassungsbeginn).Append(von).Min();

        var buchungen = (await db.Zeitbuchungen.AsNoTracking()
                .Where(b => mitarbeiterIds.Contains(b.MitarbeiterId) && b.Datum >= start && b.Datum <= bis)
                .OrderBy(b => b.Beginn)
                .ToListAsync())
            .ToLookup(b => (b.MitarbeiterId, b.Datum));
        var abwesenheiten = (await db.Abwesenheiten.AsNoTracking().Include(a => a.Art)
                .Where(a => mitarbeiterIds.Contains(a.MitarbeiterId) && a.Bis >= start && a.Von <= bis
                    && (a.Status == AbwesenheitsStatus.Genehmigt || a.Status == AbwesenheitsStatus.Beantragt))
                .ToListAsync())
            .ToLookup(a => a.MitarbeiterId);
        var berechtigungen = await db.Tagesberechtigungen.AsNoTracking()
            .Where(t => mitarbeiterIds.Contains(t.MitarbeiterId) && t.Datum >= start && t.Datum <= bis)
            .ToDictionaryAsync(t => (t.MitarbeiterId, t.Datum));
        var bemerkungen = await db.Tagesbemerkungen.AsNoTracking()
            .Where(t => mitarbeiterIds.Contains(t.MitarbeiterId) && t.Datum >= von && t.Datum <= bis)
            .ToDictionaryAsync(t => (t.MitarbeiterId, t.Datum), t => t.Text);
        var kontobuchungen = (await db.Kontobuchungen.AsNoTracking()
                .Where(k => mitarbeiterIds.Contains(k.MitarbeiterId) && !k.Storniert && k.Datum <= bis)
                .ToListAsync())
            .ToLookup(k => k.MitarbeiterId);

        return personen.ToDictionary(p => p.Id, p => Auswerten(p, von, bis,
            datum => [.. buchungen[(p.Id, datum)]],
            [.. abwesenheiten[p.Id]],
            datum => berechtigungen.GetValueOrDefault((p.Id, datum)),
            datum => bemerkungen.GetValueOrDefault((p.Id, datum)),
            [.. kontobuchungen[p.Id]]));
    }

    /// <summary>Heutige Auswertung mit den minutenaktuellen Kontoständen.</summary>
    public async Task<TagesAuswertung> HeuteAsync(int mitarbeiterId) => (await AuswertenAsync(mitarbeiterId, uhr.Heute, uhr.Heute)).Single();

    /// <summary>
    /// Wie die gewertete Zeit eines laufenden Tages von jetzt an wächst, als Knickpunkte (Minuten ab jetzt, gewertete Zeit).
    /// Dazwischen verläuft sie gerade. Während eines Pausenabzugs und nach der Kappung bleibt sie stehen.
    /// </summary>
    public IReadOnlyList<(int Nach, int Wert)> Prognose(TagesAuswertung tag)
    {
        if (tag.Eingabe.OffeneBuchungenBis is not { } jetzt)
        {
            return [];
        }

        int Wert(int nach) => berechnung.Berechnen(tag.Eingabe with { OffeneBuchungenBis = jetzt + nach }).ArbeitszeitMinuten;

        var punkte = new List<(int Nach, int Wert)> { (0, Wert(0)) };
        var ende = (int)_optionen.MaximaleSchicht.TotalMinutes;
        var (vorher, aktuell) = (punkte[0].Wert, Wert(1));
        for (var nach = 1; nach < ende; nach++)
        {
            var naechster = Wert(nach + 1);
            if (naechster - aktuell != aktuell - vorher)
            {
                punkte.Add((nach, aktuell));
            }

            (vorher, aktuell) = (aktuell, naechster);
        }

        punkte.Add((ende, aktuell));
        return punkte;
    }

    private List<TagesAuswertung> Auswerten(
        Mitarbeiter person, DateOnly von, DateOnly bis,
        Func<DateOnly, List<Zeitbuchung>> buchungenAm,
        List<Abwesenheit> abwesenheiten,
        Func<DateOnly, Tagesberechtigung?> berechtigungAm,
        Func<DateOnly, string?> bemerkungAm,
        List<Kontobuchung> kontobuchungen)
    {
        var jetzt = uhr.Jetzt;
        var heute = uhr.Heute;
        var beginn = person.Erfassungsbeginn;
        var start = beginn < von ? beginn : von;
        var kontobuchungenAm = kontobuchungen.ToLookup(k => k.Datum);

        // Kontobuchungen vor dem ersten Tag sind der Anfangsbestand.
        int Anfang(Konto konto) => kontobuchungen.Where(k => k.Datum < start && k.Konto == konto).Sum(k => k.Minuten);
        var (saldo, wegezeit, sonder) = (Anfang(Konto.Saldo), Anfang(Konto.Wegezeit), Anfang(Konto.Sonderarbeitszeit));

        var ergebnis = new List<TagesAuswertung>();
        for (var datum = start; datum <= bis; datum = datum.AddDays(1))
        {
            var buchungen = buchungenAm(datum);
            var berechtigung = berechtigungAm(datum);
            var laeuft = buchungen.Any(b => b.Laeuft(jetzt, _optionen.MaximaleSchicht));
            var abgeschlossen = datum < heute && datum >= beginn && !laeuft;

            var eingabe = new TagesEingabe
            {
                Datum = datum,
                SollMinuten = kalender.SollMinuten(person, datum),
                Buchungen = buchungen.Select(b => new BuchungsIntervall(b.Beginn, b.Ende, b.Art)).ToList(),
                Abwesenheit = AbwesenheitAm(abwesenheiten, datum),
                ErlaubtUeber10Stunden = berechtigung?.ArbeitUeber10Stunden == true,
                ErlaubtVorRahmen = berechtigung?.ArbeitVorRahmen == true,
                ErlaubtNachRahmen = berechtigung?.ArbeitNachRahmen == true,
                OffeneBuchungenBis = laeuft ? (int)(jetzt - datum.ToDateTime(TimeOnly.MinValue)).TotalMinutes : null,
                IstAbgeschlossen = abgeschlossen
            };
            var tag = berechnung.Berechnen(eingabe);

            if (datum <= heute && datum >= beginn)
            {
                saldo += tag.SaldoDelta;
                wegezeit += tag.WegezeitKontoDelta;
                sonder += tag.SonderarbeitszeitDelta;
            }

            foreach (var k in kontobuchungenAm[datum])
            {
                saldo += k.Konto == Konto.Saldo ? k.Minuten : 0;
                wegezeit += k.Konto == Konto.Wegezeit ? k.Minuten : 0;
                sonder += k.Konto == Konto.Sonderarbeitszeit ? k.Minuten : 0;
            }

            if (datum < von)
            {
                continue;
            }

            if (abgeschlossen && saldo < _optionen.Saldo.UntergrenzeMinuten)
            {
                tag.Hinweise.Add(new Regelhinweis(Regelcodes.SaldoUnterUntergrenze, "Saldo unter der zulässigen Grenze"));
            }
            else if (abgeschlossen && saldo > _optionen.Saldo.ObergrenzeMinuten)
            {
                tag.Hinweise.Add(new Regelhinweis(Regelcodes.SaldoUeberObergrenze, "Saldo über der zulässigen Grenze"));
            }

            ergebnis.Add(new TagesAuswertung
            {
                Datum = datum,
                Eingabe = eingabe,
                Ergebnis = tag,
                IstArbeitstag = kalender.IstArbeitstag(datum),
                IstZukunft = datum > heute,
                Feiertag = kalender.Feiertag(datum),
                Bemerkung = bemerkungAm(datum),
                Buchungen = buchungen,
                Berechtigung = berechtigung,
                Saldo = saldo,
                Wegezeit = wegezeit,
                Sonderarbeitszeit = sonder
            });
        }

        return ergebnis;
    }

    private static TagesAbwesenheit? AbwesenheitAm(List<Abwesenheit> abwesenheiten, DateOnly datum) =>
        abwesenheiten.Where(a => a.Umfasst(datum)).MaxBy(a => a.Status == AbwesenheitsStatus.Genehmigt) is { } a
            ? new TagesAbwesenheit(a.ArtCode, a.Art!.Name, a.Art.Farbe, a.Art.Wirkung, a.Status == AbwesenheitsStatus.Genehmigt)
            : null;
}
