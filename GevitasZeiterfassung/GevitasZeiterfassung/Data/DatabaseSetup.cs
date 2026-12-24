using GevitasZeiterfassung.Models;
using GevitasZeiterfassung.Options;
using GevitasZeiterfassung.Services;
using Microsoft.Data.SqlClient;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;

namespace GevitasZeiterfassung.Data;

public static class DatabaseSetup
{
    private const string ErsteMigration = "20250401143613_zeiterfassung";

    /// <summary>Sekunden für den Verbindungsaufbau. Danach übernimmt der Notbetrieb.</summary>
    private const int HoechstensWarten = 5;

    public static void AddDatabase(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddSingleton<Datenbankstand>();
        string Verbindung(string name) => configuration.GetConnectionString(name) ?? throw new InvalidOperationException($"ConnectionStrings:{name} fehlt.");
        switch (configuration["Database:Provider"])
        {
            case null or "" or "Postgres":
                var postgres = new NpgsqlConnectionStringBuilder(Verbindung("Postgres"));
                postgres.Timeout = Math.Min(postgres.Timeout, HoechstensWarten);
                services.AddHauptdatenbank<PostgresHauptdatenbank, PostgresDbContext>(options => options.UseNpgsql(postgres.ConnectionString), Verbindung("Sqlite"));
                break;
            case "SqlServer":
                var sqlServer = new SqlConnectionStringBuilder(Verbindung("SqlServer")) { ConnectTimeout = HoechstensWarten, ConnectRetryCount = 0, PoolBlockingPeriod = PoolBlockingPeriod.NeverBlock };
                services.AddHauptdatenbank<SqlServerHauptdatenbank, SqlServerDbContext>(options => options.UseSqlServer(sqlServer.ConnectionString), Verbindung("Sqlite"));
                break;
            case "Sqlite":
                services.AddDbContext<ApplicationDbContext>(options => options.UseSqlite(Verbindung("Sqlite")));
                break;
            case var provider:
                throw new InvalidOperationException($"Database:Provider '{provider}' ist unbekannt (Postgres, SqlServer oder Sqlite).");
        }
    }

    /// <summary>Hauptdatenbank mit SQLite-Kopie für den Notbetrieb.</summary>
    private static void AddHauptdatenbank<THaupt, TContext>(this IServiceCollection services, Action<DbContextOptionsBuilder> haupt, string sqlite)
        where THaupt : Hauptdatenbank where TContext : ApplicationDbContext
    {
        services.AddSingleton<Hauptdatenbank, THaupt>();
        services.AddSingleton<AenderungMelden>();
        services.AddSingleton<Abgleich>();
        services.AddHostedService<AbgleichService>();
        services.AddDbContext<TContext>((dienste, options) =>
        {
            haupt(options);
            options.AddInterceptors(dienste.GetRequiredService<AenderungMelden>());
        }, optionsLifetime: ServiceLifetime.Singleton);
        services.AddDbContext<ApplicationDbContext>(options => options.UseSqlite(sqlite), optionsLifetime: ServiceLifetime.Singleton);

        // Ersetzt die Registrierung darüber: Jede Anfrage bekommt die Datenbank, mit der gerade gearbeitet wird.
        services.AddScoped<ApplicationDbContext>(dienste => dienste.GetRequiredService<Datenbankstand>().Notbetrieb
            ? new ApplicationDbContext(dienste.GetRequiredService<DbContextOptions<ApplicationDbContext>>())
            : dienste.GetRequiredService<TContext>());
    }

