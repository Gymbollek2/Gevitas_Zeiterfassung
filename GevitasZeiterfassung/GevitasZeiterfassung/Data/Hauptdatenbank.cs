using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace GevitasZeiterfassung.Data;

/// <summary>Die Hauptdatenbank mit allem, was sich für den <see cref="Abgleich"/> zwischen Postgres und Azure SQL unterscheidet.</summary>
public abstract class Hauptdatenbank
{
    public abstract string Name { get; }

    /// <summary>SQL für den spätesten Zeitpunkt einer Gruppe, als Text in UTC.</summary>
    public abstract string ZeitpunktAlsText { get; }

    public abstract ApplicationDbContext Oeffnen();

    /// <summary>Datenbank, aus der beim ersten Mal alles übernommen wird. Ohne kommt der Inhalt aus der SQLite-Datei.</summary>
    public virtual ApplicationDbContext? BisherigeOeffnen() => null;

    /// <summary>Legt neue Tabellen und Felder an, bei Bedarf auch die Datenbank selbst.</summary>
    public virtual Task AktualisierenAsync(ApplicationDbContext db) => db.Database.MigrateAsync();

    /// <summary>Verwirft gemerkte Verbindungen, die nach einem Ausfall tot sein können.</summary>
    public abstract void VerbindungenVerwerfen(ApplicationDbContext db);

    /// <summary>Legt die Merker und für jede Tabelle einen Trigger an, der geänderte Zeilen mitschreibt.</summary>
    public abstract Task EinrichtenAsync(ApplicationDbContext db, IReadOnlyList<Tabelle> tabellen);

    /// <summary>Wartet, bis laufende Änderungen fertig sind, und hält neue bis zum Ende der Transaktion an. Lesen geht weiter.</summary>
    public abstract Task AndereAnhaltenAsync(ApplicationDbContext db);

    /// <summary>Nach dem Kopieren mit festen Nummern: Neue Zeilen bekommen Nummern hinter der höchsten.</summary>
    public abstract Task NummernFortsetzenAsync(ApplicationDbContext db, IReadOnlyList<Tabelle> tabellen);
}

public class PostgresHauptdatenbank(DbContextOptions<PostgresDbContext> optionen) : Hauptdatenbank
{
    public override string Name => "Postgres";

    public override string ZeitpunktAlsText => """to_char(max("Zeitpunkt") AT TIME ZONE 'UTC', 'YYYY-MM-DD HH24:MI:SS.MS')""";

    public override ApplicationDbContext Oeffnen() => new PostgresDbContext(optionen);

    public override void VerbindungenVerwerfen(ApplicationDbContext db) => NpgsqlConnection.ClearPool((NpgsqlConnection)db.Database.GetDbConnection());

    public override async Task EinrichtenAsync(ApplicationDbContext db, IReadOnlyList<Tabelle> tabellen)
    {
        await db.Database.ExecuteSqlRawAsync("""
            CREATE TABLE IF NOT EXISTS "Aenderungen" (
                "Nr" bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY, "Tabelle" text NOT NULL, "Schluessel" text NOT NULL,
                "Zeitpunkt" timestamp with time zone NOT NULL DEFAULT clock_timestamp());
            CREATE TABLE IF NOT EXISTS "Abgleich" ("Kennung" uuid NOT NULL, "BereinigtBis" bigint NOT NULL);
            INSERT INTO "Abgleich" SELECT gen_random_uuid(), 0 WHERE NOT EXISTS (SELECT 1 FROM "Abgleich");
            CREATE OR REPLACE FUNCTION aenderung_merken() RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN
                INSERT INTO "Aenderungen" ("Tabelle", "Schluessel")
                VALUES (TG_TABLE_NAME, CASE TG_OP WHEN 'DELETE' THEN to_jsonb(OLD) ELSE to_jsonb(NEW) END ->> TG_ARGV[0]);
                RETURN NULL;
            END $$;
            """);
        foreach (var t in tabellen)
        {
            await Abgleich.AusfuehrenAsync(db, $"""
                CREATE OR REPLACE TRIGGER aenderung_merken AFTER INSERT OR UPDATE OR DELETE ON "{t.Name}"
                FOR EACH ROW EXECUTE FUNCTION aenderung_merken('{t.Schluesselspalte}')
                """);
        }
    }

    public override Task AndereAnhaltenAsync(ApplicationDbContext db) =>
        db.Database.ExecuteSqlRawAsync("""LOCK TABLE "Aenderungen" IN SHARE ROW EXCLUSIVE MODE""");

