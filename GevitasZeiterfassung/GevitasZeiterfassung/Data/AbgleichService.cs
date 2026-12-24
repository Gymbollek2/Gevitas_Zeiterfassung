namespace GevitasZeiterfassung.Data;

/// <summary>Zieht die SQLite-Kopie im Hintergrund nach und versucht im Notbetrieb regelmäßig, zur Hauptdatenbank zurückzukehren.</summary>
public class AbgleichService(Abgleich abgleich, Datenbankstand stand, IConfiguration konfiguration, ILogger<AbgleichService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var abstand = TimeSpan.FromSeconds(konfiguration.GetValue("Database:AbgleichSekunden", 15));
        var bereinigtAm = DateOnly.MinValue;
        string? letzterFehler = null;
        var wartezeit = abstand;
        while (true)
        {
            await stand.AufAenderungWartenAsync(wartezeit, stoppingToken);
            try
            {
                if (stand.Notbetrieb)
                {
                    await abgleich.VerbindenAsync();
                }
                else
                {
                    await abgleich.NachziehenAsync();
                }

                if (bereinigtAm != DateOnly.FromDateTime(DateTime.UtcNow))
                {
                    await abgleich.VerlaufBereinigenAsync();
                    bereinigtAm = DateOnly.FromDateTime(DateTime.UtcNow);
                }

                letzterFehler = null;
                wartezeit = abstand;
            }
            catch (Exception e) when (!stoppingToken.IsCancellationRequested)
            {
                var warNotbetrieb = stand.Notbetrieb;
                if ((warNotbetrieb || !await abgleich.AusfallPruefenAsync(e)) && e.Message != letzterFehler)
                {
                    logger.LogWarning(e, stand.Notbetrieb ? "Die Hauptdatenbank ist noch nicht wieder benutzbar." : "Der Abgleich mit SQLite ist fehlgeschlagen.");
                }

                letzterFehler = e.Message;

                // Bei langen Ausfällen immer seltener nachsehen, höchstens alle fünf Minuten.
                wartezeit = TimeSpan.FromTicks(Math.Min(wartezeit.Ticks * 2, Math.Max(abstand.Ticks, TimeSpan.TicksPerMinute * 5)));
            }
        }
    }
}
