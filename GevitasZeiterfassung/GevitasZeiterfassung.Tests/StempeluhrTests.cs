using GevitasZeiterfassung.Models;
using GevitasZeiterfassung.Services;
using Microsoft.EntityFrameworkCore;

namespace GevitasZeiterfassung.Tests;

public class StempeluhrTests : AppTests
{
    private static Dictionary<string, string> Aktion(TerminalAktion aktion) => new() { ["aktion"] = aktion.ToString() };

    [Fact]
    public async Task Kommen_und_Gehen_werden_in_deutscher_Zeit_gespeichert()
    {
        await App.AddUserAsync("m1");
        var browser = await App.LoginAsync("m1");

        await browser.PostAsync("/", "/?handler=Stempeln", Aktion(TerminalAktion.Kommen));
        Assert.Contains("bereits seit 08:00 Uhr eingestempelt", (await browser.PostAsync("/", "/?handler=Stempeln", Aktion(TerminalAktion.Kommen))).Html);

        // Der Stand muss auf dem Server liegen: Ein anderes Gerät sieht ihn ebenfalls.
        Assert.Contains("seit 08:00 Uhr", (await (await App.LoginAsync("m1")).GetAsync("/")).Html);

        App.Uhr.Utc += TimeSpan.FromMinutes(9 * 60 + 30);
        Assert.Contains("seit 17:30 Uhr ausgestempelt", (await browser.PostAsync("/Terminal", "/Terminal?handler=Stempeln", Aktion(TerminalAktion.Gehen))).Html);
        Assert.Contains("nicht eingestempelt", (await browser.PostAsync("/", "/?handler=Stempeln", Aktion(TerminalAktion.Gehen))).Html);

        var buchung = await App.WithDbAsync(db => db.Zeitbuchungen.SingleAsync());
        Assert.Equal((Heute, new TimeOnly(8, 0), new TimeOnly(17, 30)), (buchung.Datum, buchung.Beginn, buchung.Ende!.Value));
        Assert.Equal(2, await App.WithDbAsync(db => db.Buchungsprotokolle.CountAsync()));
    }

    [Fact]
    public async Task Terminal_bucht_Wechsel_Wegezeit_und_Krank_untertaegig()
    {
        var id = await App.AddUserAsync("m1");
        Fehler(await StempelnAsync(id, TerminalAktion.KrankUntertaegig), "Buche zuerst deinen Arbeitsbeginn");
        Erfolg(await StempelnAsync(id, TerminalAktion.WegezeitKommen));
        App.Uhr.Utc += TimeSpan.FromHours(1);
        Erfolg(await StempelnAsync(id, TerminalAktion.Aendern));
        App.Uhr.Utc += TimeSpan.FromHours(2);
        Erfolg(await StempelnAsync(id, TerminalAktion.KrankUntertaegig));
        Fehler(await StempelnAsync(id, TerminalAktion.Kommen), "Krank untertägig");

        var buchungen = await App.WithDbAsync(db => db.Zeitbuchungen.OrderBy(b => b.Beginn).ToListAsync());
        Assert.Equal([BuchungsArt.Wegezeit, BuchungsArt.Arbeit, BuchungsArt.KrankUntertaegig], buchungen.Select(b => b.Art));
        var heute = (await TagAsync(id, Heute)).Ergebnis;
        Assert.Equal((120, 60, 300, 480), (heute.NettoArbeitMinuten, heute.WegezeitAufArbeitszeit, heute.KrankGutschrift, heute.ArbeitszeitMinuten));
    }

    [Fact]
    public async Task Nachtschicht_zaehlt_mit_Freigabe_fuer_den_Tag_an_dem_sie_beginnt()
    {
        var id = await App.AddUserAsync("m1");
        App.Uhr.Utc = new DateTimeOffset(2026, 7, 15, 20, 0, 0, TimeSpan.Zero); // 22:00
        Erfolg(await StempelnAsync(id, TerminalAktion.Kommen));
        App.Uhr.Utc += TimeSpan.FromHours(8);
        Erfolg(await StempelnAsync(id, TerminalAktion.Gehen));

        Assert.Contains("data-beginn=\"22:00\" data-ende=\"06:00\"", (await (await App.LoginAsync("m1")).GetAsync("/Zeitkorrekturen?tag=2026-07-15")).Html);
        Assert.Equal(0, (await TagAsync(id, Heute)).Ergebnis.ArbeitszeitMinuten);
        Erfolg(await App.MitAsync((AntragsService s) => s.FreigabeBeantragenAsync(id, Heute, [AntragsArt.ArbeitNachRahmen], null)));
        Assert.Equal(450, (await TagAsync(id, Heute)).Ergebnis.ArbeitszeitMinuten); // 8 Stunden ohne 30 Minuten Pause
    }

    [Fact]
    public async Task Vergessenes_Ausstempeln_blockiert_den_naechsten_Tag_nicht()
    {
        var id = await App.AddUserAsync("m1");
        await StempelnAsync(id, TerminalAktion.Kommen);
        App.Uhr.Utc += TimeSpan.FromDays(1);
        Erfolg(await StempelnAsync(id, TerminalAktion.Kommen));

        Assert.Contains("Gehen-Buchung fehlt", (await (await App.LoginAsync("m1")).GetAsync("/Regelverletzungen")).Html);
    }
}
