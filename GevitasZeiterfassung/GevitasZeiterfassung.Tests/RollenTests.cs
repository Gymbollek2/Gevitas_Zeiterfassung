using System.Net;
using System.Text.RegularExpressions;
using GevitasZeiterfassung.Models;
using GevitasZeiterfassung.Pages;
using GevitasZeiterfassung.Services;
using Microsoft.EntityFrameworkCore;

namespace GevitasZeiterfassung.Tests;

public class RollenTests : AppTests
{
    private static Dictionary<string, string> Eingabe(string nummer, Rolle rolle = Rolle.Mitarbeiter, int? vorgesetzter = null) => new()
    {
        ["Eingabe.Personalnummer"] = nummer, ["Eingabe.Vorname"] = "Nina", ["Eingabe.Nachname"] = "Neu", ["Eingabe.Email"] = "nina@example.com",
        ["Eingabe.Rolle"] = rolle.ToString(), ["Eingabe.VorgesetzterId"] = vorgesetzter?.ToString() ?? "", ["Eingabe.Sollzeit"] = "7:30",
        ["Eingabe.Jahresurlaub"] = "28", ["Eingabe.Eintrittsdatum"] = "2026-07-01", ["Eingabe.ErfassungAb"] = "2026-07-15", ["Eingabe.Aktiv"] = "true"
    };

    private const string Bearbeiten = "/Mitarbeiter/Bearbeiten";

    [Theory]
    [InlineData(Rolle.Mitarbeiter, "/ /Terminal /Zeitkorrekturen /Kalender /Jahreskalender /Regelverletzungen /Antraege /Berichte /MeineDaten /Information /Einstellungen /Benachrichtigungen")]
    [InlineData(Rolle.Fuehrungskraft, "/Gruppenkalender /Antraege/Genehmigen")]
    [InlineData(Rolle.Personal, "/Mitarbeiter /Mitarbeiter/Bearbeiten /Gruppenkorrekturen /Kontokorrekturen")]
    [InlineData(Rolle.Administrator, "/Email")]
    public async Task Seiten_sind_erst_ab_der_passenden_Rolle_erreichbar(Rolle ab, string seiten)
    {
        foreach (var rolle in Enum.GetValues<Rolle>())
        {
            await App.AddUserAsync(rolle.ToString(), rolle);
            var browser = await App.LoginAsync(rolle.ToString());
            var menue = (await browser.GetAsync("/")).Html;
            foreach (var seite in seiten.Split(' '))
            {
                Assert.Equal((seite, rolle >= ab ? HttpStatusCode.OK : HttpStatusCode.Forbidden), (seite, (await browser.GetAsync(seite)).Status));
                Assert.False(rolle < ab && menue.Contains($"href=\"{seite}\""), $"{seite} steht im Menü von {rolle}");
            }
        }
    }

    [Fact]
    public async Task Jeder_Menuepunkt_fuehrt_von_jeder_Seite_ans_Ziel()
    {
        await App.AddUserAsync("admin", Rolle.Administrator);
        var browser = await App.LoginAsync("admin");
        var menue = Links((await browser.GetAsync("/")).Html);
        Assert.Equal(Menue.Alle.Count(), menue.Count);
        foreach (var (text, ziel) in menue)
        {
            // Ein leerer Link liefert keinen Fehler, er führt nur nirgendwohin. Deshalb zählt die Adresse, auf der man landet.
            var seite = await browser.GetAsync(ziel);
            Assert.Equal((text, HttpStatusCode.OK, ziel), (text, seite.Status, seite.Pfad));
        }

        // Aus einem geöffneten Bericht oder Mitarbeiter heraus darf dessen Nummer nicht in die Links geraten.
        foreach (var seite in new[] { "/Berichte/500", "/Berichte/539", $"{Bearbeiten}/1", "/Antraege/Genehmigen" })
        {
            Assert.Equal(menue, Links((await browser.GetAsync(seite)).Html));
        }

        static List<(string Text, string Ziel)> Links(string html)
        {
            var nav = Regex.Match(html, "<nav id=\"menue\".*?</nav>", RegexOptions.Singleline).Value;
            return [.. Regex.Matches(nav, "<a [^>]*href=\"([^\"]*)\"[^>]*>.*?</svg>\\s*([^<]+?)\\s*<", RegexOptions.Singleline)
                .Select(m => (m.Groups[2].Value, m.Groups[1].Value))];
        }
    }

