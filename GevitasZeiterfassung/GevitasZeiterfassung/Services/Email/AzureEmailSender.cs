using Azure;
using Azure.Communication.Email;
using Azure.Identity;
using GevitasZeiterfassung.Options;
using Microsoft.Extensions.Options;

namespace GevitasZeiterfassung.Services.Email;

/// <summary>Versand über Azure Communication Services.</summary>
public class AzureEmailSender(IOptions<EmailOptions> options) : IEmailSender
{
    private readonly AzureEmailOptions _options = options.Value.Azure;
    private readonly EmailClient _client = new(new Uri(options.Value.Azure.Endpoint), new DefaultAzureCredential());

    public string? Absender => _options.Absender;

    public async Task SendAsync(EmailNachricht nachricht, CancellationToken cancellationToken)
    {
        var message = new EmailMessage(
            _options.Absender,
            nachricht.An,
            new EmailContent(nachricht.Betreff) { PlainText = nachricht.Text, Html = nachricht.Html });
        message.Attachments.Add(new EmailAttachment("gevitas.png", "image/png", BinaryData.FromBytes(Mailvorlage.Icon)) { ContentId = Mailvorlage.IconId });

        // Erst wenn Azure den Versand abgeschlossen hat, gilt die Mail als verschickt; Fehler kommen als Exception.
        var operation = await _client.SendAsync(WaitUntil.Completed, message, cancellationToken);
        if (operation.Value.Status != EmailSendStatus.Succeeded)
        {
            throw new InvalidOperationException($"Azure meldet den Status '{operation.Value.Status}' für die E-Mail {operation.Id}.");
        }
    }
}
