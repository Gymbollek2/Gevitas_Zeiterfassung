using GevitasZeiterfassung.Models;
using GevitasZeiterfassung.Options;
using GevitasZeiterfassung.Services;

namespace GevitasZeiterfassung.Tests;

/// <summary>Die Rechenregeln ohne Datenbank.</summary>
public class RegelTests
{
    private static readonly DateOnly Tag = new(2026, 10, 14);
    private readonly Tagesberechnung _berechnung = new(Microsoft.Extensions.Options.Options.Create(new ZeiterfassungOptions()));

    /// <param name="zeiten">Zum Beispiel "08:00-12:00 W12:30-16:30 K17:00": W ist Wegezeit, K Krank untertägig.</param>
    private static BuchungsIntervall[] Zeiten(string zeiten) => [.. zeiten.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(z =>
    {
        var art = z[0] switch { 'W' => BuchungsArt.Wegezeit, 'K' => BuchungsArt.KrankUntertaegig, _ => BuchungsArt.Arbeit };
        var teile = z.TrimStart('W', 'K').Split('-');
        return new BuchungsIntervall(TimeOnly.Parse(teile[0]), teile.Length > 1 ? TimeOnly.Parse(teile[1]) : null, art);
    })];

    private TagesErgebnis Rechne(string zeiten, TagesEingabe? eingabe = null) =>
        _berechnung.Berechnen((eingabe ?? new TagesEingabe { IstAbgeschlossen = true }) with { Datum = Tag, SollMinuten = 480, Buchungen = Zeiten(zeiten) });

    [Theory]
    [InlineData("08:00-12:00 12:30-16:30", 480, 0)]  // genug Pause
    [InlineData("08:00-15:00", 390, 30)]             // über 6 Stunden ohne Pause
    [InlineData("08:00-14:10", 360, 10)]             // der Abzug geht nie unter 6 Stunden
    [InlineData("07:00-11:00 11:16-16:30", 540, 14)] // 16 Minuten Pause werden auf 30 ergänzt
    [InlineData("08:00-11:00 11:14-15:00", 376, 30)] // unter 15 Minuten zählt nicht als Pause
    [InlineData("07:00-09:00 10:00-17:00", 525, 15)] // mehr als 6 Stunden am Stück
    [InlineData("07:00-12:00 12:30-17:30", 585, 15)] // über 9 Stunden sind 45 Minuten nötig
    public void Fehlende_Pausen_werden_abgezogen(string zeiten, int arbeitszeit, int abzug)
    {
        var e = Rechne(zeiten);
        Assert.Equal((arbeitszeit, abzug), (e.ArbeitszeitMinuten, e.PausenabzugMinuten));
        Assert.Equal(abzug > 0, e.Hinweise.Any(h => h.Code == Regelcodes.PauseErgaenzt));
    }

    [Fact]
    public void Nach_zehn_Stunden_wird_ohne_Freigabe_gekappt()
    {
        var ohne = Rechne("07:00-12:00 12:45-19:00");
        Assert.Equal((600, 60), (ohne.ArbeitszeitMinuten, ohne.GekappteMinuten));
        Assert.Contains(ohne.Hinweise, h => h.Code == Regelcodes.ArbeitUeber10Stunden);

        var mit = Rechne("07:00-12:00 12:45-19:00", new TagesEingabe { ErlaubtUeber10Stunden = true });
        Assert.Equal((660, 0), (mit.ArbeitszeitMinuten, mit.GekappteMinuten));
    }

    [Fact]
    public void Ausserhalb_des_Rahmens_zaehlt_nur_mit_Freigabe()
    {
        var ohne = Rechne("05:30-11:00 18:00-21:00");
        Assert.Equal((30, 60, 420), (ohne.VorRahmenMinuten, ohne.NachRahmenMinuten, ohne.ArbeitszeitMinuten));

        var mit = Rechne("05:30-11:00 18:00-21:00", new TagesEingabe { ErlaubtVorRahmen = true, ErlaubtNachRahmen = true });
        Assert.Equal(510, mit.ArbeitszeitMinuten);
    }

