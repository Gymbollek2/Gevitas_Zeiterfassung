using GevitasZeiterfassung.Models;
using GevitasZeiterfassung.Services;
using GevitasZeiterfassung.Services.Email;
using Microsoft.EntityFrameworkCore;

namespace GevitasZeiterfassung.Tests;

/// <summary>Bereichsleitung (gbl) → Führungskraft (chef) → Mitarbeiter (ma), dazu die Personalabteilung (hr).</summary>
public class AntraegeTests : AppTests, IAsyncLifetime
{
    private static readonly DateOnly Mo = new(2026, 8, 3), Fr = new(2026, 8, 7);
    private int _gbl, _chef, _ma, _hr;

    public async Task InitializeAsync()
    {
        _gbl = await App.AddUserAsync("gbl", Rolle.Fuehrungskraft);
        _chef = await App.AddUserAsync("chef", Rolle.Fuehrungskraft, _gbl, "chef@example.com");
        _ma = await App.AddUserAsync("ma", vorgesetzter: _chef, email: "ma@example.com");
        _hr = await App.AddUserAsync("hr", Rolle.Personal);
    }

    Task IAsyncLifetime.DisposeAsync() => Task.CompletedTask;

    private Task<T> MitAntraegen<T>(Func<AntragsService, Task<T>> aktion) => App.MitAsync(aktion);

    private Task<Ergebnis> BeantragenAsync(DateOnly von, DateOnly bis, string art = "U", int? person = null) =>
        MitAntraegen(s => s.AbwesenheitBeantragenAsync(person ?? _ma, von, bis, art, null));

    private Task<Ergebnis> EntscheidenAsync(int wer, Rolle rolle, bool ja, string? bemerkung = null) =>
        MitAntraegen(async s => await s.EntscheidenAsync(wer, rolle, (await LetzterAsync()).Id, ja, bemerkung));

    private Task<Antrag> LetzterAsync() => App.WithDbAsync(db => db.Antraege.AsNoTracking().Include(a => a.Abwesenheit).OrderBy(a => a.Id).LastAsync());

    [Fact]
    public async Task Urlaub_geht_an_die_Fuehrungskraft_und_wird_per_Mail_beantwortet()
    {
        Erfolg(await BeantragenAsync(Mo, Fr));
        Assert.Equal(_chef, (await LetzterAsync()).GenehmigerId);
        Fehler(await EntscheidenAsync(_ma, Rolle.Mitarbeiter, true), "nicht zuständig");
        Fehler(await EntscheidenAsync(_hr, Rolle.Personal, true), "nicht zuständig");
        Erfolg(await EntscheidenAsync(_chef, Rolle.Fuehrungskraft, true, "Schönen <b>Urlaub</b>!"));
        Fehler(await EntscheidenAsync(_chef, Rolle.Fuehrungskraft, true), "schon entschieden");
        Assert.Equal(AbwesenheitsStatus.Genehmigt, (await LetzterAsync()).Abwesenheit!.Status);
        Assert.Equal(480, (await TagAsync(_ma, Mo)).Ergebnis.ArbeitszeitMinuten);

        await WaitForMailsAsync(2);
        var (anfrage, antwort) = (App.Emails.Gesendet[0], App.Emails.Gesendet[1]);
        Assert.Equal(("chef@example.com", "Mia ma beantragt: Urlaub, 03.08.2026 – 07.08.2026"), (anfrage.An, anfrage.Betreff));
        Assert.Contains("(5 Arbeitstage)", anfrage.Text);
        Assert.Equal(("ma@example.com", "Genehmigt: Urlaub, 03.08.2026 – 07.08.2026"), (antwort.An, antwort.Betreff));
        Assert.Contains("schöne Zeit", antwort.Text);
        Assert.Contains($"cid:{Mailvorlage.IconId}", antwort.Html);
        Assert.NotEmpty(Mailvorlage.Icon);
        Assert.Contains("&lt;b&gt;Urlaub&lt;/b&gt;", antwort.Html);
        Assert.DoesNotContain("<b>Urlaub</b>", antwort.Html);
    }

    [Fact]
    public async Task Ablehnung_braucht_eine_Begruendung()
    {
        await BeantragenAsync(Mo, Mo);
        Fehler(await EntscheidenAsync(_chef, Rolle.Fuehrungskraft, false, " "), "begründe die Ablehnung");
        Erfolg(await EntscheidenAsync(_chef, Rolle.Fuehrungskraft, false, "Projektphase"));
        Assert.Equal(AbwesenheitsStatus.Abgelehnt, (await LetzterAsync()).Abwesenheit!.Status);
        Erfolg(await BeantragenAsync(Mo, Mo)); // die Tage sind wieder frei
    }

