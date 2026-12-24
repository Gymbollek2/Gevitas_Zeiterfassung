using System.Net;
using System.Text.RegularExpressions;
using GevitasZeiterfassung.Models;
using GevitasZeiterfassung.Services;
using Microsoft.EntityFrameworkCore;

namespace GevitasZeiterfassung.Tests;

public class ZeitkorrekturTests : AppTests
{
    private static BuchungEingabe Zeile(string beginn, string? ende, int? id = null) =>
        new() { Id = id, Beginn = TimeOnly.Parse(beginn), Ende = ende is null ? null : TimeOnly.Parse(ende) };

    private Task<Ergebnis> SpeichernAsync(int id, DateOnly datum, bool personal, params BuchungEingabe[] zeilen) =>
        App.MitAsync((BuchungsService s) => s.SpeichernAsync(id, datum, zeilen, "Testgrund", id, personal));

    [Fact]
    public async Task Mitarbeiter_korrigieren_hoechstens_neun_Tage_rueckwirkend_und_nie_in_der_Zukunft()
    {
        var id = await App.AddUserAsync("m1");
        Fehler(await SpeichernAsync(id, Heute.AddDays(1), false, Zeile("08:00", "12:00")), "Zukunft");
        Fehler(await SpeichernAsync(id, Heute, false, Zeile("07:00", "17:00")), "Zukunft");
        Fehler(await SpeichernAsync(id, Heute.AddDays(-10), false, Zeile("08:00", "12:00")), "höchstens 9 Tage");
        Erfolg(await SpeichernAsync(id, Heute.AddDays(-9), false, Zeile("08:00", "12:00")));
        Erfolg(await SpeichernAsync(id, Heute.AddDays(-10), true, Zeile("08:00", "12:00")));
    }

    [Fact]
    public async Task Ein_Fehler_in_einer_Zeile_verwirft_alle_Aenderungen()
    {
        var id = await App.AddUserAsync("m1");
        var gestern = Heute.AddDays(-1);
        Fehler(await SpeichernAsync(id, gestern, false, Zeile("08:00", "12:00"), Zeile("11:30", "15:00")), "überschneiden sich");
        Fehler(await SpeichernAsync(id, gestern, false, Zeile("08:00", "12:00"), Zeile("13:00", null)), "Ende");
        Assert.Equal(0, await App.WithDbAsync(db => db.Zeitbuchungen.CountAsync()));
        Assert.Equal(0, await App.WithDbAsync(db => db.Buchungsprotokolle.CountAsync()));
    }

    [Fact]
    public async Task Jede_Aenderung_steht_im_Buchungsverlauf()
    {
        var id = await App.AddUserAsync("m1");
        var gestern = Heute.AddDays(-1);
        await SpeichernAsync(id, gestern, false, Zeile("08:00", "12:00"));
        var buchung = await App.WithDbAsync(db => db.Zeitbuchungen.SingleAsync());
        await SpeichernAsync(id, gestern, false, Zeile("08:00", "13:00", buchung.Id));
        await SpeichernAsync(id, gestern, false, new BuchungEingabe { Id = buchung.Id, Loeschen = true });

        var verlauf = await App.MitAsync((BuchungsService s) => s.VerlaufAsync(id, gestern));
        Assert.Equal(["Hinzugefügt: 08:00 – 12:00", "Geändert: 08:00 – 12:00 → 08:00 – 13:00", "Gelöscht: 08:00 – 13:00"], verlauf.Select(v => v.Details));
        Assert.All(verlauf, v => Assert.Equal(("Testgrund", "Mia m1"), (v.Bemerkung, v.AusgefuehrtVonName)));
    }

    [Fact]
    public async Task Fremde_Zeiten_aendert_nur_die_Personalabteilung_und_die_Person_erfaehrt_davon()
    {
        var chef = await App.AddUserAsync("chef", Rolle.Fuehrungskraft);
        var id = await App.AddUserAsync("m1", vorgesetzter: chef, email: "m1@example.com");
        await App.AddUserAsync("hr", Rolle.Personal);
        var url = $"/Zeitkorrekturen?handler=Speichern&tag=2026-07-14&ma={id}";
        Dictionary<string, string> Felder() => new()
        {
            ["zeilen[0].Beginn"] = "08:00", ["zeilen[0].Ende"] = "15:00", ["zeilen[0].Art"] = "Arbeit", ["bemerkung"] = "Laut Anruf"
        };

        Assert.Equal(HttpStatusCode.Forbidden, (await (await App.LoginAsync("chef")).PostAsync("/", url, Felder())).Status);
        Assert.Equal(0, await App.WithDbAsync(db => db.Zeitbuchungen.CountAsync()));

        var seite = await (await App.LoginAsync("hr")).PostAsync($"/Zeitkorrekturen?ma={id}", url, Felder());
        Assert.Contains("Die Zeiten vom 14.07.2026 sind gespeichert", seite.Html);
        Assert.Equal(id, (await App.WithDbAsync(db => db.Zeitbuchungen.SingleAsync())).MitarbeiterId);

        await WaitForMailsAsync(1);
        var mail = App.Emails.Gesendet[0];
        Assert.Equal(("m1@example.com", "Deine Zeiten vom 14.07.2026 wurden geändert"), (mail.An, mail.Betreff));
        Assert.Contains("Hinzugefügt: 08:00 – 15:00", mail.Text);
        Assert.Contains("Laut Anruf", mail.Text);
    }

