using System.Net;
using System.Text.RegularExpressions;
using GevitasZeiterfassung.Data;
using GevitasZeiterfassung.Models;
using GevitasZeiterfassung.Services;
using GevitasZeiterfassung.Services.Email;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;

namespace GevitasZeiterfassung.Tests;

public class TestUhr : TimeProvider
{
    public DateTimeOffset Utc { get; set; } = new(2026, 7, 15, 6, 0, 0, TimeSpan.Zero); // 08:00 Uhr in Berlin

    public override DateTimeOffset GetUtcNow() => Utc;
}

public class TestEmailSender : IEmailSender
{
    public List<EmailNachricht> Gesendet { get; } = [];
    public string? Absender => "test@example.com";

    public Task SendAsync(EmailNachricht nachricht, CancellationToken cancellationToken)
    {
        lock (Gesendet)
        {
            Gesendet.Add(nachricht);
        }

        return Task.CompletedTask;
    }
}

/// <summary>Die echte Anwendung mit eigener SQLite-Datei, steuerbarer Uhr und abgefangenen Mails.</summary>
public class TestApp : WebApplicationFactory<Program>
{
    public const string Passwort = "Test-Passwort-1";

    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"gevitas-test-{Guid.NewGuid():N}.db");

    /// <summary>Andere Datenbankdatei verwenden, um einen Neustart nachzustellen.</summary>
    public string DbPath { get => _dbPath; init => _dbPath = value; }

    /// <summary>Die Datei nach dem Beenden für den nächsten Start liegen lassen.</summary>
    public bool DateiBehalten { get; init; }

    /// <summary>
    /// Hauptdatenbank mit Anbieter und Verbindung, ohne arbeitet die Anwendung nur mit SQLite. Mit TEST_POSTGRES (zum Beispiel „Host=localhost;Username=postgres“)
    /// laufen alle Tests gegen einen echten Server, jeder in einer eigenen Datenbank.
    /// </summary>
    public (string Anbieter, string Verbindung)? Haupt { get; init; } =
        Environment.GetEnvironmentVariable("TEST_POSTGRES") is { Length: > 0 } server ? ("Postgres", $"{server};Database=test_{Guid.NewGuid():N}") : null;

    public string Umgebung { get; init; } = "Testing";
    public string AdminPasswort { get; init; } = "";
    public TestUhr Uhr { get; } = new();
    public TestEmailSender Emails { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(Umgebung);
        builder.UseSetting("ErsterAdmin:Passwort", AdminPasswort);
        builder.UseSetting("ConnectionStrings:Sqlite", $"Data Source={_dbPath}");
        builder.UseSetting($"ConnectionStrings:{Haupt?.Anbieter ?? "Postgres"}", Haupt?.Verbindung);
        builder.UseSetting("Database:Provider", Haupt?.Anbieter ?? "Sqlite");
        builder.UseSetting("Database:AbgleichSekunden", "1");
        builder.UseSetting("Email:Versand", "Aus");
        builder.UseSetting("Email:AppUrl", "https://zeit.example.com/");
        builder.ConfigureTestServices(services =>
        {
            services.AddSingleton<TimeProvider>(Uhr);
            services.AddSingleton<IEmailSender>(Emails);
        });
    }

    /// <summary>Alle beginnen am Montag, dem 13.07.2026. „Heute“ ist Mittwoch, der 15.07.2026.</summary>
    public async Task<int> AddUserAsync(string personalnummer, Rolle rolle = Rolle.Mitarbeiter, int? vorgesetzter = null, string? email = null)
    {
        await using var scope = Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var person = new Mitarbeiter
        {
            Personalnummer = personalnummer, Vorname = "Mia", Nachname = personalnummer, Rolle = rolle, VorgesetzterId = vorgesetzter, Email = email,
            Eintrittsdatum = new DateOnly(2020, 1, 1), ErfassungAb = new DateOnly(2026, 7, 13)
        };
        scope.ServiceProvider.GetRequiredService<UserService>().SetPassword(person, Passwort);
        db.Mitarbeiter.Add(person);
        await db.SaveChangesAsync();
        return person.Id;
    }

    /// <summary>Ruft einen Dienst der Anwendung auf, jedes Mal mit frischem Datenbankkontext wie bei einer Anfrage.</summary>
    public async Task<T> MitAsync<TDienst, T>(Func<TDienst, Task<T>> aktion) where TDienst : notnull
    {
        await using var scope = Services.CreateAsyncScope();
        return await aktion(scope.ServiceProvider.GetRequiredService<TDienst>());
    }

    public async Task<T> WithDbAsync<T>(Func<ApplicationDbContext, Task<T>> action)
    {
        await using var scope = Services.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<ApplicationDbContext>());
    }

    public Browser NewBrowser() => new(CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") }));

    /// <param name="kennung">Personalnummer oder E-Mail-Adresse.</param>
    public async Task<Browser> LoginAsync(string kennung, string passwort = Passwort)
    {
        var browser = NewBrowser();
        await browser.PostAsync("/Login", "/Login", new() { ["Kennung"] = kennung, ["Passwort"] = passwort });
        return browser;
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        SqliteConnection.ClearAllPools();
        foreach (var datei in DateiBehalten ? [] : Directory.GetFiles(Path.GetTempPath(), Path.GetFileName(_dbPath) + "*"))
        {
            File.Delete(datei);
        }
    }
}

public record Antwort(HttpStatusCode Status, string Pfad, string Html);

/// <summary>Verhält sich wie ein Browser: merkt sich Cookies, folgt Weiterleitungen und schickt das Formular-Token mit.</summary>
public partial class Browser(HttpClient client)
{
    public async Task<Antwort> GetAsync(string url) => await ReadAsync(await client.GetAsync(url));

    /// <param name="formUrl">Seite, von der das Formular stammt.</param>
    public async Task<Antwort> PostAsync(string formUrl, string url, Dictionary<string, string>? felder = null, Action? vorDemAbsenden = null)
    {
        felder ??= [];
        var token = TokenRegex().Match((await GetAsync(formUrl)).Html);
        if (token.Success)
        {
            felder["__RequestVerificationToken"] = token.Groups[1].Value;
        }

        vorDemAbsenden?.Invoke();
        return await ReadAsync(await client.PostAsync(url, new FormUrlEncodedContent(felder)));
    }

    /// <summary>Seitenquelltext, ohne HTML-Maskierungen aufzulösen.</summary>
    public Task<string> GetRawAsync(string url) => client.GetStringAsync(url);

    public async Task<Antwort> PostWithoutTokenAsync(string url) => await ReadAsync(await client.PostAsync(url, null));

    private static async Task<Antwort> ReadAsync(HttpResponseMessage response) => new(
        response.StatusCode,
        response.RequestMessage!.RequestUri!.PathAndQuery,
        WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync()));

    [GeneratedRegex("__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)")]
    private static partial Regex TokenRegex();
}