    [Fact]
    public async Task Fremde_Daten_sieht_nur_wer_zustaendig_ist()
    {
        var chef = await App.AddUserAsync("chef", Rolle.Fuehrungskraft);
        var team = await App.AddUserAsync("team", vorgesetzter: chef);
        var fremd = await App.AddUserAsync("fremd");
        await App.AddUserAsync("hr", Rolle.Personal);
        var (alsTeam, alsChef, alsHr) = (await App.LoginAsync("team"), await App.LoginAsync("chef"), await App.LoginAsync("hr"));

        foreach (var seite in new[] { "/Zeitkorrekturen", "/Kalender", "/Jahreskalender", "/Berichte/500", "/Antraege/Abwesenheit" })
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await alsTeam.GetAsync($"{seite}?ma={fremd}")).Status);
            Assert.Equal(HttpStatusCode.Forbidden, (await alsChef.GetAsync($"{seite}?ma={team}")).Status);
            Assert.Equal(HttpStatusCode.OK, (await alsHr.GetAsync($"{seite}?ma={team}")).Status);
        }

        // Regelverletzungen und Salden sieht die Führungskraft für ihr Team, aber nicht für andere.
        Assert.Equal(HttpStatusCode.OK, (await alsChef.GetAsync($"/Regelverletzungen?ma={team}")).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await alsChef.GetAsync($"/Regelverletzungen?ma={fremd}")).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await alsTeam.GetAsync($"/Regelverletzungen?ma={chef}")).Status);
        var ampel = (await alsChef.GetAsync($"/Berichte/{BerichtService.SaldoAmpel}")).Html;
        Assert.Contains("team, Mia", ampel);
        Assert.DoesNotContain("fremd, Mia", ampel);
    }

    [Fact]
    public async Task Personalabteilung_legt_an_und_die_Person_setzt_ein_eigenes_Passwort()
    {
        var chef = await App.AddUserAsync("chef", Rolle.Fuehrungskraft, email: "chef@example.com");
        await App.AddUserAsync("hr", Rolle.Personal);
        var hr = await App.LoginAsync("hr");
        var liste = (await hr.PostAsync(Bearbeiten, Bearbeiten, Eingabe("77", vorgesetzter: chef))).Html;
        var startpasswort = Regex.Match(liste, "Startpasswort: (\\w{12})").Groups[1].Value;
        Assert.NotEmpty(startpasswort);
        Assert.Contains("Die Zugangsdaten gehen per E-Mail an nina@example.com.", liste);
        Assert.Contains("schon vergeben", (await hr.PostAsync(Bearbeiten, Bearbeiten, Eingabe("77"))).Html);
        Assert.Contains("E-Mail-Adresse gehört schon jemand anderem", (await hr.PostAsync(Bearbeiten, Bearbeiten, Eingabe("78"))).Html);

        var nina = await App.LoginAsync("77", startpasswort);
        Assert.Equal("/Einstellungen", (await nina.GetAsync("/")).Pfad);
        Assert.Equal("/Einstellungen", (await nina.GetAsync("/Zeitkorrekturen")).Pfad);
        Assert.Equal("/", (await nina.PostAsync("/Einstellungen", "/Einstellungen?handler=Passwort", new()
        {
            ["aktuell"] = startpasswort, ["neu"] = "mit:Doppel:Punkt", ["wiederholung"] = "mit:Doppel:Punkt"
        })).Pfad);
        Assert.Equal("/", (await (await App.LoginAsync("77", "mit:Doppel:Punkt")).GetAsync("/")).Pfad);

        var person = await App.WithDbAsync(db => db.Mitarbeiter.SingleAsync(m => m.Personalnummer == "77"));
        Assert.Equal((450, 28, chef), (person.SollMinutenProTag, person.Jahresurlaub, person.VorgesetzterId!.Value));

        await WaitForMailsAsync(3);
        Assert.Equal(["Dein Passwort ist geändert", "Dein Zugang zur Gevitas Zeiterfassung", "Neu in deinem Team: Nina Neu"], App.Emails.Gesendet.Select(m => m.Betreff).Order());
        var zugang = Assert.Single(App.Emails.Gesendet, m => m.Text.Contains(startpasswort) || m.Html.Contains(startpasswort));
        Assert.Equal(("nina@example.com", "Dein Zugang zur Gevitas Zeiterfassung"), (zugang.An, zugang.Betreff));
        Assert.Contains("Adresse: https://zeit.example.com\nPersonalnummer: 77\nStartpasswort: " + startpasswort, zugang.Text);
        Assert.Contains(">https://zeit.example.com</a>", zugang.Html);
        Assert.Contains(startpasswort, zugang.Html);
    }

    [Fact]
    public async Task Ohne_Mailadresse_steht_das_Startpasswort_nur_auf_der_Seite()
    {
        await App.AddUserAsync("hr", Rolle.Personal);
        var eingabe = Eingabe("79");
        eingabe["Eingabe.Email"] = "";
        var liste = (await (await App.LoginAsync("hr")).PostAsync(Bearbeiten, Bearbeiten, eingabe)).Html;
        Assert.Matches("Startpasswort: \\w{12}", liste);
        Assert.DoesNotContain("per E-Mail", liste);
        Assert.Empty(App.Emails.Gesendet);
    }

    [Fact]
    public async Task Personalabteilung_kann_keine_Administratoren_anlegen_oder_aendern()
    {
        var admin = await App.AddUserAsync("admin", Rolle.Administrator);
        await App.AddUserAsync("hr", Rolle.Personal);
        var hr = await App.LoginAsync("hr");
        Assert.Contains("nur von Administratoren", (await hr.PostAsync(Bearbeiten, Bearbeiten, Eingabe("77", Rolle.Administrator))).Html);
        foreach (var handler in new[] { "", "?handler=PasswortZuruecksetzen", "?handler=Entfernen" })
        {
            await hr.PostAsync("/", $"{Bearbeiten}/{admin}{handler}", Eingabe("admin"));
        }

        Assert.Equal("/", (await (await App.LoginAsync("admin")).GetAsync("/")).Pfad);
        Assert.Equal(Rolle.Administrator, (await App.WithDbAsync(db => db.Mitarbeiter.SingleAsync(m => m.Id == admin))).Rolle);
    }

    [Fact]
    public async Task Niemand_sperrt_sich_selbst_aus_oder_hinterlaesst_ein_Team_ohne_Fuehrungskraft()
    {
        var admin = await App.AddUserAsync("admin", Rolle.Administrator);
        var chef = await App.AddUserAsync("chef", Rolle.Fuehrungskraft);
        var team = await App.AddUserAsync("team", vorgesetzter: chef);
        var browser = await App.LoginAsync("admin");
        Assert.Contains("eigene Rolle kannst du nicht ändern", (await browser.PostAsync(Bearbeiten, $"{Bearbeiten}/{admin}", Eingabe("admin"))).Html);
        Assert.Equal(HttpStatusCode.NotFound, (await browser.PostAsync("/", $"{Bearbeiten}/{admin}?handler=Entfernen")).Status);
        Assert.Contains("noch für 1 Person zuständig", (await browser.PostAsync(Bearbeiten, $"{Bearbeiten}/{chef}", Eingabe("chef"))).Html);
        Assert.Contains("dürfen nicht selbst zum Team", (await browser.PostAsync(Bearbeiten, $"{Bearbeiten}/{chef}", Eingabe("chef", Rolle.Fuehrungskraft, team))).Html);

        await browser.PostAsync("/", $"{Bearbeiten}/{chef}?handler=Entfernen");
        Assert.Null((await App.WithDbAsync(db => db.Mitarbeiter.SingleAsync(m => m.Id == team))).VorgesetzterId);
    }

    [Fact]
    public async Task Listen_sind_deutsch_sortiert_und_lassen_sich_nach_Spalten_umsortieren()
    {
        foreach (var name in new[] { "Busch", "Zorn", "Böhm", "Brandt", "özil" })
        {
            await App.AddUserAsync(name);
        }

        await App.AddUserAsync("Personal", Rolle.Personal);
        var hr = await App.LoginAsync("Personal");
        foreach (var seite in new[] { "/Mitarbeiter", "/Gruppenkorrekturen?tag=2026-07-14", $"/Berichte/{BerichtService.SaldoAmpel}" })
        {
            var html = (await hr.GetAsync(seite)).Html;
            var tabelle = Regex.Match(html, "<table[^>]*sortierbar.*?</table>", RegexOptions.Singleline).Value;
            Assert.Equal(["Böhm", "Brandt", "Busch", "özil", "Personal", "Zorn"],
                Regex.Matches(tabelle, "(?:Mia (\\S+?)<|>(\\S+), Mia<)").Select(m => m.Groups[1].Value + m.Groups[2].Value));
        }

        Assert.DoesNotContain("sortierbar", (await hr.GetAsync($"/Berichte/{BerichtService.Monatsjournal}")).Html);
    }

    [Fact]
    public async Task Namen_werden_nicht_als_HTML_ausgefuehrt()
    {
        await App.AddUserAsync("<img src=x onerror=alert(1)>");
        await App.AddUserAsync("hr", Rolle.Personal);
        var hr = await App.LoginAsync("hr");
        Assert.Contains("&lt;img src=x", await hr.GetRawAsync("/Mitarbeiter"));
        Assert.DoesNotContain("<img src=x", await hr.GetRawAsync("/Mitarbeiter"));
    }
}