    /// <summary>Fällt die Hauptdatenbank während einer Anfrage aus, wiederholt der Browser sie, und dann antwortet die SQLite-Kopie.</summary>
    public static void UseNotbetrieb(this WebApplication app)
    {
        if (app.Services.GetService<Abgleich>() is not { } abgleich)
        {
            return;
        }

        app.Use(async (context, next) =>
        {
            try
            {
                await next(context);
            }
            catch (Exception e) when (!context.Response.HasStarted && (Abgleich.IstHauptdatenbankfehler(e) || Abgleich.IstKopieGesperrt(e)))
            {
                var notbetrieb = await abgleich.AusfallPruefenAsync(e);
                if (!notbetrieb && !Abgleich.IstVerbindungsfehler(e) && !Abgleich.IstKopieGesperrt(e))
                {
                    throw;
                }

                context.Response.Clear();

                // Status 307: Der Browser schickt auch Formulare mit allen Eingaben noch einmal.
                context.Response.Redirect(context.Request.PathBase + context.Request.Path + context.Request.QueryString, permanent: false, preserveMethod: true);
            }
        });
    }

    /// <summary>Bringt die Datenbanken beim Start auf den aktuellen Stand.</summary>
    public static async Task InitializeDatabaseAsync(this WebApplication app)
    {
        if (app.Services.GetService<Abgleich>() is { } abgleich)
        {
            await abgleich.StartenAsync();
        }

        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        if (app.Configuration["Database:Provider"] == "Sqlite")
        {
            await SqliteAktualisierenAsync(db, app.Logger);
            await Abgleich.SqliteTriggerEntfernenAsync(db);
        }

        var users = scope.ServiceProvider.GetRequiredService<UserService>();
        await users.UpgradeLegacyPasswordsAsync();
        await AbwesenheitsartenAbgleichenAsync(db, app.Services.GetRequiredService<IOptions<ZeiterfassungOptions>>().Value);
        await EnsureAdminAsync(db, users, app);

        var uhr = app.Services.GetRequiredService<Uhr>();
        var grenze = uhr.Jetzt.AddDays(-app.Services.GetRequiredService<IOptions<ZeiterfassungOptions>>().Value.BenachrichtigungenAufbewahrenTage);
        await db.Benachrichtigungen.Where(b => b.Gelesen && b.ErstelltAm < grenze).ExecuteDeleteAsync();
    }

    public static string SqlitePfad(ApplicationDbContext db) =>
        Path.GetFullPath(new SqliteConnectionStringBuilder(db.Database.GetConnectionString()).DataSource);

    public static async Task SqliteAktualisierenAsync(ApplicationDbContext db, ILogger logger)
    {
        var path = SqlitePfad(db);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        if (File.Exists(path))
        {
            await SqliteVorbereitenAsync(db, path, logger);
        }

        // MigrateAsync schreibt immer in die Datei, auch wenn es nichts zu tun gibt.
        if ((await db.Database.GetPendingMigrationsAsync()).Any())
        {
            await db.Database.MigrateAsync();
        }
    }

    private static async Task SqliteVorbereitenAsync(ApplicationDbContext db, string path, ILogger logger)
    {
        // Ältere Datenbanken wurden mit einer inzwischen ersetzten Migration angelegt. Die Tabellen sind identisch,
        // ohne diesen Eintrag würde EF sie aber noch einmal anlegen wollen und abbrechen.
        var hasUsers = await db.Database
            .SqlQuery<int>($"SELECT COUNT(*) AS Value FROM sqlite_master WHERE type = 'table' AND name = 'Users'")
            .SingleAsync() > 0;
        if (hasUsers && !(await db.Database.GetAppliedMigrationsAsync()).Contains(ErsteMigration))
        {
            await db.Database.ExecuteSqlAsync(
                $"INSERT INTO __EFMigrationsHistory (MigrationId, ProductVersion) VALUES ({ErsteMigration}, '9.0.3')");
        }

        if (hasUsers && (await db.Database.GetPendingMigrationsAsync()).Any())
        {
            await Abgleich.SqliteTriggerEntfernenAsync(db);

            // Bricht eine Migration ab, bleibt ihre Sperre stehen, und die nächste würde ewig darauf warten.
            await db.Database.ExecuteSqlRawAsync("DROP TABLE IF EXISTS __EFMigrationsLock");
            var backup = $"{path}.{DateTime.UtcNow:yyyyMMdd-HHmmss}.bak";
            await db.Database.ExecuteSqlAsync($"VACUUM INTO {backup}");
            logger.LogInformation("Datenbank vor der Aktualisierung gesichert: {Backup}", backup);
        }
    }

