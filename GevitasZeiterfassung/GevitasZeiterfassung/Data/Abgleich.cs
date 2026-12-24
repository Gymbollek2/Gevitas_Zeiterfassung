using System.Diagnostics;
using GevitasZeiterfassung.Models;
using Microsoft.Data.SqlClient;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace GevitasZeiterfassung.Data;

/// <summary>
/// Hält die Hauptdatenbank (Postgres oder Azure SQL) und die SQLite-Kopie gleich und schaltet zwischen beiden um.
/// <para>Beide Datenbanken schreiben über Trigger mit, welche Zeilen sich ändern. Im Normalbetrieb zieht die Kopie diese Zeilen nach.
/// Ist die Hauptdatenbank nicht erreichbar, arbeitet die Anwendung mit der Kopie weiter und überträgt deren Änderungen, sobald sie zurück ist.</para>
/// </summary>
public class Abgleich(Hauptdatenbank hauptdatenbank, DbContextOptions<ApplicationDbContext> sqliteOptionen, Datenbankstand stand, ILogger<Abgleich> logger)
{
    /// <summary>So weit springen die Nummern im Notbetrieb nach vorn, damit sie nie auf Nummern treffen, die in der Hauptdatenbank inzwischen vergeben wurden.</summary>
    private const int Nummernabstand = 10_000;

    private const int VerlaufAufbewahrenTage = 14;
    private const int SicherungenBehalten = 5;
    private const string KopieGesperrt = "Notbetrieb beendet";

    /// <summary>So lange wird beim Start auf eine gestörte SQLite-Datei gewartet.</summary>
    private static readonly TimeSpan KopieAbwarten = TimeSpan.FromSeconds(5);

    private readonly SemaphoreSlim _sperre = new(1, 1);

    /// <summary>Die SQLite-Datei war beim Start nicht benutzbar. Gearbeitet wird mit der Hauptdatenbank, die Kopie fehlt noch.</summary>
    public bool KopieFehlt => _kopieFehlt;

    private volatile bool _kopieFehlt;

    private IReadOnlyList<Tabelle>? _tabellen;

    private enum Zustand
    {
        /// <summary>Folgt der Hauptdatenbank. Schreiben darf nur der Abgleich, alles andere bricht ab.</summary>
        Kopie = 0,

        /// <summary>Die Anwendung arbeitet mit SQLite, jede Änderung wird vorgemerkt.</summary>
        Notbetrieb = 1,

        /// <summary>Der Abgleich schreibt gerade. Andere sehen diesen Zustand nie, er gilt nur innerhalb seiner Transaktion.</summary>
        Abgleich = 2
    }

    private record KopieStand(Zustand Zustand, string? Kennung, long Stand);

    private record HauptStand(string Kennung, long BereinigtBis, long Letzte);

    private record Aenderung(string Tabelle, string Schluessel, string Zeitpunkt);

    /// <summary>
    /// Beim Start: beide Datenbanken aktualisieren und festlegen, mit welcher gearbeitet wird.
    /// <para>Beim Hochladen einer neuen Version läuft die alte in Azure noch kurz weiter und benutzt dieselbe SQLite-Datei.
    /// Ist die Datei deshalb nicht benutzbar, startet die Anwendung ohne Kopie und holt sie später nach.</para>
    /// </summary>
    public async Task StartenAsync()
    {
        var beginn = Stopwatch.GetTimestamp();
        while (true)
        {
            try
            {
                await KopieEinrichtenAsync();
                try
                {
                    await VerbindenAsync();
                }
                catch (Exception e) when (!IstKopiefehler(e))
                {
                    await NotbetriebBeginnenAsync(e);
                }

                return;
            }
            catch (Exception e) when (IstKopiefehler(e))
            {
                if (IstKopieDefekt(e) || Stopwatch.GetElapsedTime(beginn) > KopieAbwarten)
                {
                    await OhneKopieStartenAsync(e);
                    return;
                }

                await Task.Delay(TimeSpan.FromSeconds(1));
            }
        }
    }

