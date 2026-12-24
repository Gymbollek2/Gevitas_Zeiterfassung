using System.Text;
using GevitasZeiterfassung.Models;
using GevitasZeiterfassung.Options;
using Microsoft.Extensions.Options;

namespace GevitasZeiterfassung.Services;

public record BerichtDefinition(int Nummer, string Bezeichnung, string Beschreibung, bool NurSalden, bool MitZeitraum);

public record BerichtZeile(IReadOnlyList<string> Zellen, string? Ampel = null);

public class BerichtDaten
{
    public required BerichtDefinition Definition { get; init; }
    public required string Untertitel { get; init; }
    public required IReadOnlyList<string> Spalten { get; init; }
    public List<BerichtZeile> Zeilen { get; } = [];
    public List<string> Hinweise { get; } = [];
}

/// <summary>
/// Stellt die Berichte bereit (Monatsjournal, Saldo-Ampel, Pausenabzug, Urlaubsübersicht,
/// Arbeitszeit größer 10, Ruhezeitverletzungen) inkl. CSV-Export.
/// </summary>
public class BerichtService(KontenService konten, UrlaubService urlaub, KalenderService kalender, Uhr uhr, IOptions<ZeiterfassungOptions> optionen)
{
    public const int Monatsjournal = 500;
    public const int SaldoAmpel = 539;
    public const int Urlaubsuebersicht = 542;

    public static readonly IReadOnlyList<BerichtDefinition> Definitionen =
    [
        new(Monatsjournal, "Monatsjournal", "Alle Buchungen und Tageswerte eines Zeitraums", NurSalden: false, MitZeitraum: true),
        new(SaldoAmpel, "Saldo-Ampel", "Kontostände mit Ampel (eigene bzw. Team)", NurSalden: true, MitZeitraum: false),
        new(540, "Pausenabzug", "Tage mit automatisch ergänzten Pausen", NurSalden: false, MitZeitraum: true),
        new(Urlaubsuebersicht, "Urlaubsübersicht", "Anspruch, Übertrag, genommener und geplanter Urlaub", NurSalden: true, MitZeitraum: false),
        new(544, "Arbeitszeit größer 10", "Tage mit Arbeitszeit über der Kappungsgrenze", NurSalden: false, MitZeitraum: true),
        new(546, "Ruhezeitverletzungen", "Unterschreitungen der Mindestruhezeit", NurSalden: false, MitZeitraum: true)
    ];

    private readonly ZeiterfassungOptions _optionen = optionen.Value;

    public static BerichtDefinition? Definition(int nummer) => Definitionen.FirstOrDefault(d => d.Nummer == nummer);

    public async Task<BerichtDaten> ErstellenAsync(BerichtDefinition definition, IReadOnlyList<Mitarbeiter> personen, DateOnly von, DateOnly bis) =>
        definition.Nummer switch
        {
            500 => await MonatsjournalAsync(definition, personen[0], von, bis),
            SaldoAmpel => await SaldoAmpelAsync(definition, personen),
            540 => await PausenabzugAsync(definition, personen[0], von, bis),
            Urlaubsuebersicht => await UrlaubsuebersichtAsync(definition, personen[0], von.Year),
            544 => await UeberZehnAsync(definition, personen[0], von, bis),
            546 => await RuhezeitAsync(definition, personen[0], von, bis),
            _ => throw new ArgumentOutOfRangeException(nameof(definition))
        };

    private async Task<BerichtDaten> MonatsjournalAsync(BerichtDefinition d, Mitarbeiter p, DateOnly von, DateOnly bis)
    {
        var bericht = Neu(d, p, von, bis, "Datum", "Buchungen", "Abwesenheit", "Soll", "Ist", "Pausenabzug", "Tagessaldo", "Saldo", "Hinweise");
        var tage = await konten.AuswertenAsync(p.Id, von, bis);
        int soll = 0, ist = 0;
        foreach (var t in tage)
        {
            var e = t.Ergebnis;
            var buchungen = string.Join(", ", t.Buchungen.Select(b =>
                $"{Zeitformat.Uhrzeit(b.Beginn)}–{(b.Ende is null ? "…" : Zeitformat.Uhrzeit(b.Ende))}{(b.Art == BuchungsArt.Arbeit ? "" : " " + b.Art.Text())}"));
            var abwesenheit = e.Abwesenheit is null ? (t.Feiertag is null ? "" : t.Feiertag) : $"{e.Abwesenheit.Code}{(e.Abwesenheit.Genehmigt ? "" : " (beantragt)")}";
            bericht.Zeilen.Add(new BerichtZeile(
            [
                Zeitformat.DatumMitWochentag(t.Datum),
                buchungen,
                abwesenheit,
                Zeitformat.Dauer(e.SollMinuten),
                t.IstZukunft ? "" : Zeitformat.Dauer(e.ArbeitszeitMinuten),
                e.PausenabzugMinuten > 0 ? Zeitformat.Dauer(e.PausenabzugMinuten) : "",
                t.IstZukunft ? "" : Zeitformat.Dauer(e.SaldoDelta),
                t.IstZukunft ? "" : Zeitformat.Dauer(t.Saldo),
                string.Join("; ", e.Hinweise.Select(h => h.Text))
            ]));
            if (!t.IstZukunft)
            {
                soll += e.SollMinuten;
                ist += e.ArbeitszeitMinuten;
            }
        }

        bericht.Hinweise.Add($"Summe Soll {Zeitformat.Dauer(soll)}, Summe Ist {Zeitformat.Dauer(ist)}, Differenz {Zeitformat.Dauer(ist - soll)}");
        return bericht;
    }

