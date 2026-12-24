using System.Text.Json;
using GevitasZeiterfassung.Data;
using GevitasZeiterfassung.Models;
using GevitasZeiterfassung.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GevitasZeiterfassung.Tests;

public class PostgresTests(PostgresServer server) : NotbetriebTests(server), IClassFixture<PostgresServer>;

public class SqlServerTests(SqlServerLokal server) : NotbetriebTests(server), IClassFixture<SqlServerLokal>;

/// <summary>Hauptdatenbank mit SQLite-Kopie für den Notbetrieb. Die Tests schalten den Server mitten im Betrieb ab.</summary>
public abstract class NotbetriebTests(ITestserver server)
{
    private readonly string _datenbank = $"test_{Guid.NewGuid():N}";

    private TestApp Starten(string? sqlite = null, bool behalten = false)
    {
        Skip.If(server.Fehlt is not null, server.Fehlt);
        var haupt = (server.Anbieter, server.Verbindung(_datenbank));
        return sqlite is null ? new TestApp { Haupt = haupt } : new TestApp { Haupt = haupt, DbPath = sqlite, DateiBehalten = behalten };
    }

    [SkippableFact]
    public async Task Neue_Datenbank_wird_angelegt_und_bekommt_alles_aus_der_SQLite_Datei()
    {
        using var bisher = new TestApp { Haupt = null };
        var chef = await bisher.AddUserAsync("chef", Rolle.Fuehrungskraft);
        var id = await bisher.AddUserAsync("7", vorgesetzter: chef, email: "mia@example.com");
        await StempelnAsync(bisher, id, TerminalAktion.Kommen);

        using var app = Starten(bisher.DbPath);
        Assert.Equal([chef, id], await app.WithDbAsync(db => db.Mitarbeiter.OrderBy(m => m.Id).Select(m => m.Id).ToListAsync()));
        Assert.False(await app.WithDbAsync(db => Task.FromResult(db.Database.IsSqlite())));
        Assert.Equal("/", (await (await app.LoginAsync("mia@example.com")).GetAsync("/")).Pfad);

        // Die Nummern gehen dort weiter, wo SQLite aufgehört hat.
        Assert.True(await app.AddUserAsync("8") > id);
        await GleichAsync(app);
    }

    [SkippableFact]
    public async Task Jede_Aenderung_landet_auch_in_der_Kopie()
    {
        using var app = Starten();
        var id = await app.AddUserAsync("7");
        await StempelnAsync(app, id, TerminalAktion.Kommen);
        await GleichAsync(app);

        // Auch was an der Anwendung vorbei in der Hauptdatenbank passiert.
        await app.WithDbAsync(db => db.Database.ExecuteSqlRawAsync("""UPDATE "Users" SET "Abteilung" = 'Vertrieb'; DELETE FROM "Zeits";"""));
        await GleichAsync(app);
        await using var kopie = Kopie(app);
        Assert.Equal(("Vertrieb", 0), ((await kopie.Mitarbeiter.SingleAsync()).Abteilung, await kopie.Zeitbuchungen.CountAsync()));
    }

    [SkippableFact]
    public async Task Faellt_die_Hauptdatenbank_aus_geht_es_mit_SQLite_weiter_und_danach_ist_alles_uebertragen()
    {
        using var app = Starten();
        var id = await app.AddUserAsync("7");
        await app.AddUserAsync("hr", Rolle.Personal);
        var browser = await app.LoginAsync("7");
        await StempelnAsync(app, id, TerminalAktion.Kommen);
        await GleichAsync(app);

        server.Abschalten();
        try
        {
            // Die erste Anfrage läuft noch gegen den abgeschalteten Server. Sie geht trotzdem nicht verloren.
            app.Uhr.Utc += TimeSpan.FromHours(4);
            Assert.Contains("Eingestempelt", (await browser.GetAsync("/Terminal")).Html);
            Assert.True(app.Services.GetRequiredService<Datenbankstand>().Notbetrieb);
            var antwort = await browser.PostAsync("/Terminal", "/Terminal?handler=Stempeln", new() { ["aktion"] = "Gehen" });
            Assert.Contains("12:00", antwort.Html);
            Assert.True(await app.AddUserAsync("neu", vorgesetzter: id) > 10_000);
            Assert.Equal("OK", (await app.NewBrowser().GetAsync("/health")).Html);

            // Nur Administratoren erfahren davon, für alle anderen geht es einfach weiter.
            await app.AddUserAsync("admin", Rolle.Administrator);
            Assert.Contains("Notbetrieb", (await (await app.LoginAsync("admin")).GetAsync("/")).Html);
            Assert.DoesNotContain("Notbetrieb", (await browser.GetAsync("/")).Html);
        }
        finally
        {
            server.Einschalten();
        }

        await BisAsync(() => Task.FromResult(!app.Services.GetRequiredService<Datenbankstand>().Notbetrieb));
        await GleichAsync(app);
        Assert.Equal(new TimeOnly(12, 0), await app.WithDbAsync(db => db.Zeitbuchungen.Select(z => z.Ende).SingleAsync()));
        Assert.Equal(id, await app.WithDbAsync(db => db.Mitarbeiter.Where(m => m.Personalnummer == "neu").Select(m => m.VorgesetzterId).SingleAsync()));
        await app.AddUserAsync("danach");
        await GleichAsync(app);
    }