    private async Task KopieEinrichtenAsync()
    {
        await using var sqlite = new ApplicationDbContext(sqliteOptionen);
        await DatabaseSetup.SqliteAktualisierenAsync(sqlite, logger);

        // Auf Netzlaufwerken (Azure) funktioniert der sonst übliche WAL-Modus nicht.
        await sqlite.Database.ExecuteSqlRawAsync("PRAGMA journal_mode = DELETE");
        await SqliteEinrichtenAsync(sqlite);
    }

    private async Task OhneKopieStartenAsync(Exception grund)
    {
        logger.LogError(grund, "Die SQLite-Datei ist gerade nicht benutzbar. Die Anwendung startet ohne sie und holt die Kopie nach.");
        await using var db = hauptdatenbank.Oeffnen();
        await hauptdatenbank.AktualisierenAsync(db);
        await hauptdatenbank.EinrichtenAsync(db, Tabellen(db));
        if (!await db.Mitarbeiter.AnyAsync())
        {
            throw new InvalidOperationException("Die Hauptdatenbank ist leer und soll den Inhalt der SQLite-Datei bekommen. Ohne diese Datei geht es deshalb nicht weiter.", grund);
        }

        _kopieFehlt = true;
    }

    /// <summary>Holt nach, was beim Start nicht ging. Eine beschädigte Datei wird beiseitegelegt und durch eine neue ersetzt.</summary>
    private async Task KopieNachholenAsync()
    {
        await _sperre.WaitAsync();
        try
        {
            await KopieEinrichtenAsync();
        }
        catch (Exception e) when (IstKopieDefekt(e))
        {
            // Nur wenn die Hauptdatenbank da ist, sonst stünde die Anwendung mit einer leeren Kopie da.
            if (!await ErreichbarAsync())
            {
                throw;
            }

            await using (var sqlite = new ApplicationDbContext(sqliteOptionen))
            {
                var pfad = DatabaseSetup.SqlitePfad(sqlite);
                var beiseite = $"{pfad}.defekt-{DateTime.UtcNow:yyyyMMdd-HHmmss}.bak";
                SqliteConnection.ClearPool((SqliteConnection)sqlite.Database.GetDbConnection());
                File.Move(pfad, beiseite);
                if (File.Exists(pfad + "-journal"))
                {
                    File.Move(pfad + "-journal", beiseite + "-journal");
                }

                logger.LogError(e, "Die SQLite-Datei ist beschädigt. Sie liegt jetzt in {Beiseite}, die Kopie wird neu angelegt.", beiseite);
            }

            await KopieEinrichtenAsync();
        }
        finally
        {
            _sperre.Release();
        }

        await VerbindenAsync();
        _kopieFehlt = false;
        logger.LogWarning("Die SQLite-Kopie ist nachgeholt und wieder auf dem aktuellen Stand.");
    }

    /// <summary>Nach einem Fehler: Ist die Hauptdatenbank wirklich weg, warum auch immer, übernimmt die Kopie. Ein einzelner Aussetzer genügt dafür nicht.</summary>
    /// <returns>Ob jetzt mit der Kopie gearbeitet wird.</returns>
    public async Task<bool> AusfallPruefenAsync(Exception fehler)
    {
        if (!stand.Notbetrieb && !await ErreichbarAsync())
        {
            await NotbetriebBeginnenAsync(fehler);
        }

        return stand.Notbetrieb;
    }