    private async Task<BerichtDaten> SaldoAmpelAsync(BerichtDefinition d, IReadOnlyList<Mitarbeiter> personen)
    {
        var bericht = new BerichtDaten
        {
            Definition = d,
            Untertitel = $"Stand {Zeitformat.Zeitpunkt(uhr.Jetzt)}, {personen.Count} {(personen.Count == 1 ? "Person" : "Personen")}",
            Spalten = new[] { "Ampel", "Name", "Pers.-Nr.", "Gleitzeitsaldo", "Wegezeit", "Sonderarbeitszeit", "Urlaubssaldo" }
        };

        var staende = await konten.AuswertenAsync(personen.Select(p => p.Id).ToList(), uhr.Heute, uhr.Heute);
        foreach (var p in personen)
        {
            var stand = staende[p.Id].Single();
            var urlaubssaldo = (await urlaub.UebersichtAsync(p.Id)).Urlaubssaldo;
            var betrag = Math.Abs(stand.Saldo);
            var ampel = betrag >= _optionen.Saldo.AmpelRotAbMinuten ? "rot" : betrag >= _optionen.Saldo.AmpelGelbAbMinuten ? "gelb" : "gruen";
            bericht.Zeilen.Add(new BerichtZeile(
            [
                ampel switch { "rot" => "Rot", "gelb" => "Gelb", _ => "Grün" },
                p.AnzeigeName,
                p.Personalnummer,
                Zeitformat.Dauer(stand.Saldo),
                Zeitformat.Dauer(stand.Wegezeit),
                Zeitformat.Dauer(stand.Sonderarbeitszeit),
                Zeitformat.Tage(urlaubssaldo)
            ], ampel));
        }

        bericht.Hinweise.Add($"Grün bis ±{Zeitformat.Dauer(_optionen.Saldo.AmpelGelbAbMinuten)} Std., Gelb bis ±{Zeitformat.Dauer(_optionen.Saldo.AmpelRotAbMinuten)} Std., darüber Rot.");
        return bericht;
    }

    private async Task<BerichtDaten> PausenabzugAsync(BerichtDefinition d, Mitarbeiter p, DateOnly von, DateOnly bis)
    {
        var bericht = Neu(d, p, von, bis, "Datum", "Anwesenheit", "Anerkannte Pausen", "Pausenabzug", "Gewertete Arbeitszeit");
        foreach (var t in (await konten.AuswertenAsync(p.Id, von, bis)).Where(t => t.Ergebnis.PausenabzugMinuten > 0))
        {
            bericht.Zeilen.Add(new BerichtZeile(
            [
                Zeitformat.DatumMitWochentag(t.Datum),
                Zeitformat.Dauer(t.Ergebnis.AnwesenheitMinuten),
                Zeitformat.Dauer(t.Ergebnis.PausenMinuten),
                Zeitformat.Dauer(t.Ergebnis.PausenabzugMinuten),
                Zeitformat.Dauer(t.Ergebnis.NettoArbeitMinuten)
            ]));
        }

        bericht.Hinweise.Add($"Nach {Zeitformat.Dauer(_optionen.Pausen.Schwelle1Minuten)} Std. mind. {_optionen.Pausen.Pause1Minuten} Min., nach {Zeitformat.Dauer(_optionen.Pausen.Schwelle2Minuten)} Std. mind. {_optionen.Pausen.Pause2Minuten} Min. Pause; Unterbrechungen ab {_optionen.Pausen.MinPauseMinuten} Min. zählen.");
        return bericht;
    }