    [Fact]
    public async Task Einzelne_Uhrzeit_laesst_sich_direkt_in_der_Monatsliste_aendern()
    {
        var id = await App.AddUserAsync("m1");
        var anderer = await App.AddUserAsync("m2");
        await AddZeitAsync(id, new DateOnly(2026, 7, 1), "08:00", "12:00");
        await AddZeitAsync(id, new DateOnly(2026, 7, 14), "08:00", "12:00");
        await AddZeitAsync(id, new DateOnly(2026, 7, 14), "13:00", "16:00");
        await AddZeitAsync(anderer, new DateOnly(2026, 7, 14), "08:00", "12:00");
        var buchungen = await App.WithDbAsync(db => db.Zeitbuchungen.AsNoTracking().OrderBy(b => b.Id).Select(b => b.Id).ToListAsync());
        var browser = await App.LoginAsync("m1");
        async Task<string> Aendern(int buchung, bool ende, string zeit, string mehr = "") =>
            (await browser.PostAsync("/Zeitkorrekturen", $"/Zeitkorrekturen?handler=Zeit{mehr}", new() { ["id"] = $"{buchung}", ["ende"] = $"{ende}", ["zeit"] = zeit })).Html;

        // Anklickbar ist nur, was die Person noch ändern darf.
        var seite = (await browser.GetAsync("/Zeitkorrekturen")).Html;
        Assert.Contains($"data-zeit=\"{buchungen[1]}\" data-feld=\"Ende\"", seite);
        Assert.DoesNotContain($"data-zeit=\"{buchungen[0]}\"", seite);

        Assert.Contains("\"erfolg\":true", await Aendern(buchungen[2], true, "17:15"));
        Assert.Contains("\"erfolg\":true", await Aendern(buchungen[1], false, "07:30"));
        Assert.Contains("überschneiden sich", Regex.Unescape(await Aendern(buchungen[1], true, "13:30")));
        Assert.Contains("höchstens 9 Tage", Regex.Unescape(await Aendern(buchungen[0], true, "13:00")));
        Assert.Contains("Bitte trage ein Ende ein", await Aendern(buchungen[1], true, ""));
        Assert.Contains("prüfe die Uhrzeit", Regex.Unescape(await Aendern(buchungen[1], true, "25:99")));
        Assert.Contains("gibt es nicht mehr", await Aendern(buchungen[3], true, "13:00"));
        Assert.DoesNotContain("erfolg", await Aendern(buchungen[3], true, "13:00", $"&ma={anderer}"));

        Assert.Equal(["08:00–12:00", "07:30–12:00", "13:00–17:15", "08:00–12:00"], await App.WithDbAsync(async db =>
            (await db.Zeitbuchungen.OrderBy(b => b.Id).ToListAsync()).Select(b => $"{b.Beginn:HH:mm}–{b.Ende:HH:mm}")));
        Assert.Equal(["Geändert: 13:00 – 16:00 → 13:00 – 17:15", "Geändert: 08:00 – 12:00 → 07:30 – 12:00"],
            (await App.MitAsync((BuchungsService s) => s.VerlaufAsync(id, new DateOnly(2026, 7, 14)))).Select(v => v.Details));
    }

    [Fact]
    public async Task Gruppenkorrektur_bucht_fuer_alle_Ausgewaehlten()
    {
        var a = await App.AddUserAsync("a");
        var b = await App.AddUserAsync("b");
        await App.AddUserAsync("c");
        await App.AddUserAsync("hr", Rolle.Personal);
        var hr = await App.LoginAsync("hr");
        await hr.PostAsync("/Gruppenkorrekturen?tag=2026-07-14", $"/Gruppenkorrekturen?tag=2026-07-14&ids={a}&ids={b}",
            new() { ["zeile.Beginn"] = "09:00", ["zeile.Ende"] = "11:00", ["zeile.Art"] = "Arbeit" });
        Assert.Equal([a, b], await App.WithDbAsync(db => db.Zeitbuchungen.Select(z => z.MitarbeiterId).Order().ToListAsync()));
    }
}