    [SkippableFact]
    public async Task Verbindung_bricht_mitten_in_einem_Formular_ab()
    {
        using var app = Starten();
        await app.AddUserAsync("7");
        var browser = await app.LoginAsync("7");
        await browser.GetAsync("/Terminal");
        await GleichAsync(app);

        // Erst die Seite mit dem Formular holen, dann den Server abschalten, dann absenden.
        var antwort = await browser.PostAsync("/Terminal", "/Terminal?handler=Stempeln", new() { ["aktion"] = "Kommen" }, vorDemAbsenden: server.Abschalten);
        server.Einschalten();
        Assert.Contains("Eingestempelt", antwort.Html);
        await BisAsync(() => Task.FromResult(!app.Services.GetRequiredService<Datenbankstand>().Notbetrieb));
        await GleichAsync(app);
        Assert.Equal(1, await app.WithDbAsync(db => db.Zeitbuchungen.CountAsync()));
    }

    [SkippableFact]
    public async Task Start_ohne_Hauptdatenbank_und_Aenderungen_auf_beiden_Seiten()
    {
        var sqlite = Path.Combine(Path.GetTempPath(), $"gevitas-test-{Guid.NewGuid():N}.db");
        int a, b;
        using (var app = Starten(sqlite, behalten: true))
        {
            (a, b) = (await app.AddUserAsync("a"), await app.AddUserAsync("b"));
            await GleichAsync(app);
        }

        server.Abschalten();
        try
        {
            using (var app = Starten(sqlite, behalten: true))
            {
                // Zwei Neue, die gegenseitig aufeinander verweisen, und eine Nummer, die in der Hauptdatenbank gleich jemand anders bekommt.
                var (x, y) = (await app.AddUserAsync("x"), await app.AddUserAsync("y"));
                await app.WithDbAsync(db => db.Mitarbeiter.Where(m => m.Id == x).ExecuteUpdateAsync(s => s.SetProperty(m => m.VorgesetzterId, y)));
                await app.WithDbAsync(db => db.Mitarbeiter.Where(m => m.Id == y).ExecuteUpdateAsync(s => s.SetProperty(m => m.AbweichenderGenehmigerId, x)));
                await app.AddUserAsync("doppelt");
                await app.WithDbAsync(db => db.Mitarbeiter.Where(m => m.Id == a || m.Id == b).ExecuteUpdateAsync(s => s.SetProperty(m => m.Abteilung, "Notbetrieb")));
            }

            // Ein Neustart im Notbetrieb verliert nichts.
            using (var app = Starten(sqlite, behalten: true))
            {
                await StempelnAsync(app, a, TerminalAktion.Kommen);
            }
        }
        finally
        {
            server.Einschalten();
        }

        await using (ApplicationDbContext haupt = server.Anbieter == "Postgres"
            ? new PostgresDbContext(new DbContextOptionsBuilder<PostgresDbContext>().UseNpgsql(server.Verbindung(_datenbank)).Options)
            : new SqlServerDbContext(new DbContextOptionsBuilder<SqlServerDbContext>().UseSqlServer(server.Verbindung(_datenbank), sql => sql.EnableRetryOnFailure()).Options))
        {
            await haupt.Database.ExecuteSqlRawAsync("""UPDATE "Users" SET "Abteilung" = 'Später' WHERE "Personalnummer" = 'b'; UPDATE "Users" SET "Personalnummer" = 'doppelt' WHERE "Personalnummer" = 'b';""");
        }

        using (var app = Starten(sqlite))
        {
            var personen = await app.WithDbAsync(db => db.Mitarbeiter.ToDictionaryAsync(m => m.Id));
            Assert.Equal(("Notbetrieb", "Später"), (personen[a].Abteilung, personen[b].Abteilung));
            Assert.Equal(["a", "doppelt", "x", "y"], personen.Values.Select(p => p.Personalnummer).Order());
            var (x, y) = (personen.Values.Single(p => p.Personalnummer == "x"), personen.Values.Single(p => p.Personalnummer == "y"));
            Assert.Equal((y.Id, x.Id), (x.VorgesetzterId, y.AbweichenderGenehmigerId));
            Assert.Equal(1, await app.WithDbAsync(db => db.Zeitbuchungen.CountAsync(z => z.MitarbeiterId == a)));
            await GleichAsync(app);
        }
    }

