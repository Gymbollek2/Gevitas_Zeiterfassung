using GevitasZeiterfassung.Models;
using GevitasZeiterfassung.Options;
using GevitasZeiterfassung.Services;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace GevitasZeiterfassung.Data;

public static class DatabaseSetup
{
    private const string ErsteMigration = "20250401143613_zeiterfassung";

    public static void AddDatabase(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("DefaultConnection")
            ?? throw new InvalidOperationException("ConnectionStrings:DefaultConnection fehlt.");

        switch (configuration["Database:Provider"])
        {
            case "SqlServer":
                services.AddDbContext<ApplicationDbContext, SqlServerDbContext>(options =>
                    options.UseSqlServer(connectionString, sql => sql.EnableRetryOnFailure()));
                break;
            case null or "" or "Sqlite":
                services.AddDbContext<ApplicationDbContext>(options => options.UseSqlite(connectionString));
                break;
            case var provider:
                throw new InvalidOperationException($"Database:Provider '{provider}' ist unbekannt (Sqlite oder SqlServer).");
        }
    }

    /// <summary>Bringt die Datenbank beim Start auf den aktuellen Stand.</summary>
    public static async Task InitializeDatabaseAsync(this WebApplication app)
    {
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        if (db.Database.IsSqlite())
        {
            await PrepareSqliteAsync(db, app.Logger);
        }

        await db.Database.MigrateAsync();

        var users = scope.ServiceProvider.GetRequiredService<UserService>();
        await users.UpgradeLegacyPasswordsAsync();
        await AbwesenheitsartenAbgleichenAsync(db, app.Services.GetRequiredService<IOptions<ZeiterfassungOptions>>().Value);
        await EnsureAdminAsync(db, users, app);

        var uhr = app.Services.GetRequiredService<Uhr>();
        var grenze = uhr.Jetzt.AddDays(-app.Services.GetRequiredService<IOptions<ZeiterfassungOptions>>().Value.BenachrichtigungenAufbewahrenTage);
        await db.Benachrichtigungen.Where(b => b.Gelesen && b.ErstelltAm < grenze).ExecuteDeleteAsync();
    }

    private static async Task PrepareSqliteAsync(ApplicationDbContext db, ILogger logger)
    {
        var path = Path.GetFullPath(new SqliteConnectionStringBuilder(db.Database.GetConnectionString()).DataSource);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        if (!File.Exists(path))
        {
            return;
        }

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