    public override async Task NummernFortsetzenAsync(ApplicationDbContext db, IReadOnlyList<Tabelle> tabellen)
    {
        foreach (var t in tabellen.Where(t => t.Nummeriert))
        {
            await Abgleich.AusfuehrenAsync(db, $"""
                SELECT setval(nr, GREATEST(nextval(nr), (SELECT COALESCE(max("{t.Schluesselspalte}"), 0) + 1 FROM "{t.Name}")), false)
                FROM pg_get_serial_sequence('"{t.Name}"', '{t.Schluesselspalte}') AS nr
                """);
        }
    }
}

public class SqlServerHauptdatenbank(DbContextOptions<SqlServerDbContext> optionen, IConfiguration konfiguration) : Hauptdatenbank
{
    public override string Name => "Azure SQL";

    public override string ZeitpunktAlsText => """CONVERT(varchar(23), max("Zeitpunkt"), 121)""";

    public override ApplicationDbContext Oeffnen() => new SqlServerDbContext(optionen);

    public override ApplicationDbContext? BisherigeOeffnen() => konfiguration.GetConnectionString("Bisherige") is { Length: > 0 } verbindung
        ? new SqlServerDbContext(new DbContextOptionsBuilder<SqlServerDbContext>().UseSqlServer(verbindung, sql => sql.EnableRetryOnFailure()).Options)
        : null;

    public override async Task AktualisierenAsync(ApplicationDbContext db)
    {
        if (new SqlConnectionStringBuilder(db.Database.GetConnectionString()).DataSource.Contains(".database.windows.net"))
        {
            // In Azure nie selbst eine Datenbank anlegen, die wäre kostenpflichtig. Gibt es sie nicht, schlägt schon das Verbinden fehl.
            await db.Database.OpenConnectionAsync();
        }

        await base.AktualisierenAsync(db);
    }

    public override void VerbindungenVerwerfen(ApplicationDbContext db) => SqlConnection.ClearPool((SqlConnection)db.Database.GetDbConnection());

    public override async Task EinrichtenAsync(ApplicationDbContext db, IReadOnlyList<Tabelle> tabellen)
    {
        await db.Database.ExecuteSqlRawAsync("""
            IF OBJECT_ID('Aenderungen') IS NULL CREATE TABLE "Aenderungen" (
                "Nr" bigint IDENTITY PRIMARY KEY, "Tabelle" nvarchar(128) NOT NULL, "Schluessel" nvarchar(100) NOT NULL,
                "Zeitpunkt" datetime2(3) NOT NULL DEFAULT SYSUTCDATETIME());
            IF OBJECT_ID('Abgleich') IS NULL CREATE TABLE "Abgleich" ("Kennung" uniqueidentifier NOT NULL, "BereinigtBis" bigint NOT NULL);
            INSERT INTO "Abgleich" SELECT NEWID(), 0 WHERE NOT EXISTS (SELECT 1 FROM "Abgleich");
            """);
        foreach (var t in tabellen)
        {
            await Abgleich.AusfuehrenAsync(db, $"""
                CREATE OR ALTER TRIGGER "{SqlServerDbContext.Trigger(t.Name)}" ON "{t.Name}" AFTER INSERT, UPDATE, DELETE AS
                BEGIN
                    SET NOCOUNT ON;
                    INSERT INTO "Aenderungen" ("Tabelle", "Schluessel")
                    SELECT '{t.Name}', CAST("{t.Schluesselspalte}" AS nvarchar(100)) FROM inserted
                    UNION SELECT '{t.Name}', CAST("{t.Schluesselspalte}" AS nvarchar(100)) FROM deleted;
                END
                """);
        }
    }

    public override Task AndereAnhaltenAsync(ApplicationDbContext db) =>
        db.Database.ExecuteSqlRawAsync("""DECLARE @letzte bigint = (SELECT max("Nr") FROM "Aenderungen" WITH (TABLOCKX, HOLDLOCK))""");

    public override async Task NummernFortsetzenAsync(ApplicationDbContext db, IReadOnlyList<Tabelle> tabellen)
    {
        foreach (var t in tabellen.Where(t => t.Nummeriert))
        {
            var schluessel = db.Model.GetEntityTypes().Single(e => e.GetTableName() == t.Name).FindPrimaryKey()!.Properties.Single();
            var folge = schluessel.GetDefaultValueSql()!["NEXT VALUE FOR ".Length..]; // steht so in der Migration
            await Abgleich.AusfuehrenAsync(db, $"""
                DECLARE @naechste bigint = (SELECT COALESCE(max("{t.Schluesselspalte}"), 0) + 1 FROM "{t.Name}");
                IF @naechste > (SELECT CAST(current_value AS bigint) FROM sys.sequences WHERE object_id = OBJECT_ID('{folge}'))
                BEGIN
                    DECLARE @sql nvarchar(200) = N'ALTER SEQUENCE {folge} RESTART WITH ' + CAST(@naechste AS nvarchar(20));
                    EXEC (@sql);
                END
                """);
        }
    }
}