    [Fact]
    public void Wegezeit_fuellt_erst_die_Sollzeit_auf_und_der_Rest_geht_aufs_Wegezeitkonto()
    {
        var e = Rechne("07:30-10:15 W11:00-14:00 14:00-16:30 W17:00-21:00");
        Assert.Equal((315, 165, 480, 195), (e.NettoArbeitMinuten, e.WegezeitAufArbeitszeit, e.ArbeitszeitMinuten, e.WegezeitKontoDelta));
    }

    [Fact]
    public void Krank_untertaegig_fuellt_die_Sollzeit_auf()
    {
        var e = Rechne("08:00-09:00 K09:00");
        Assert.Equal((420, 480), (e.KrankGutschrift, e.ArbeitszeitMinuten));
        Assert.Empty(e.Hinweise);
    }

    [Fact]
    public void Offene_Buchung_zaehlt_nur_solange_sie_laeuft()
    {
        Assert.Equal(150, Rechne("08:00", new TagesEingabe { OffeneBuchungenBis = 10 * 60 + 30 }).ArbeitszeitMinuten);

        var vergessen = Rechne("08:00");
        Assert.Equal(0, vergessen.ArbeitszeitMinuten);
        Assert.Contains(vergessen.Hinweise, h => h.Code == Regelcodes.FehlendeGehenBuchung);
        Assert.Contains(Rechne("").Hinweise, h => h.Code == Regelcodes.FehltUnentschuldigt);
    }

    [Theory]
    [InlineData(AbwesenheitsWirkung.SollGutschrift, 480, 0, 0)]
    [InlineData(AbwesenheitsWirkung.Gleitzeitabbau, 0, 0, 0)]
    [InlineData(AbwesenheitsWirkung.AbbauSonderarbeitszeit, 480, -480, 0)]
    [InlineData(AbwesenheitsWirkung.AbbauWegezeit, 480, 0, -480)]
    public void Genehmigte_Abwesenheit_wirkt_auf_die_Konten(AbwesenheitsWirkung wirkung, int ist, int sonder, int wege)
    {
        var abwesenheit = new TagesAbwesenheit("X", "Test", "blau", wirkung, Genehmigt: true);
        var e = Rechne("08:00-12:00", new TagesEingabe { Abwesenheit = abwesenheit });
        Assert.Equal((ist, sonder, wege), (e.ArbeitszeitMinuten, e.SonderarbeitszeitDelta, e.WegezeitKontoDelta));
        Assert.Contains(e.Hinweise, h => h.Code == Regelcodes.ArbeitAnAbwesenheitstag);

        var beantragt = Rechne("", new TagesEingabe { IstAbgeschlossen = true, Abwesenheit = abwesenheit with { Genehmigt = false } });
        Assert.Equal(0, beantragt.ArbeitszeitMinuten);
        Assert.Empty(beantragt.Hinweise);
    }

    // ---------- Urlaub ----------

    private static Mitarbeiter Person(string erfassungAb = "2025-01-01", int? rest = null) => new()
    {
        Personalnummer = "1", Vorname = "A", Nachname = "B", Eintrittsdatum = new DateOnly(2020, 1, 1), ErfassungAb = DateOnly.Parse(erfassungAb), ResturlaubZuBeginn = rest
    };

    private static UrlaubsUebersicht Urlaub(Mitarbeiter person, string stichtag, string? von = null, int tage = 0, bool verlaengert = false)
    {
        var heute = DateOnly.Parse(stichtag);
        var frei = Enumerable.Range(0, tage).Select(i => DateOnly.Parse(von!).AddDays(i));
        return UrlaubsRechner.Berechnen(person, frei, verlaengert ? new HashSet<int> { heute.Year } : [], new UrlaubOptions(), heute.Year, heute);
    }

    [Fact]
    public void Resturlaub_wird_uebertragen_zuerst_verbraucht_und_verfaellt_nach_dem_31_Maerz()
    {
        var februar = Urlaub(Person(), "2026-02-01", "2026-01-12", 5);
        Assert.Equal((30m, 5m, 55m, 30m), (februar.Uebertrag, februar.UebertragVerbraucht, februar.Urlaubssaldo, februar.ResturlaubPlan));

        var april = Urlaub(Person(), "2026-04-15");
        Assert.Equal((30m, 30m), (april.Urlaubssaldo, april.UebertragVerfallen));
    }

