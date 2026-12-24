using System.Text;
using GevitasZeiterfassung.Models;
using GevitasZeiterfassung.Services;
using Microsoft.EntityFrameworkCore;

namespace GevitasZeiterfassung.Tests;

public class KontenTests : AppTests
{
    private static readonly DateOnly Montag = Heute.AddDays(-2);

    [Fact]
    public async Task Saldo_laeuft_ab_dem_Beginn_der_Zeiterfassung_und_ist_minutenaktuell()
    {
        var id = await App.AddUserAsync("m1");
        await AddZeitAsync(id, Montag, "08:00", "16:30");
        await AddZeitAsync(id, Heute, "07:00", null);

        var tage = await TageAsync(id, Montag.AddDays(-3), Heute.AddDays(1));
        Assert.All(tage.Take(3), t => Assert.Equal((0, 0), (t.Ergebnis.SollMinuten, t.Saldo)));
        Assert.Equal([0, -480, 60 - 960, 60 - 960], tage.Skip(3).Select(t => t.Saldo)); // Dienstag fehlt, heute läuft seit einer Stunde
        Assert.True(tage[^1].IstZukunft);
    }

    [Fact]
    public async Task Wochenende_und_Feiertage_haben_keine_Sollzeit()
    {
        var id = await App.AddUserAsync("m1");
        var tage = await TageAsync(id, new DateOnly(2026, 10, 2), new DateOnly(2026, 10, 5));
        Assert.Equal([480, 0, 0, 480], tage.Select(t => t.Ergebnis.SollMinuten));
        Assert.Equal("Tag der Deutschen Einheit", tage[1].Feiertag);
    }

    [Fact]
    public async Task Umbuchung_laesst_sich_nur_als_Ganzes_stornieren()
    {
        var id = await App.AddUserAsync("m1");
        var fremd = await App.AddUserAsync("m2");
        Task<Ergebnis> Umbuchen(Konto quelle, string stunden) =>
            App.MitAsync((KontobuchungService s) => s.UmbuchenAsync(id, quelle, stunden, Montag, null, id));

        Fehler(await Umbuchen(Konto.Saldo, "1:00"), "Umbuchen kannst du nur");
        Fehler(await Umbuchen(Konto.Wegezeit, "-1:00"), "Bitte gib die Stunden so ein");
        Erfolg(await Umbuchen(Konto.Wegezeit, "2:30"));
        var montag = await TagAsync(id, Montag);
        Assert.Equal((150 - 480, -150), (montag.Saldo, montag.Wegezeit));

        var vorgang = (await App.WithDbAsync(db => db.Kontobuchungen.FirstAsync())).Vorgang;
        Assert.False((await App.MitAsync((KontobuchungService s) => s.StornierenAsync(fremd, vorgang))).Erfolg);
        Erfolg(await App.MitAsync((KontobuchungService s) => s.StornierenAsync(id, vorgang)));
        montag = await TagAsync(id, Montag);
        Assert.Equal((-480, 0), (montag.Saldo, montag.Wegezeit));
    }

    [Fact]
    public async Task Regelverletzungen_werden_erkannt_und_lassen_sich_quittieren()
    {
        var id = await App.AddUserAsync("m1");
        await AddZeitAsync(id, Montag, "12:00", "21:00");
        await AddZeitAsync(id, Montag.AddDays(1), "06:00", null);

        Task<List<Regelverletzung>> Liste(bool mitQuittierten = false) =>
            App.MitAsync((RegelverletzungService s) => s.ErmittelnAsync(id, Montag, Heute, mitQuittierten));
        Task<Ergebnis> Quittieren(DateOnly datum, string code) => App.MitAsync((RegelverletzungService s) => s.QuittierenAsync(id, datum, code, true));

        Assert.Contains(await Liste(), r => r.Datum == Montag && r.Code == Regelcodes.ArbeitNachRahmen);
        Assert.Contains(await Liste(), r => r.Datum == Montag.AddDays(1) && r is { Code: Regelcodes.FehlendeGehenBuchung, Quittierbar: false });
        Assert.DoesNotContain(await Liste(), r => r.Datum == Heute);

        Erfolg(await Quittieren(Montag, Regelcodes.ArbeitNachRahmen));
        Assert.False((await Quittieren(Montag.AddDays(1), Regelcodes.FehlendeGehenBuchung)).Erfolg);
        Assert.DoesNotContain(await Liste(), r => r.Code == Regelcodes.ArbeitNachRahmen);
        Assert.Contains(await Liste(mitQuittierten: true), r => r is { Code: Regelcodes.ArbeitNachRahmen, Quittiert: true });
    }

    [Theory]
    [InlineData(21 * 60, 6 * 60, 540)]
    [InlineData(18 * 60, 8 * 60, 840)]
    [InlineData(null, 8 * 60, null)]
    public void Ruhezeit_geht_ueber_Mitternacht(int? ende, int beginn, int? erwartet) =>
        Assert.Equal(erwartet, RegelverletzungService.RuhezeitMinuten(ende, beginn));

    [Fact]
    public void Excel_Export_fuehrt_keine_Formeln_aus()
    {
        var bericht = new BerichtDaten { Definition = BerichtService.Definition(500)!, Untertitel = "Test", Spalten = ["A", "B", "C"] };
        bericht.Zeilen.Add(new BerichtZeile(["x;y", "Zitat \"z\"", "=1+1"]));
        var bytes = BerichtService.AlsCsv(bericht);
        Assert.Equal([0xEF, 0xBB, 0xBF], bytes.Take(3)); // sonst zeigt Excel Umlaute falsch an
        var text = Encoding.UTF8.GetString(bytes);
        Assert.Contains("\"x;y\";\"Zitat \"\"z\"\"\"", text);
        Assert.DoesNotContain(";=1+1", text);
    }

    [Fact]
    public async Task Alle_Berichte_lassen_sich_anzeigen_und_exportieren()
    {
        var id = await App.AddUserAsync("m1");
        await AddZeitAsync(id, Montag, "05:00", "19:00");
        await AddZeitAsync(id, Montag.AddDays(1), "06:00", "12:30");
        var browser = await App.LoginAsync("m1");
        foreach (var bericht in BerichtService.Definitionen)
        {
            Assert.Contains($"<h1>{bericht.Bezeichnung}", (await browser.GetAsync($"/Berichte/{bericht.Nummer}")).Html);
            Assert.StartsWith("\uFEFF", (await browser.GetAsync($"/Berichte/{bericht.Nummer}?handler=Csv")).Html);
        }
    }
}
