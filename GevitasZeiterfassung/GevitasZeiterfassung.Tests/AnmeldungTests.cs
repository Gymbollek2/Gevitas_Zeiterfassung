using System.Net;
using System.Text;
using GevitasZeiterfassung.Models;
using GevitasZeiterfassung.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GevitasZeiterfassung.Tests;

public class AnmeldungTests : AppTests
{
    [Fact]
    public async Task Ohne_Anmeldung_kommt_man_nur_auf_die_Loginseite()
    {
        foreach (var url in new[] { "/", "/Einstellungen", "/Zeitkorrekturen", "/Antraege/Genehmigen", "/Mitarbeiter", "/Mitarbeiter/Bearbeiten", "/Email" })
        {
            Assert.StartsWith("/Login", (await App.NewBrowser().GetAsync(url)).Pfad);
        }

        Assert.Equal(HttpStatusCode.OK, (await App.NewBrowser().GetAsync("/health")).Status);
    }

    [Fact]
    public async Task Falsches_Passwort_wird_abgelehnt_und_nach_zehn_Versuchen_gesperrt()
    {
        await App.AddUserAsync("m1");
        var browser = App.NewBrowser();
        var falsch = new Dictionary<string, string> { ["Personalnummer"] = "m1", ["Passwort"] = "falsch" };
        for (var i = 0; i < 10; i++)
        {
            Assert.Contains("ist falsch", (await browser.PostAsync("/Login", "/Login", falsch)).Html);
        }

        falsch["Passwort"] = TestApp.Passwort;
        Assert.Contains("Zu viele Fehlversuche", (await browser.PostAsync("/Login", "/Login", falsch)).Html);
    }

    [Fact]
    public async Task Passwortaenderung_Sperre_und_Loeschen_melden_andere_Geraete_sofort_ab()
    {
        var id = await App.AddUserAsync("m1");
        await App.AddUserAsync("chef", Rolle.Administrator);
        var geraet1 = await App.LoginAsync("m1");
        var geraet2 = await App.LoginAsync("m1");

        await geraet1.PostAsync("/Einstellungen", "/Einstellungen?handler=Passwort", new()
        {
            ["aktuell"] = TestApp.Passwort, ["neu"] = "Neues-Passwort-2", ["wiederholung"] = "Neues-Passwort-2"
        });
        Assert.Equal("/", (await geraet1.GetAsync("/")).Pfad);
        Assert.StartsWith("/Login", (await geraet2.GetAsync("/")).Pfad);

        await App.WithDbAsync(db => db.Mitarbeiter.Where(m => m.Id == id).ExecuteUpdateAsync(s => s.SetProperty(m => m.Aktiv, false)));
        Assert.StartsWith("/Login", (await geraet1.GetAsync("/")).Pfad);
        await App.WithDbAsync(db => db.Mitarbeiter.Where(m => m.Id == id).ExecuteUpdateAsync(s => s.SetProperty(m => m.Aktiv, true)));
        geraet1 = await App.LoginAsync("m1", "Neues-Passwort-2");
        Assert.Equal("/", (await geraet1.GetAsync("/")).Pfad);

        var admin = await App.LoginAsync("chef");
        await admin.PostAsync($"/Mitarbeiter/Bearbeiten/{id}", $"/Mitarbeiter/Bearbeiten/{id}?handler=Entfernen");
        Assert.StartsWith("/Login", (await geraet1.GetAsync("/")).Pfad);
    }

    [Fact]
    public async Task Formulare_ohne_Token_werden_abgelehnt()
    {
        await App.AddUserAsync("m1");
        var browser = await App.LoginAsync("m1");
        Assert.Equal(HttpStatusCode.BadRequest, (await browser.PostWithoutTokenAsync("/?handler=Stempeln&aktion=Kommen")).Status);
        Assert.Equal(0, await App.WithDbAsync(db => db.Zeitbuchungen.CountAsync()));
    }

    [Fact]
    public async Task Alte_Base64_Passwoerter_werden_gehasht()
    {
        await App.AddUserAsync("alt");
        await App.WithDbAsync(db => db.Mitarbeiter.ExecuteUpdateAsync(s =>
            s.SetProperty(u => u.PasswortHash, Convert.ToBase64String(Encoding.UTF8.GetBytes("abc")))));
        await using (var scope = App.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<UserService>().UpgradeLegacyPasswordsAsync();
        }

        Assert.Equal("/", (await (await App.LoginAsync("alt", "abc")).GetAsync("/")).Pfad);
        Assert.StartsWith("AQAAAA", (await App.WithDbAsync(db => db.Mitarbeiter.SingleAsync())).PasswortHash);
    }

    [Theory]
    [InlineData("Development", "/")]
    [InlineData("Production", "/Login")]
    public async Task Admin_aus_den_appsettings_gilt_bei_vorhandener_Datenbank_nur_lokal(string umgebung, string erwartet)
    {
        await App.AddUserAsync("admin", Rolle.Administrator);

        using var neustart = new TestApp { DbPath = App.DbPath, Umgebung = umgebung, AdminPasswort = "Aus-den-appsettings" };
        var seite = await (await neustart.LoginAsync("admin", "Aus-den-appsettings")).GetAsync("/");
        Assert.Equal(erwartet, seite.Pfad.Split('?')[0]);
    }

    [Fact]
    public async Task Bei_leerer_Datenbank_entsteht_der_erste_Admin_und_muss_sein_Passwort_aendern()
    {
        using var app = new TestApp { Umgebung = "Production", AdminPasswort = "Start-Passwort" };
        Assert.Equal("/Einstellungen", (await (await app.LoginAsync("admin", "Start-Passwort")).GetAsync("/")).Pfad);
    }
}