    [Fact]
    public void Genehmigte_Uebertragung_verlaengert_bis_31_Mai()
    {
        Assert.Equal(25, Urlaub(Person(), "2026-05-20", "2026-05-04", 5).ResturlaubPlan);
        var mit = Urlaub(Person(), "2026-05-20", "2026-05-04", 5, verlaengert: true);
        Assert.Equal((30m, new DateOnly(2026, 5, 31)), (mit.ResturlaubPlan, mit.Verfall));
    }

    [Fact]
    public void Geplanter_Urlaub_mindert_nur_den_Plan()
    {
        var u = Urlaub(Person(), "2026-07-01", "2026-08-03", 10);
        Assert.Equal((10m, 20m, 30m), (u.GeplantNachStichtag, u.ResturlaubPlan, u.Urlaubssaldo));
    }

    [Fact]
    public void Jahre_vor_der_Zeiterfassung_ergeben_keinen_Uebertrag()
    {
        Assert.Equal((0m, 30m), (Urlaub(Person("2026-07-01"), "2026-07-02").Uebertrag, Urlaub(Person("2026-07-01"), "2026-07-02").Urlaubssaldo));

        // Von den 12 Resttagen am 1. Juli gehen nur Tage danach ab. Nur was übrig bleibt, geht ins nächste Jahr.
        var person = Person("2026-07-01", rest: 12);
        Assert.Equal(12, Urlaub(person, "2026-12-01", "2026-06-01", 5).Urlaubssaldo);
        Assert.Equal(7, Urlaub(person, "2026-12-01", "2026-08-03", 5).Urlaubssaldo);
        Assert.Equal((7m, 37m), (Urlaub(person, "2027-01-01", "2026-08-03", 5).Uebertrag, Urlaub(person, "2027-01-01", "2026-08-03", 5).Urlaubssaldo));
    }

    [Theory]
    [InlineData(1, 30)]
    [InlineData(7, 15)]
    [InlineData(10, 8)]
    [InlineData(12, 3)]
    public void Anspruch_im_Eintrittsjahr_ist_anteilig(int monat, int erwartet) =>
        Assert.Equal(erwartet, UrlaubsRechner.Anspruch(new DateOnly(2026, monat, 1), 30, 2026));

    // ---------- Feiertage und Zeitformat ----------

    [Theory]
    [InlineData("2026-04-03", "Karfreitag")]
    [InlineData("2026-05-14", "Christi Himmelfahrt")]
    [InlineData("2027-03-29", "Ostermontag")]
    [InlineData("2026-11-18", "Buß- und Bettag")]
    [InlineData("2026-10-31", null)]
    public void Feiertage_werden_berechnet(string datum, string? name)
    {
        var optionen = new ZeiterfassungOptions { Feiertage = ["Karfreitag", "ChristiHimmelfahrt", "Ostermontag", "BussUndBettag"] };
        Assert.Equal(name, new FeiertagsService(Microsoft.Extensions.Options.Options.Create(optionen)).Feiertag(DateOnly.Parse(datum)));
    }

    [Theory]
    [InlineData("1:30", 90, "1:30")]
    [InlineData("3", 180, "3:00")]
    [InlineData("-0:45", -45, "-0:45")]
    [InlineData(" 302:59 ", 18179, "302:59")]
    public void Dauer_wird_gelesen_und_geschrieben(string text, int minuten, string ausgabe)
    {
        Assert.True(Zeitformat.TryParseDauer(text, out var gelesen));
        Assert.Equal((minuten, ausgabe), (gelesen, Zeitformat.Dauer(gelesen)));
    }

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("1:5")]
    [InlineData("1:75")]
    [InlineData("1:2:3")]
    [InlineData("--1")]
    public void Ungueltige_Dauer_wird_abgelehnt(string text) => Assert.False(Zeitformat.TryParseDauer(text, out _));
}
