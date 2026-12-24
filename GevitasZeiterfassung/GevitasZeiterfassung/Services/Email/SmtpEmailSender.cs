using GevitasZeiterfassung.Options;
using MailKit;
using MailKit.Net.Smtp;
using Microsoft.Extensions.Options;
using MimeKit;

namespace GevitasZeiterfassung.Services.Email;

public class SmtpEmailSender(IOptions<EmailOptions> options) : IEmailSender
{
    private readonly EmailOptions _options = options.Value;

    public string? Absender => _options.Smtp.Absender;

    public async Task SendAsync(EmailNachricht nachricht, CancellationToken cancellationToken)
    {
        var smtp = _options.Smtp;
        var inhalt = new BodyBuilder { TextBody = nachricht.Text, HtmlBody = nachricht.Html };
        inhalt.LinkedResources.Add("gevitas.png", Mailvorlage.Icon, new ContentType("image", "png")).ContentId = Mailvorlage.IconId;
        var message = new MimeMessage { Subject = nachricht.Betreff, Body = inhalt.ToMessageBody() };
        message.From.Add(new MailboxAddress(_options.AbsenderName, smtp.Absender));
        message.To.Add(MailboxAddress.Parse(nachricht.An));

        using var client = new SmtpClient { Timeout = 20_000 };
        await client.ConnectAsync(smtp.Host, smtp.Port, smtp.Sicherheit, cancellationToken);
        if (smtp.Benutzername.Length > 0)
        {
            await client.AuthenticateAsync(smtp.Benutzername, smtp.Passwort, cancellationToken);
        }

        await client.SendAsync(new SendRequest(message), cancellationToken);
        await client.DisconnectAsync(true, cancellationToken);
    }
}
