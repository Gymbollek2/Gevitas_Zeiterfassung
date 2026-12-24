using MailKit.Security;

namespace GevitasZeiterfassung.Options;

public enum EmailVersand
{
    Aus,
    Smtp,
    Azure
}

public class EmailOptions
{
    public const string Section = "Email";

    public EmailVersand Versand { get; set; } = EmailVersand.Aus;

    public string AbsenderName { get; set; } = "Gevitas Zeiterfassung";

    /// <summary>Adresse der Anwendung für den Link in den Mails, z. B. https://….azurewebsites.net</summary>
    public string? AppUrl { get; set; }

    public SmtpOptions Smtp { get; set; } = new();
    public AzureEmailOptions Azure { get; set; } = new();
}

public class SmtpOptions
{
    public string Absender { get; set; } = "";
    public string Host { get; set; } = "";
    public int Port { get; set; } = 587;
    public SecureSocketOptions Sicherheit { get; set; } = SecureSocketOptions.StartTls;
    public string Benutzername { get; set; } = "";
    public string Passwort { get; set; } = "";
}

public class AzureEmailOptions
{
    public string Absender { get; set; } = "";

    /// <summary>
    /// https://….communication.azure.com – angemeldet wird per Managed Identity bzw. lokal per "az login",
    /// deshalb gibt es hier keinen Schlüssel.
    /// </summary>
    public string Endpoint { get; set; } = "";
}