    public async Task<bool> ErreichbarAsync()
    {
        try
        {
            await using var db = hauptdatenbank.Oeffnen();
            hauptdatenbank.VerbindungenVerwerfen(db);
            await db.Database.ExecuteSqlRawAsync("SELECT 1");
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Ein Fehler aus der Hauptdatenbank, egal welcher.</summary>
    public static bool IstHauptdatenbankfehler(Exception? e) =>
        e is not null && (e is NpgsqlException or SqlException || IstHauptdatenbankfehler(e.InnerException));

    /// <summary>Ein Fehler, bei dem es sich lohnt, es gleich noch einmal zu versuchen.</summary>
    public static bool IstVerbindungsfehler(Exception? e)
    {
        for (; e is not null; e = e.InnerException)
        {
            // Postgres: 28 = Anmeldung abgelehnt, 3D = Datenbank fehlt. SQL Server: -2 = Zeitüberschreitung, 1205 = Verklemmung,
            // 4060 und 18456 = Datenbank fehlt oder Anmeldung abgelehnt, 40613 = pausiert, 42119 = Gratiskontingent verbraucht, ab Stufe 17 Serverprobleme.
            if (e is NpgsqlException { IsTransient: true } or PostgresException { SqlState: ['2', '8', ..] or ['3', 'D', ..] }
                or SqlException { Number: -2 or 1205 or 4060 or 18456 or 40613 or 42119 } or SqlException { Class: >= 17 })
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Die SQLite-Datei macht Ärger, nicht die Hauptdatenbank.</summary>
    private static bool IstKopiefehler(Exception? e) =>
        !IstHauptdatenbankfehler(e) && e is not null && (e is SqliteException or IOException or UnauthorizedAccessException || IstKopiefehler(e.InnerException));

    /// <summary>SQLite meldet 11, wenn die Datei beschädigt ist, und 26, wenn sie gar keine Datenbank ist.</summary>
    private static bool IstKopieDefekt(Exception? e) =>
        e is not null && (e is SqliteException { SqliteErrorCode: 11 or 26 } || IstKopieDefekt(e.InnerException));

    /// <summary>Eine Anfrage wollte noch in die Kopie schreiben, obwohl inzwischen wieder die Hauptdatenbank dran ist.</summary>
    public static bool IstKopieGesperrt(Exception? e) =>
        e is not null && (e is SqliteException && e.Message.Contains(KopieGesperrt) || IstKopieGesperrt(e.InnerException));

    private async Task NotbetriebBeginnenAsync(Exception grund)
    {
        await _sperre.WaitAsync();
        try
        {
            if (stand.Notbetrieb)
            {
                return;
            }

            if (_kopieFehlt)
            {
                await KopieEinrichtenAsync();
            }

            await using var sqlite = new ApplicationDbContext(sqliteOptionen);
            await using var transaktion = await sqlite.Database.BeginTransactionAsync();
            if ((await KopieStandAsync(sqlite)).Zustand != Zustand.Notbetrieb)
            {
                foreach (var tabelle in Tabellen(sqlite).Where(t => t.Nummeriert))
                {
                    await sqlite.Database.ExecuteSqlAsync(
                        $"INSERT INTO sqlite_sequence (name, seq) SELECT {tabelle.Name}, 0 WHERE NOT EXISTS (SELECT 1 FROM sqlite_sequence WHERE name = {tabelle.Name})");
                    await sqlite.Database.ExecuteSqlAsync($"UPDATE sqlite_sequence SET seq = seq + {Nummernabstand} WHERE name = {tabelle.Name}");
                }

                await ZustandSetzenAsync(sqlite, Zustand.Notbetrieb);
            }

            await transaktion.CommitAsync();
            stand.Notbetrieb = true;
            _kopieFehlt = false;
            logger.LogError(grund, "{Datenbank} ist nicht erreichbar. Die Anwendung arbeitet im Notbetrieb mit SQLite weiter.", hauptdatenbank.Name);
        }
        finally
        {
            _sperre.Release();
        }
    }

    /// <summary>
    /// Verbindet mit der Hauptdatenbank, aktualisiert sie und überträgt, was im Notbetrieb dazugekommen ist.
    /// Danach arbeitet die Anwendung wieder mit ihr.
    /// </summary>
    public async Task VerbindenAsync()
    {
        await _sperre.WaitAsync();
        try
        {
            await using var db = hauptdatenbank.Oeffnen();
            await hauptdatenbank.AktualisierenAsync(db);
            await hauptdatenbank.EinrichtenAsync(db, Tabellen(db));

            await using var sqlite = new ApplicationDbContext(sqliteOptionen);
            var sicherung = await SichernAsync(sqlite, db);
            await using (var kopie = await sqlite.Database.BeginTransactionAsync())
            {
                await using var transaktion = await db.Database.BeginTransactionAsync();
                await hauptdatenbank.AndereAnhaltenAsync(db);
                await ZusammenfuehrenAsync(sqlite, db, sicherung);
                await transaktion.CommitAsync();
                await kopie.CommitAsync();
            }

            if (stand.Notbetrieb)
            {
                stand.Notbetrieb = false;
                logger.LogWarning("{Datenbank} ist wieder erreichbar, der Notbetrieb ist beendet.", hauptdatenbank.Name);
            }

            await NachziehenAsync(sqlite, db);
        }
        finally
        {
            _sperre.Release();
        }
    }

    /// <summary>Holt neue Änderungen aus der Hauptdatenbank in die Kopie.</summary>
    public async Task NachziehenAsync()
    {
        if (_kopieFehlt)
        {
            await KopieNachholenAsync();
            return;
        }

        await _sperre.WaitAsync();
        try
        {
            if (!stand.Notbetrieb)
            {
                await using var db = hauptdatenbank.Oeffnen();
                await using var sqlite = new ApplicationDbContext(sqliteOptionen);
                await NachziehenAsync(sqlite, db);
            }
        }
        finally
        {
            _sperre.Release();
        }
    }

    /// <summary>Löscht alte Einträge aus dem Änderungsverlauf. Eine Kopie, die noch weiter zurückliegt, wird beim nächsten Mal komplett neu geholt.</summary>
    public async Task VerlaufBereinigenAsync()
    {
        await using var db = hauptdatenbank.Oeffnen();
        await VerlaufLeerenAsync(db, DateTime.UtcNow.AddDays(-VerlaufAufbewahrenTage));
    }

    private static Task VerlaufLeerenAsync(ApplicationDbContext db, DateTime vor) => db.Database.ExecuteSqlAsync($"""
        UPDATE "Abgleich" SET "BereinigtBis" = COALESCE((SELECT max("Nr") FROM "Aenderungen" WHERE "Zeitpunkt" < {vor}), "BereinigtBis");
        DELETE FROM "Aenderungen" WHERE "Nr" <= (SELECT "BereinigtBis" FROM "Abgleich");
        """);

    // ---------- Zusammenführen und Nachziehen ----------

    private async Task ZusammenfuehrenAsync(ApplicationDbContext sqlite, ApplicationDbContext db, string? sicherung)
    {
        var kopie = await KopieStandAsync(sqlite);
        var hauptstand = await HauptStandAsync(db);
        var tabellen = Tabellen(sqlite);
        await ZustandSetzenAsync(sqlite, Zustand.Abgleich);

        if (!await db.Mitarbeiter.AnyAsync())
        {
            // Neue Hauptdatenbank: Sie bekommt alles, was schon da ist.
            await using var bisherige = kopie.Kennung is null ? hauptdatenbank.BisherigeOeffnen() : null;
            await Tabelle.LeerenAsync(tabellen, db);
            await Tabelle.AllesKopierenAsync(tabellen, bisherige ?? sqlite, db);
            await hauptdatenbank.NummernFortsetzenAsync(db, Tabellen(db));
            await VerlaufLeerenAsync(db, DateTime.UtcNow.AddDays(1));
            hauptstand = await HauptStandAsync(db);
            if (bisherige is null)
            {
                await sqlite.Database.ExecuteSqlAsync($"UPDATE Abgleich SET Kennung = {hauptstand.Kennung}, Stand = {hauptstand.Letzte}");
            }

            logger.LogInformation("{Datenbank} gefüllt: {Personen} Mitarbeiter, {Zeiten} Buchungen.", hauptdatenbank.Name, await db.Mitarbeiter.CountAsync(), await db.Zeitbuchungen.CountAsync());
        }
        else if (kopie.Zustand == Zustand.Notbetrieb && kopie.Kennung == hauptstand.Kennung)
        {
            await NotbetriebUebertragenAsync(sqlite, db, kopie, sicherung);
        }
        else if (sicherung is not null)
        {
            logger.LogWarning("Die SQLite-Datei gehörte nicht zu dieser Hauptdatenbank. Sie wird neu gefüllt, ihr alter Inhalt liegt in {Sicherung}.", sicherung);
        }

        await sqlite.Database.ExecuteSqlRawAsync("DELETE FROM Aenderungen");
        await ZustandSetzenAsync(sqlite, Zustand.Kopie);
    }

    private async Task NotbetriebUebertragenAsync(ApplicationDbContext sqlite, ApplicationDbContext db, KopieStand kopie, string? sicherung)
    {
        var tabellen = Tabellen(sqlite);
        var geaendert = await sqlite.Database
            .SqlQueryRaw<Aenderung>("SELECT Tabelle, Schluessel, max(Zeitpunkt) AS Zeitpunkt FROM Aenderungen GROUP BY Tabelle, Schluessel").ToListAsync();
        var abfrage = $$"""
            SELECT "Tabelle", "Schluessel", {{hauptdatenbank.ZeitpunktAlsText}} AS "Zeitpunkt"
            FROM "Aenderungen" WHERE "Nr" > {0} GROUP BY "Tabelle", "Schluessel"
            """;
        var inzwischen = (await db.Database.SqlQueryRaw<Aenderung>(abfrage, kopie.Stand).ToListAsync()).ToDictionary(a => (a.Tabelle, a.Schluessel), a => a.Zeitpunkt);

        // Haben andere dieselbe Zeile währenddessen in der Hauptdatenbank geändert, gilt die spätere Änderung.
        var ueberholt = geaendert.Where(a => inzwischen.TryGetValue((a.Tabelle, a.Schluessel), out var dort) && string.CompareOrdinal(dort, a.Zeitpunkt) > 0).ToList();
        var offen = geaendert.Except(ueberholt).Select(a => (a.Tabelle, a.Schluessel)).ToList();
        var anzahl = offen.Count;
        try
        {
            await Tabelle.ZeilenKopierenAsync(tabellen, sqlite, db, offen);
            offen.Clear();
        }
        catch (DbUpdateException e) when (!IstVerbindungsfehler(e))
        {
            // Mindestens eine Zeile passt nicht mehr dazu. Die anderen sollen trotzdem ankommen, deshalb einzeln und so lange, wie es weitergeht.
            for (var vorher = int.MaxValue; offen.Count > 0 && offen.Count < vorher;)
            {
                vorher = offen.Count;
                offen = await EinzelnUebertragenAsync(tabellen, sqlite, db, offen);
            }
        }

        await hauptdatenbank.NummernFortsetzenAsync(db, Tabellen(db));
        logger.LogWarning("Notbetrieb: {Anzahl} geänderte Zeilen übertragen.", anzahl - offen.Count);
        if (offen.Count > 0)
        {
            logger.LogError("Notbetrieb: {Anzahl} Zeilen passen nicht mehr zur Hauptdatenbank und wurden nicht übertragen: {Zeilen}. Der Stand davor liegt in {Sicherung}.",
                offen.Count, string.Join(", ", offen.Take(20).Select(o => $"{o.Tabelle} {o.Schluessel}")), sicherung);
        }

        // Was nicht übernommen wurde, soll auch in der Kopie wieder so aussehen wie in der Hauptdatenbank.
        await Tabelle.ZeilenKopierenAsync(tabellen, db, sqlite, offen.Concat(ueberholt.Select(a => (a.Tabelle, a.Schluessel))));
    }

    private static async Task<List<(string Tabelle, string Schluessel)>> EinzelnUebertragenAsync(
        IReadOnlyList<Tabelle> tabellen, ApplicationDbContext quelle, ApplicationDbContext ziel, List<(string Tabelle, string Schluessel)> zeilen)
    {
        var rest = new List<(string, string)>();
        foreach (var zeile in zeilen)
        {
            try
            {
                await Tabelle.ZeilenKopierenAsync(tabellen, quelle, ziel, [zeile]);
            }
            catch (DbUpdateException e) when (!IstVerbindungsfehler(e))
            {
                rest.Add(zeile);
            }
        }

        return rest;
    }

    private async Task NachziehenAsync(ApplicationDbContext sqlite, ApplicationDbContext db)
    {
        var kopie = await KopieStandAsync(sqlite);
        var hauptstand = await HauptStandAsync(db);
        if (kopie.Kennung == hauptstand.Kennung && kopie.Stand == hauptstand.Letzte)
        {
            return;
        }

        await using var lesen = await db.Database.BeginTransactionAsync();
        await hauptdatenbank.AndereAnhaltenAsync(db);
        hauptstand = await HauptStandAsync(db);
        await using var schreiben = await sqlite.Database.BeginTransactionAsync();
        await ZustandSetzenAsync(sqlite, Zustand.Abgleich);

        var tabellen = Tabellen(sqlite);
        var komplett = kopie.Kennung != hauptstand.Kennung || kopie.Stand < hauptstand.BereinigtBis || kopie.Stand > hauptstand.Letzte;
        if (!komplett)
        {
            var zeilen = await db.Database.SqlQueryRaw<Aenderung>("""
                SELECT DISTINCT "Tabelle", "Schluessel", '' AS "Zeitpunkt" FROM "Aenderungen" WHERE "Nr" > {0}
                """, kopie.Stand).ToListAsync();
            try
            {
                await Tabelle.ZeilenKopierenAsync(tabellen, db, sqlite, zeilen.Select(z => (z.Tabelle, z.Schluessel)));
            }
            catch (DbUpdateException e) when (!IstVerbindungsfehler(e))
            {
                logger.LogWarning(e, "Einzelne Änderungen passen nicht zur SQLite-Kopie, sie wird komplett neu geholt.");
                komplett = true;
            }
        }

        if (komplett)
        {
            await Tabelle.LeerenAsync(tabellen, sqlite);
            await Tabelle.AllesKopierenAsync(tabellen, db, sqlite);
        }

        await sqlite.Database.ExecuteSqlAsync($"UPDATE Abgleich SET Kennung = {hauptstand.Kennung}, Stand = {hauptstand.Letzte}");
        await ZustandSetzenAsync(sqlite, Zustand.Kopie);
        await schreiben.CommitAsync();
    }

    /// <summary>Sichert die SQLite-Datei, bevor Änderungen daraus übertragen oder überschrieben werden.</summary>
    private async Task<string?> SichernAsync(ApplicationDbContext sqlite, ApplicationDbContext db)
    {
        var kopie = await KopieStandAsync(sqlite);
        var gehoertDazu = kopie.Kennung == (await HauptStandAsync(db)).Kennung;
        var vorgemerkt = await sqlite.Database.SqlQueryRaw<int>("SELECT count(*) AS Value FROM Aenderungen").SingleAsync() > 0;
        if (!await sqlite.Mitarbeiter.AnyAsync() || (gehoertDazu && !vorgemerkt))
        {
            return null;
        }

        var pfad = DatabaseSetup.SqlitePfad(sqlite);
        var sicherung = $"{pfad}.abgleich-{DateTime.UtcNow:yyyyMMdd-HHmmss}.bak";
        if (!File.Exists(sicherung))
        {
            await sqlite.Database.ExecuteSqlAsync($"VACUUM INTO {sicherung}");
        }

        foreach (var alt in Directory.GetFiles(Path.GetDirectoryName(pfad)!, $"{Path.GetFileName(pfad)}.abgleich-*.bak").OrderDescending().Skip(SicherungenBehalten))
        {
            File.Delete(alt);
        }

        return sicherung;
    }

    // ---------- Merker in beiden Datenbanken ----------

    private IReadOnlyList<Tabelle> Tabellen(DbContext db) => _tabellen ??= Tabelle.Alle(db.Model);

    private static Task<KopieStand> KopieStandAsync(ApplicationDbContext sqlite) =>
        sqlite.Database.SqlQueryRaw<KopieStand>("SELECT Zustand, Kennung, Stand FROM Abgleich").SingleAsync();

    private static Task ZustandSetzenAsync(ApplicationDbContext sqlite, Zustand zustand) =>
        sqlite.Database.ExecuteSqlAsync($"UPDATE Abgleich SET Zustand = {(int)zustand}");

    private static Task<HauptStand> HauptStandAsync(ApplicationDbContext db) => db.Database.SqlQueryRaw<HauptStand>("""
        SELECT CAST("Kennung" AS varchar(36)) AS "Kennung", "BereinigtBis", COALESCE((SELECT max("Nr") FROM "Aenderungen"), "BereinigtBis") AS "Letzte" FROM "Abgleich"
        """).SingleAsync();

    /// <summary>
    /// Legt Merker und Trigger an. Stimmt schon alles, bleibt die Datei unberührt. Sonst passiert es in einem Zug,
    /// damit eine zweite Instanz im Notbetrieb nie ohne Trigger schreibt.
    /// </summary>
    private async Task SqliteEinrichtenAsync(ApplicationDbContext sqlite)
    {
        var gewollt = Tabellen(sqlite)
            .SelectMany(t => new[] { ("INSERT", "NEW"), ("UPDATE", "NEW"), ("DELETE", "OLD") }, (t, a) => TriggerFuer(t, a.Item1, a.Item2))
            .ToDictionary(t => t.Name, t => t.Sql);
        var vorhanden = await TriggerLesenAsync(sqlite);
        if (vorhanden.Count == gewollt.Count && gewollt.All(t => vorhanden.GetValueOrDefault(t.Key) == t.Value))
        {
            return;
        }

        await using var transaktion = await sqlite.Database.BeginTransactionAsync();
        await sqlite.Database.ExecuteSqlRawAsync("""
            CREATE TABLE IF NOT EXISTS Aenderungen (
                Nr INTEGER PRIMARY KEY AUTOINCREMENT, Tabelle TEXT NOT NULL, Schluessel TEXT NOT NULL,
                Zeitpunkt TEXT NOT NULL DEFAULT (strftime('%Y-%m-%d %H:%M:%f', 'now')));
            CREATE TABLE IF NOT EXISTS Abgleich (Zustand INTEGER NOT NULL, Kennung TEXT NULL, Stand INTEGER NOT NULL);
            INSERT INTO Abgleich SELECT 0, NULL, 0 WHERE NOT EXISTS (SELECT 1 FROM Abgleich);
            """);
        await SqliteTriggerEntfernenAsync(sqlite);
        foreach (var sql in gewollt.Values)
        {
            await AusfuehrenAsync(sqlite, sql);
        }

        await transaktion.CommitAsync();
    }

    private const string TriggerPraefix = "aenderung_";

    private record Trigger(string Name, string Sql);

    private static Trigger TriggerFuer(Tabelle t, string art, string zeile)
    {
        var name = $"{TriggerPraefix}{art}_{t.Name}";
        return new Trigger(name, $"""
            CREATE TRIGGER "{name}" AFTER {art} ON "{t.Name}" BEGIN
                SELECT RAISE(ABORT, '{KopieGesperrt}') WHERE (SELECT Zustand FROM Abgleich) = {(int)Zustand.Kopie};
                INSERT INTO Aenderungen (Tabelle, Schluessel) SELECT '{t.Name}', {zeile}."{t.Schluesselspalte}" WHERE (SELECT Zustand FROM Abgleich) = {(int)Zustand.Notbetrieb};
            END
            """);
    }

    private static async Task<Dictionary<string, string>> TriggerLesenAsync(ApplicationDbContext sqlite) =>
        (await sqlite.Database.SqlQueryRaw<Trigger>("SELECT name AS Name, sql AS Sql FROM sqlite_master WHERE type = 'trigger' AND name LIKE {0}", TriggerPraefix + "%").ToListAsync())
        .ToDictionary(t => t.Name, t => t.Sql);

    /// <summary>Vor Migrationen und ohne Hauptdatenbank dürfen die Trigger der Kopie nicht im Weg sein.</summary>
    public static async Task SqliteTriggerEntfernenAsync(ApplicationDbContext sqlite)
    {
        foreach (var name in (await TriggerLesenAsync(sqlite)).Keys)
        {
            await AusfuehrenAsync(sqlite, $"DROP TRIGGER \"{name}\"");
        }
    }

    /// <summary>Für Befehle, in denen Tabellennamen stehen. Sie stammen aus dem Modell, nie aus einer Eingabe.</summary>
    public static Task AusfuehrenAsync(DbContext db, string sql) => db.Database.ExecuteSqlRawAsync(sql);
}