    [Fact]
    public async Task Vertretung_Abwesenheit_und_fehlende_Fuehrungskraft_bestimmen_wer_entscheidet()
    {
        await BeantragenAsync(Mo, Mo, person: _gbl);
        Assert.Null((await LetzterAsync()).GenehmigerId);
        Erfolg(await EntscheidenAsync(_hr, Rolle.Personal, true));

        await MitAntraegen(s => s.AbwesenheitBeantragenAsync(_chef, Heute, Heute, "U", null, durchPersonal: true));
        await BeantragenAsync(Mo, Mo);
        Assert.Equal(_gbl, (await LetzterAsync()).GenehmigerId);

        await App.WithDbAsync(db => db.Mitarbeiter.Where(m => m.Id == _ma).ExecuteUpdateAsync(s => s.SetProperty(m => m.AbweichenderGenehmigerId, _hr)));
        await BeantragenAsync(Fr, Fr);
        Assert.Equal(_hr, (await LetzterAsync()).GenehmigerId);
    }

    [Fact]
    public async Task Urlaub_und_Krankheit_werden_geprueft()
    {
        Fehler(await BeantragenAsync(Mo, Mo.AddDays(60)), "Dein Urlaub reicht nicht");
        Erfolg(await BeantragenAsync(Mo, Fr));
        Assert.False((await BeantragenAsync(Fr, Fr.AddDays(3), "GZ")).Erfolg); // überschneidet sich

        var krank = new DateOnly(2026, 7, 13);
        Assert.False((await BeantragenAsync(krank, krank.AddDays(3), "KO")).Erfolg);
        Erfolg(await BeantragenAsync(krank, krank.AddDays(1), "KO"));
        Assert.False((await BeantragenAsync(krank.AddDays(2), krank.AddDays(3), "KO")).Erfolg); // zusammen vier Tage
        Fehler(await BeantragenAsync(krank.AddDays(2), krank.AddDays(3), "KA"), "Bitte wähle eine Art"); // nur für die Personalabteilung
        Erfolg(await BeantragenAsync(krank.AddDays(2), krank.AddDays(3), "KR"));
    }

    [Fact]
    public async Task Ein_einzelner_Tag_laesst_sich_mit_Genehmigung_aus_dem_Urlaub_nehmen()
    {
        await BeantragenAsync(Mo, Fr);
        await EntscheidenAsync(_chef, Rolle.Fuehrungskraft, true);
        var id = (await LetzterAsync()).AbwesenheitId!.Value;
        Erfolg(await MitAntraegen(s => s.AbwesenheitLoeschenAsync(_ma, id, Mo.AddDays(2), Mo.AddDays(2), "doch gearbeitet")));
        Assert.NotNull((await TagAsync(_ma, Mo.AddDays(2))).Ergebnis.Abwesenheit); // gilt bis zur Genehmigung weiter
        Erfolg(await EntscheidenAsync(_chef, Rolle.Fuehrungskraft, true));

        var tage = await TageAsync(_ma, Mo, Fr);
        Assert.Equal([true, true, false, true, true], tage.Select(t => t.Ergebnis.Abwesenheit is not null));
    }

    [Fact]
    public async Task Offener_Antrag_laesst_sich_nur_von_der_eigenen_Person_zurueckziehen()
    {
        await BeantragenAsync(Mo, Fr);
        var id = (await LetzterAsync()).Id;
        Assert.False((await MitAntraegen(s => s.ZurueckziehenAsync(_chef, id))).Erfolg);
        Erfolg(await MitAntraegen(s => s.ZurueckziehenAsync(_ma, id)));
        Assert.Equal(0, await MitAntraegen(s => s.AnzahlZuGenehmigenAsync(_chef, Rolle.Fuehrungskraft)));
        Assert.Null((await TagAsync(_ma, Mo)).Ergebnis.Abwesenheit);
    }

    [Fact]
    public async Task Freigabe_gilt_sofort_und_wird_bei_Ablehnung_entzogen()
    {
        var gestern = Heute.AddDays(-1);
        await AddZeitAsync(_ma, gestern, "07:00", "12:00");
        await AddZeitAsync(_ma, gestern, "12:45", "19:00");
        Assert.Equal(600, (await TagAsync(_ma, gestern)).Ergebnis.ArbeitszeitMinuten);
        Erfolg(await MitAntraegen(s => s.FreigabeBeantragenAsync(_ma, gestern, [AntragsArt.ArbeitUeber10Stunden], "Release")));
        Assert.Equal(660, (await TagAsync(_ma, gestern)).Ergebnis.ArbeitszeitMinuten);
        Erfolg(await EntscheidenAsync(_chef, Rolle.Fuehrungskraft, false, "Nicht abgesprochen"));
        Assert.Equal(600, (await TagAsync(_ma, gestern)).Ergebnis.ArbeitszeitMinuten);
    }

