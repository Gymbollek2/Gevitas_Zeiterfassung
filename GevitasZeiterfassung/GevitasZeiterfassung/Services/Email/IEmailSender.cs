namespace GevitasZeiterfassung.Services.Email;

/// <param name="Text">Schlichte Fassung für Mailprogramme, die kein HTML anzeigen.</param>
public record EmailNachricht(string An, string Betreff, string Text, string Html);

public interface IEmailSender
{
    /// <summary>Absenderadresse oder null, wenn der Versand nicht eingerichtet ist.</summary>
    string? Absender { get; }

    Task SendAsync(EmailNachricht nachricht, CancellationToken cancellationToken);
}

/// <summary>Platzhalter, solange kein Versand eingerichtet ist.</summary>
public class KeinEmailSender : IEmailSender
{
    public string? Absender => null;

    public Task SendAsync(EmailNachricht nachricht, CancellationToken cancellationToken) =>
        throw new InvalidOperationException("Der E-Mail-Versand ist nicht eingerichtet (Email:Versand).");
}