    [SkippableFact]
    public async Task Faellt_die_Hauptdatenbank_mehrmals_hintereinander_aus_geht_nichts_verloren()
    {
        using var app = Starten();
        var stand = app.Services.GetRequiredService<Datenbankstand>();
        for (var i = 1; i <= 3; i++)
        {
            server.Abschalten();
            await BisAsync(() => Task.FromResult(stand.Notbetrieb));
            for (var j = 0; j < 20; j++)
            {
                await app.AddUserAsync($"{i}-{j}");
            }

            // Kaum da, schon wieder weg: Das trifft die Rückübertragung an einer beliebigen Stelle.
            server.Einschalten();
            await Task.Delay(i * 150);
            server.Abschalten();
            server.Einschalten();
            await BisAsync(() => Task.FromResult(!stand.Notbetrieb));
            await GleichAsync(app);
        }

        Assert.Equal(60, await app.WithDbAsync(db => db.Mitarbeiter.CountAsync()));
    }

    [SkippableFact]
    public async Task Fremde_SQLite_Datei_wird_gesichert_und_durch_die_Hauptdatenbank_ersetzt()
    {
        using (var app = Starten())
        {
            await app.AddUserAsync("richtig");
        }

        using var fremd = new TestApp { Haupt = null };
        await fremd.AddUserAsync("fremd");
        using (var app = Starten(fremd.DbPath))
        {
            Assert.Equal("richtig", await app.WithDbAsync(db => db.Mitarbeiter.Select(m => m.Personalnummer).SingleAsync()));
            await GleichAsync(app);
            var sicherung = Assert.Single(Directory.GetFiles(Path.GetTempPath(), Path.GetFileName(fremd.DbPath) + ".abgleich-*.bak"));
            await using var alt = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite($"Data Source={sicherung};Pooling=False").Options);
            Assert.Equal("fremd", await alt.Mitarbeiter.Select(m => m.Personalnummer).SingleAsync());
        }
    }

    private static Task<Ergebnis> StempelnAsync(TestApp app, int id, TerminalAktion aktion) => app.MitAsync((BuchungsService s) => s.TerminalAsync(id, aktion));

    private static ApplicationDbContext Kopie(TestApp app) => new(app.Services.GetRequiredService<DbContextOptions<ApplicationDbContext>>());

    /// <summary>Beide Datenbanken enthalten nach kurzer Zeit in allen Tabellen dieselben Zeilen.</summary>
    private static async Task GleichAsync(TestApp app)
    {
        await using var kopie = Kopie(app);
        await using var haupt = app.Services.GetRequiredService<Hauptdatenbank>().Oeffnen();
        var unterschiede = new List<string>();
        await BisAsync(async () =>
        {
            unterschiede.Clear();
            foreach (var tabelle in Tabelle.Alle(kopie.Model))
            {
                var (hier, dort) = (Zeilen(await tabelle.LesenAsync(kopie)), Zeilen(await tabelle.LesenAsync(haupt)));
                unterschiede.AddRange(hier.Except(dort).Select(z => $"nur in SQLite: {tabelle.Name} {z}").Concat(dort.Except(hier).Select(z => $"nur in der Hauptdatenbank: {tabelle.Name} {z}")));
            }

            return unterschiede.Count == 0;
        }, () => string.Join('\n', unterschiede));

        static List<string> Zeilen(IEnumerable<object> zeilen) => zeilen.Select(z => JsonSerializer.Serialize(z, z.GetType())).ToList();
    }

    private static async Task BisAsync(Func<Task<bool>> bedingung, Func<string>? meldung = null)
    {
        for (var i = 0; i < 200; i++)
        {
            try
            {
                if (await bedingung())
                {
                    return;
                }
            }
            catch (Exception e) when (Abgleich.IstVerbindungsfehler(e))
            {
                // Eine Verbindung von vor dem Ausfall, die nächste ist neu.
            }

            await Task.Delay(100);
        }

        Assert.Fail(meldung?.Invoke() ?? "Zeit abgelaufen.");
    }
}