    [Fact]
    public async Task Urlaubsuebertrag_braucht_zwei_Genehmigungen_und_geht_nur_Anfang_des_Jahres()
    {
        Fehler(await MitAntraegen(s => s.UebertragBeantragenAsync(_ma, null)), "nur vom 01.01.2026");
        App.Uhr.Utc = new DateTimeOffset(2027, 2, 10, 8, 0, 0, TimeSpan.Zero);
        Erfolg(await MitAntraegen(s => s.UebertragBeantragenAsync(_ma, "Projektabschluss")));

        Erfolg(await EntscheidenAsync(_chef, Rolle.Fuehrungskraft, true));
        var antrag = await LetzterAsync();
        Assert.Equal((AntragsStatus.Offen, 2, _gbl), (antrag.Status, antrag.Stufe, antrag.GenehmigerId!.Value));
        Fehler(await EntscheidenAsync(_chef, Rolle.Fuehrungskraft, true), "nicht zuständig");
        Erfolg(await EntscheidenAsync(_gbl, Rolle.Fuehrungskraft, true));
        Assert.Equal(new DateOnly(2027, 5, 31), (await App.MitAsync((UrlaubService s) => s.UebersichtAsync(_ma))).Verfall);
    }

    [Fact]
    public async Task Neue_Fuehrungskraft_uebernimmt_offene_Antraege()
    {
        await BeantragenAsync(Mo, Fr);
        await App.WithDbAsync(db => db.Mitarbeiter.Where(m => m.Id == _ma).ExecuteUpdateAsync(s => s.SetProperty(m => m.VorgesetzterId, _gbl)));
        Assert.Equal(1, await MitAntraegen(s => s.GenehmigerAktualisierenAsync(_ma)));
        Assert.Equal(_gbl, (await LetzterAsync()).GenehmigerId);
        Assert.Equal(1, await App.WithDbAsync(db => db.Benachrichtigungen.CountAsync(b => b.MitarbeiterId == _gbl)));
    }

    [Fact]
    public async Task Antrag_laeuft_auch_ueber_die_Seiten_und_Fremde_koennen_ihn_nicht_entscheiden()
    {
        await App.AddUserAsync("andere", Rolle.Fuehrungskraft);
        var ma = await App.LoginAsync("ma");
        await ma.PostAsync("/Antraege/Abwesenheit", "/Antraege/Abwesenheit", new() { ["von"] = "2026-08-03", ["bis"] = "2026-08-07", ["art"] = "U", ["bemerkung"] = "Ostsee" });
        var url = $"/Antraege/Genehmigen?id={(await LetzterAsync()).Id}";

        var andere = await App.LoginAsync("andere");
        Assert.DoesNotContain("Ostsee", (await andere.GetAsync("/Antraege/Genehmigen?filter=Alle")).Html);
        await andere.PostAsync("/Antraege/Genehmigen", url, new() { ["genehmigen"] = "true" });
        Assert.Equal(AntragsStatus.Offen, (await LetzterAsync()).Status);

        var chef = await App.LoginAsync("chef");
        Assert.Contains("Ostsee", (await chef.GetAsync("/Antraege/Genehmigen")).Html);
        await chef.PostAsync("/Antraege/Genehmigen", url, new() { ["genehmigen"] = "true" });
        Assert.Contains("Genehmigt", (await ma.GetAsync("/Antraege?filter=Erledigt")).Html);
        Assert.Contains("Dein Antrag ist genehmigt", (await ma.GetAsync("/Benachrichtigungen")).Html);
    }

    [Fact]
    public async Task Gruppenkalender_verraet_den_Grund_nicht()
    {
        Erfolg(await MitAntraegen(s => s.AbwesenheitBeantragenAsync(_ma, Heute, Heute, "KA", "Grippe", durchPersonal: true)));
        var seite = (await (await App.LoginAsync("chef")).GetAsync("/Gruppenkalender")).Html;
        Assert.Contains("Mia ma", seite);
        Assert.DoesNotContain("Krank", seite);
        Assert.DoesNotContain("Grippe", seite);
    }
}
