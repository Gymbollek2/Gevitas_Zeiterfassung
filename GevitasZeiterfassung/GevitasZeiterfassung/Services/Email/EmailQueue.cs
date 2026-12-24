using System.Threading.Channels;

namespace GevitasZeiterfassung.Services.Email;

/// <summary>Verschickt Mails im Hintergrund, damit niemand auf den Mailserver warten muss.</summary>
public class EmailQueue(IEmailSender sender, ILogger<EmailQueue> logger) : BackgroundService
{
    private const int MaxVersuche = 3;
    private static readonly TimeSpan Pause = TimeSpan.FromSeconds(30);

    private readonly Channel<EmailNachricht> _channel = Channel.CreateBounded<EmailNachricht>(1000);

    public bool IstEingerichtet => sender.Absender is not null;

    /// <summary>Tut nichts, wenn kein Versand eingerichtet ist.</summary>
    public void Enqueue(EmailNachricht nachricht)
    {
        if (IstEingerichtet && !_channel.Writer.TryWrite(nachricht))
        {
            logger.LogError("E-Mail '{Betreff}' verworfen, die Warteschlange ist voll.", nachricht.Betreff);
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var nachricht in _channel.Reader.ReadAllAsync(stoppingToken))
        {
            await SendWithRetryAsync(nachricht, stoppingToken);
        }
    }

    private async Task SendWithRetryAsync(EmailNachricht nachricht, CancellationToken stoppingToken)
    {
        for (var versuch = 1; versuch <= MaxVersuche; versuch++)
        {
            try
            {
                await sender.SendAsync(nachricht, stoppingToken);
                logger.LogInformation("E-Mail '{Betreff}' verschickt.", nachricht.Betreff);
                return;
            }
            catch (Exception e) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError(e, "E-Mail '{Betreff}' fehlgeschlagen (Versuch {Versuch}/{Max}).", nachricht.Betreff, versuch, MaxVersuche);
                if (versuch < MaxVersuche)
                {
                    await Task.Delay(Pause, stoppingToken);
                }
            }
        }
    }
}
