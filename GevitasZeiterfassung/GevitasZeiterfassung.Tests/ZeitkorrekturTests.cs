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
            ["zeilen[0].Beginn"] = "08:00", ["zeilen[0].Ende"] = "15:00", ["zeilen[0].Art"] = "Arbeit", ["grund"] = "Laut Anruf"
        };

        Assert.Equal(HttpStatusCode.Forbidden, (await (await App.LoginAsync("chef")).PostAsync("/", url, Felder())).Status);
        Assert.Equal(0, await App.WithDbAsync(db => db.Zeitbuchungen.CountAsync()));

        Assert.Contains("\"erfolg\":true", (await (await App.LoginAsync("hr")).PostAsync($"/Zeitkorrekturen?ma={id}", url, Felder())).Html);
        Assert.Equal(id, (await App.WithDbAsync(db => db.Zeitbuchungen.SingleAsync())).MitarbeiterId);

        await WaitForMailsAsync(1);
        var mail = App.Emails.Gesendet[0];
        Assert.Equal(("m1@example.com", "Deine Zeiten vom 14.07.2026 wurden geändert"), (mail.An, mail.Betreff));
        Assert.Contains("Hinzugefügt: 08:00 – 15:00", mail.Text);
        Assert.Contains("Laut Anruf", mail.Text);
    }

    [Fact]
    public async Task Alles_was_an_einem_Tag_geht_laeuft_ueber_die_Tabelle()
    {
        var chef = await App.AddUserAsync("chef", Rolle.Fuehrungskraft);
        var id = await App.AddUserAsync("m1", vorgesetzter: chef);
        var anderer = await App.AddUserAsync("m2");
        await AddZeitAsync(id, new DateOnly(2026, 7, 1), "08:00", "12:00");
        await AddZeitAsync(id, new DateOnly(2026, 7, 14), "08:00", "12:00");
        await AddZeitAsync(id, new DateOnly(2026, 7, 14), "13:00", "20:30");
        var ids = await App.WithDbAsync(db => db.Zeitbuchungen.OrderBy(b => b.Id).Select(b => b.Id).ToListAsync());
        var browser = await App.LoginAsync("m1");
        async Task<string> Senden(string handler, string tag, Dictionary<string, string> felder)
        {
            felder["tag"] = tag;
            return Regex.Unescape((await browser.PostAsync("/Zeitkorrekturen", $"/Zeitkorrekturen?handler={handler}", felder)).Html);
        }

        // Änderbar ist nur, was die Person noch ändern darf.
        var tabelle = (await browser.GetAsync("/Zeitkorrekturen?tag=2026-07-14")).Html;
        Assert.Matches($"<li data-id=\"{ids[1]}\"[^>]*>.*?<button type=\"button\" class=\"zeit\"", tabelle.ReplaceLineEndings(" "));
        Assert.DoesNotMatch($"<li data-id=\"{ids[0]}\"[^>]*>(?:(?!</li>).)*<button", tabelle.ReplaceLineEndings(" "));
        Assert.Contains("Freigabe beantragen", tabelle);

        Assert.Contains("überschneiden sich", await Senden("Speichern", "2026-07-14", new() { ["zeilen[0].Id"] = $"{ids[1]}", ["zeilen[0].Beginn"] = "08:00", ["zeilen[0].Ende"] = "13:30" }));
        Assert.Contains("höchstens 9 Tage", await Senden("Speichern", "2026-07-01", new() { ["zeilen[0].Id"] = $"{ids[0]}", ["zeilen[0].Beginn"] = "08:00", ["zeilen[0].Ende"] = "13:00" }));
        Assert.Contains("prüfe deine Eingaben", await Senden("Speichern", "2026-07-14", new() { ["zeilen[0].Beginn"] = "25:99" }));
        Assert.Contains("sind gespeichert", await Senden("Speichern", "2026-07-14", new()
        {
            ["zeilen[0].Id"] = $"{ids[1]}", ["zeilen[0].Beginn"] = "07:30", ["zeilen[0].Ende"] = "12:00",
            ["zeilen[1].Id"] = $"{ids[2]}", ["zeilen[1].Beginn"] = "13:00", ["zeilen[1].Ende"] = "20:30", ["zeilen[1].Art"] = "Wegezeit"
        }));

        Assert.Contains("ist gespeichert", await Senden("Bemerkung", "2026-07-14", new() { ["text"] = "Messe" }));
        Assert.Contains("Antrag ist gestellt", await Senden("Freigabe", "2026-07-14", new() { ["arten"] = "ArbeitNachRahmen" }));
        Assert.Contains("umgebucht", await Senden("Umbuchen", "2026-07-14", new() { ["quelle"] = "Wegezeit", ["stunden"] = "1:00" }));
        Assert.Contains("ging an Mia chef", await Senden("Abwesenheit", "2026-07-20", new() { ["von"] = "2026-07-20", ["bis"] = "2026-07-21", ["art"] = "U" }));
        Assert.Contains("nur vom 01.01.2026", await Senden("Uebertrag", "2026-07-15", new()));

        tabelle = (await browser.GetAsync("/Zeitkorrekturen?tag=2026-07-14")).Html;
        Assert.Contains("Nach Rahmen: Beantragt", tabelle);
        Assert.Contains("Urlaub (beantragt)", tabelle);
        Assert.Contains("data-text=\"Messe\"", tabelle);
        Assert.Contains("Umbuchung", string.Join(' ', await App.WithDbAsync(db => db.Kontobuchungen.Select(k => k.Text).ToListAsync())));
        var details = (await browser.GetAsync("/Zeitkorrekturen?handler=Details&tag=2026-07-14")).Html;
        Assert.Contains("Geändert: 08:00 – 12:00 → 07:30 – 12:00", details);
        Assert.Contains("Kontostand am Ende des Tages", details);

        var abwesenheit = await App.WithDbAsync(db => db.Abwesenheiten.Select(a => a.Id).SingleAsync());
        Assert.Contains("zurückgezogen", await Senden("AbwesenheitLoeschen", "2026-07-20", new() { ["id"] = $"{abwesenheit}", ["von"] = "2026-07-20", ["bis"] = "2026-07-21" }));

        // Fremde Tage: für Mitarbeiter gesperrt, und die Personalabteilung stellt keine Anträge im Namen anderer.
        Assert.Equal(HttpStatusCode.Forbidden, (await browser.PostAsync("/", $"/Zeitkorrekturen?handler=Bemerkung&tag=2026-07-14&ma={anderer}", new() { ["text"] = "x" })).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await browser.GetAsync($"/Zeitkorrekturen?handler=Details&tag=2026-07-14&ma={anderer}")).Status);
        await App.AddUserAsync("hr", Rolle.Personal);
        var hr = await App.LoginAsync("hr");
        Assert.Equal(HttpStatusCode.Forbidden, (await hr.PostAsync("/", $"/Zeitkorrekturen?handler=Umbuchen&tag=2026-07-14&ma={id}", new() { ["quelle"] = "Wegezeit", ["stunden"] = "1:00" })).Status);
        Assert.DoesNotContain("Freigabe beantragen", (await hr.GetAsync($"/Zeitkorrekturen?tag=2026-07-14&ma={id}")).Html);
    }

    [Fact]
    public async Task Von_Hand_eingetragene_Zeiten_sind_gekennzeichnet_gestempelte_nicht()
    {
        var id = await App.AddUserAsync("m1");
        await StempelnAsync(id, TerminalAktion.Kommen);
        App.Uhr.Utc += TimeSpan.FromHours(4);
        await StempelnAsync(id, TerminalAktion.Gehen);
        async Task<(bool, bool)> VonHand() => await App.WithDbAsync(async db =>
        {
            var b = await db.Zeitbuchungen.OrderBy(b => b.Id).FirstAsync();
            return (b.BeginnVonHand, b.EndeVonHand);
        });
        Assert.Equal((false, false), await VonHand());

        var buchung = await App.WithDbAsync(db => db.Zeitbuchungen.SingleAsync());
        Erfolg(await SpeichernAsync(id, Heute, false, Zeile("08:00", "11:45", buchung.Id)));
        Assert.Equal((false, true), await VonHand());
        Erfolg(await SpeichernAsync(id, Heute, false, Zeile("07:45", "11:45", buchung.Id)));
        Assert.Equal((true, true), await VonHand());

        Erfolg(await SpeichernAsync(id, Heute.AddDays(-1), false, Zeile("08:00", "12:00")));
        Assert.Equal(2, await App.WithDbAsync(db => db.Zeitbuchungen.CountAsync(b => b.BeginnVonHand && b.EndeVonHand)));
        Assert.Contains("class=\"zeit hand\"", (await (await App.LoginAsync("m1")).GetAsync("/Zeitkorrekturen")).Html);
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
