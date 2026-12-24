using GevitasZeiterfassung.Data;
using GevitasZeiterfassung.Models;
using GevitasZeiterfassung.Options;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace GevitasZeiterfassung.Services.Email;

/// <summary>Erinnert per E-Mail an vergessenes Ausstempeln.</summary>
public class ErinnerungService(
    IServiceScopeFactory scopeFactory,
    EmailQueue queue,
    Uhr uhr,
    IOptions<ZeiterfassungOptions> options,
    ILogger<ErinnerungService> logger) : BackgroundService
{
    private static readonly TimeSpan Intervall = TimeSpan.FromMinutes(5);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!queue.IstEingerichtet)
        {
            return;
        }

        using var timer = new PeriodicTimer(Intervall);
        do
        {
            try
            {
                await CheckAsync(stoppingToken);
            }
            catch (Exception e) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError(e, "Prüfung auf vergessenes Ausstempeln fehlgeschlagen.");
            }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    public async Task CheckAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var benachrichtigungen = scope.ServiceProvider.GetRequiredService<BenachrichtigungsService>();

        var jetzt = uhr.Jetzt;
        var gestern = uhr.Heute.AddDays(-1);
        var offene = await db.Zeitbuchungen.AsNoTracking()
            .Include(b => b.Mitarbeiter)
            .Where(b => b.Ende == null && b.Art != BuchungsArt.KrankUntertaegig && !b.ErinnerungGesendet && b.Datum >= gestern
                && b.Mitarbeiter.Aktiv && b.Mitarbeiter.ErinnerungAktiv && b.Mitarbeiter.Email != null)
            .ToListAsync(cancellationToken);

        foreach (var buchung in offene.Where(b => jetzt - b.Start >= options.Value.ErinnerungNach))
        {
            // Bedingtes Update, damit bei mehreren Azure-Instanzen nur eine die Mail verschickt.
            var updated = await db.Zeitbuchungen
                .Where(b => b.Id == buchung.Id && !b.ErinnerungGesendet)
                .ExecuteUpdateAsync(s => s.SetProperty(b => b.ErinnerungGesendet, true), cancellationToken);
            if (updated == 1)
            {
                benachrichtigungen.AusstempelnVergessen(buchung.Mitarbeiter, buchung);
                await benachrichtigungen.SpeichernAsync();
            }
        }
    }
}