    private async Task<BerichtDaten> UrlaubsuebersichtAsync(BerichtDefinition d, Mitarbeiter p, int jahr)
    {
        var u = await urlaub.UebersichtAsync(p.Id, jahr);
        var bericht = new BerichtDaten
        {
            Definition = d,
            Untertitel = $"{p.VollerName} ({p.Personalnummer}), Jahr {jahr}",
            Spalten = new[] { "Zeitraum", "Art", "Status", "Urlaubstage" }
        };

        var abwesenheiten = await kalender.AbwesenheitenAsync([p.Id], new DateOnly(jahr, 1, 1), new DateOnly(jahr, 12, 31));
        foreach (var a in abwesenheiten.Where(a => a.Art?.ZaehltAlsUrlaub == true))
        {
            var tage = urlaub.UrlaubstageImZeitraum(p, a.Von, a.Bis).Count(t => t.Year == jahr);
            bericht.Zeilen.Add(new BerichtZeile(
            [
                $"{Zeitformat.Datum(a.Von)} – {Zeitformat.Datum(a.Bis)}",
                a.Art?.Name ?? a.ArtCode,
                a.Status == AbwesenheitsStatus.Genehmigt ? "Genehmigt" : "Beantragt",
                tage.ToString()
            ]));
        }

        bericht.Hinweise.Add($"Anspruch {Zeitformat.Tage(u.Anspruch)}, Übertrag {Zeitformat.Tage(u.Uebertrag)} (Verfall nach {Zeitformat.Datum(u.Verfall)}, verfallen {Zeitformat.Tage(u.UebertragVerfallen)})");
        bericht.Hinweise.Add($"Genommen {Zeitformat.Tage(u.GenommenBisStichtag)}, Geplant {Zeitformat.Tage(u.GeplantNachStichtag)}, Urlaubssaldo {Zeitformat.Tage(u.Urlaubssaldo)}, Resturlaub (Plan 31.12.) {Zeitformat.Tage(u.ResturlaubPlan)}");
        return bericht;
    }

    private async Task<BerichtDaten> UeberZehnAsync(BerichtDefinition d, Mitarbeiter p, DateOnly von, DateOnly bis)
    {
        var bericht = Neu(d, p, von, bis, "Datum", "Arbeitszeit netto", "Gekappt", "Freigabe > 10 Std.");
        foreach (var t in await konten.AuswertenAsync(p.Id, von, bis))
        {
            var netto = t.Ergebnis.NettoArbeitMinuten + t.Ergebnis.GekappteMinuten;
            if (netto <= _optionen.MaxArbeitszeitMinuten)
            {
                continue;
            }

            bericht.Zeilen.Add(new BerichtZeile(
            [
                Zeitformat.DatumMitWochentag(t.Datum),
                Zeitformat.Dauer(netto),
                Zeitformat.Dauer(t.Ergebnis.GekappteMinuten),
                t.Berechtigung?.ArbeitUeber10Stunden == true ? "Ja" : "Nein"
            ]));
        }

        return bericht;
    }

    private async Task<BerichtDaten> RuhezeitAsync(BerichtDefinition d, Mitarbeiter p, DateOnly von, DateOnly bis)
    {
        var bericht = Neu(d, p, von, bis, "Datum", "Ende Vortag", "Beginn", "Ruhezeit");
        TagesAuswertung? vortag = null;
        foreach (var t in await konten.AuswertenAsync(p.Id, von.AddDays(-1), bis))
        {
            var ruhe = RegelverletzungService.RuhezeitMinuten(vortag?.Ergebnis.LetztesEnde, t.Ergebnis.ErsterBeginn);
            if (t.Datum >= von && ruhe is int r && r < _optionen.MinRuhezeitMinuten)
            {
                bericht.Zeilen.Add(new BerichtZeile(
                [
                    Zeitformat.DatumMitWochentag(t.Datum),
                    Zeitformat.Uhrzeit(vortag!.Ergebnis.LetztesEnde!.Value),
                    Zeitformat.Uhrzeit(t.Ergebnis.ErsterBeginn!.Value),
                    Zeitformat.Dauer(r)
                ]));
            }

            vortag = t;
        }

        bericht.Hinweise.Add($"Mindestruhezeit: {Zeitformat.Dauer(_optionen.MinRuhezeitMinuten)} Std.");
        return bericht;
    }

    public static byte[] AlsCsv(BerichtDaten bericht)
    {
        var sb = new StringBuilder();
        sb.AppendLine(string.Join(';', bericht.Spalten.Select(Csv)));
        foreach (var zeile in bericht.Zeilen)
        {
            sb.AppendLine(string.Join(';', zeile.Zellen.Select(Csv)));
        }

        // UTF-8 mit BOM, damit Excel Umlaute korrekt anzeigt
        return Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray();
    }

    private static string Csv(string wert)
    {
        // Excel würde Texte, die so beginnen, als Formel ausführen.
        wert = wert is ['=' or '+' or '@', ..] or ['-', not (>= '0' and <= '9'), ..] ? "'" + wert : wert;
        return wert.AsSpan().ContainsAny(";\"\n\r") ? $"\"{wert.Replace("\"", "\"\"")}\"" : wert;
    }

    private static BerichtDaten Neu(BerichtDefinition d, Mitarbeiter p, DateOnly von, DateOnly bis, params string[] spalten) => new()
    {
        Definition = d,
        Untertitel = $"{p.VollerName} ({p.Personalnummer}), {Zeitformat.Datum(von)} – {Zeitformat.Datum(bis)}",
        Spalten = spalten
    };
}