    /// <summary>Übernimmt die Abwesenheitsarten aus den Einstellungen. Entfallene bleiben für alte Einträge erhalten, sind aber nicht mehr wählbar.</summary>
    private static async Task AbwesenheitsartenAbgleichenAsync(ApplicationDbContext db, ZeiterfassungOptions options)
    {
        var vorhandene = await db.Abwesenheitsarten.ToDictionaryAsync(a => a.Code);
        foreach (var art in vorhandene.Values)
        {
            art.Aktiv = false;
        }

        foreach (var (sortierung, option) in options.Abwesenheitsarten.Index())
        {
            var art = vorhandene.GetValueOrDefault(option.Code) ?? db.Abwesenheitsarten.Add(new Abwesenheitsart { Code = option.Code }).Entity;
            art.Name = option.Name;
            art.Farbe = option.Farbe;
            art.Wirkung = option.Wirkung;
            art.ZaehltAlsUrlaub = option.ZaehltAlsUrlaub;
            art.MaxKalendertage = option.MaxKalendertage;
            art.NachweisErforderlich = option.NachweisErforderlich;
            art.NurPersonal = option.NurPersonal;
            art.UmbuchenNach = option.UmbuchenNach;
            art.Sortierung = sortierung;
            art.Aktiv = true;
        }

        await db.SaveChangesAsync();
    }

    /// <summary>
    /// Legt den Admin aus ErsterAdmin:* an, wenn es noch keine Benutzer gibt. In der Entwicklungsumgebung gelten
    /// diese Zugangsdaten immer, auch wenn die lokale Datenbank schon einen Admin mit anderem Passwort enthält.
    /// </summary>
    private static async Task EnsureAdminAsync(ApplicationDbContext db, UserService users, WebApplication app)
    {
        var isDevelopment = app.Environment.IsDevelopment();
        var hasUsers = await db.Mitarbeiter.AnyAsync();
        if (hasUsers && !isDevelopment)
        {
            return;
        }

        var password = app.Configuration["ErsterAdmin:Passwort"];
        if (string.IsNullOrEmpty(password))
        {
            if (!hasUsers)
            {
                app.Logger.LogWarning("Es gibt noch keine Benutzer. ErsterAdmin:Passwort setzen und neu starten, um einen Admin anzulegen.");
            }

            return;
        }

        var personalnummer = app.Configuration["ErsterAdmin:Personalnummer"] ?? "admin";
        var admin = await db.Mitarbeiter.FirstOrDefaultAsync(m => m.Personalnummer == personalnummer);
        if (admin is null)
        {
            var heute = app.Services.GetRequiredService<Uhr>().Heute;
            admin = new Mitarbeiter
            {
                Personalnummer = personalnummer,
                Vorname = "Admin",
                Nachname = "Gevitas",
                Eintrittsdatum = new DateOnly(heute.Year, 1, 1),
                ErfassungAb = heute
            };
            db.Mitarbeiter.Add(admin);
        }
        else if (admin is { Rolle: Rolle.Administrator, Aktiv: true } && !admin.PasswortAendern && users.CheckPassword(admin, password))
        {
            return;
        }

        users.SetPassword(admin, password);
        admin.Rolle = Rolle.Administrator;
        admin.Aktiv = true;
        admin.PasswortAendern = !isDevelopment;
        await db.SaveChangesAsync();
        app.Logger.LogInformation("Admin '{Personalnummer}' mit den Zugangsdaten aus ErsterAdmin eingerichtet.", personalnummer);
    }
}
