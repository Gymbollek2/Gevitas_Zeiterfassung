using GevitasZeiterfassung.Data;
using GevitasZeiterfassung.Models;
using GevitasZeiterfassung.Options;
using GevitasZeiterfassung.Services.Email;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace GevitasZeiterfassung.Services;

/// <summary>
/// Benachrichtigungen in der Anwendung (Glocke) und die Mails dazu. Mails gehen erst raus, wenn
/// <see cref="SpeichernAsync"/> erfolgreich war, damit nie etwas gemeldet wird, das gar nicht passiert ist.
/// </summary>
public class BenachrichtigungsService(ApplicationDbContext db, EmailQueue queue, Uhr uhr, IOptions<EmailOptions> options)
{
    private readonly List<EmailNachricht> _mails = [];

    /// <summary>Adresse der Anwendung ohne Schrägstrich am Ende, leer, wenn sie nicht eingestellt ist.</summary>
    private readonly string _appUrl = (options.Value.AppUrl ?? "").TrimEnd('/');

    /// <summary>Meldet etwas in der Glocke und per Mail. Ausgeschiedene Personen bekommen nichts mehr.</summary>
    /// <param name="kurz">Text für die Glocke. Er muss ohne die Einzelheiten der Mail verständlich sein.</param>
    /// <param name="link">Seite in der Anwendung, zum Beispiel „/Antraege“.</param>
    /// <param name="knopf">Beschriftung des Links in der Mail.</param>
    public async Task MeldenAsync(int mitarbeiterId, string kurz, string link, string knopf, Mailinhalt mail)
    {
        var person = await db.Mitarbeiter.AsNoTracking().SingleOrDefaultAsync(m => m.Id == mitarbeiterId && m.Aktiv);
        if (person is null)
        {
            return;
        }

        db.Benachrichtigungen.Add(new Benachrichtigung
        {
            MitarbeiterId = mitarbeiterId,
            Titel = mail.Titel,
            Text = kurz.Bereinigt(2000) ?? "",
            Link = link,
            ErstelltAm = uhr.Jetzt
        });
        Mail(person, mail, link, knopf);
    }

    /// <returns>Ob die Mail mit den Zugangsdaten rausgeht. Ohne E-Mail-Adresse oder Versand muss die Personalabteilung sie weitergeben.</returns>
    public bool KontoAngelegt(Mitarbeiter person, string startpasswort) => Mail(person, new Mailinhalt($"Willkommen, {person.Vorname}!",
        "schön, dass du da bist! In der Gevitas Zeiterfassung stempelst du, planst deinen Urlaub und siehst jederzeit deine Konten. So geht es los:")
    {
        Betreff = "Dein Zugang zur Gevitas Zeiterfassung",
        Rubrik = "Dein Zugang",
        Adresse = _appUrl.Length == 0 ? null : ("Adresse", _appUrl),
        Angaben = [("Personalnummer", person.Personalnummer), ("Startpasswort", startpasswort)],
        Schritte =
        [
            "Melde dich mit deiner Personalnummer oder dieser E-Mail-Adresse und dem Startpasswort an.",
            "Leg gleich ein eigenes Passwort fest. Fertig!"
        ],
        Hinweis = "Behalte diese Mail für dich. Das Startpasswort gilt nur, bis du ein eigenes festgelegt hast."
    }, "/", "Jetzt anmelden");

    /// <param name="zurueckgesetzt">Die Personalabteilung hat ein neues Startpasswort vergeben.</param>
    public void PasswortGeaendert(Mitarbeiter person, bool zurueckgesetzt = false) => Mail(person, zurueckgesetzt
        ? new Mailinhalt("Du bekommst ein neues Passwort",
            "die Personalabteilung hat dein Passwort zurückgesetzt, das alte gilt nicht mehr. Dein neues Startpasswort bekommst du persönlich. Beim nächsten Anmelden legst du dann wieder ein eigenes fest.")
        {
            Rubrik = "Sicherheit",
            Angaben = [("Zurückgesetzt am", $"{Zeitformat.Zeitpunkt(uhr.Jetzt)} Uhr")],
            Hinweis = "Du wolltest gar kein neues Passwort? Dann sag bitte gleich deiner Personalabteilung Bescheid."
        }
        : new Mailinhalt("Dein Passwort ist geändert",
            "ab sofort meldest du dich mit deinem neuen Passwort an. Alle anderen Geräte haben wir sicherheitshalber abgemeldet.")
        {
            Rubrik = "Sicherheit",
            Angaben = [("Geändert am", $"{Zeitformat.Zeitpunkt(uhr.Jetzt)} Uhr")],
            Hinweis = "Das warst du nicht? Dann melde dich bitte sofort bei deiner Personalabteilung."
        }, null);

    public void AusstempelnVergessen(Mitarbeiter person, Zeitbuchung buchung) => Mail(person, new Mailinhalt("Schon Feierabend?",
        "du bist noch eingestempelt. Hast du das Ausstempeln vergessen, trag dein Arbeitsende mit zwei Klicks nach. Arbeitest du noch, musst du nichts tun.")
    {
        Betreff = "Hast du das Ausstempeln vergessen?",
        Rubrik = "Erinnerung",
        Angaben = [("Eingestempelt seit", $"{Zeitformat.Zeitpunkt(buchung.Start)} Uhr")],
        Hinweis = "Du möchtest nicht erinnert werden? Das kannst du in den Einstellungen abschalten."
    }, $"/Zeitkorrekturen?tag={buchung.Datum:yyyy-MM-dd}", "Arbeitsende nachtragen");

    /// <summary>Speichert alle Änderungen und verschickt danach die gesammelten Mails.</summary>
    public async Task SpeichernAsync()
    {
        await db.SaveChangesAsync();
        _mails.ForEach(queue.Enqueue);
        _mails.Clear();
    }

    public Task<int> UngeleseneAsync(int mitarbeiterId) =>
        db.Benachrichtigungen.CountAsync(b => b.MitarbeiterId == mitarbeiterId && !b.Gelesen);

    public Task<List<Benachrichtigung>> NeuesteAsync(int mitarbeiterId, int anzahl, bool nurUngelesene = false) =>
        db.Benachrichtigungen.AsNoTracking()
            .Where(b => b.MitarbeiterId == mitarbeiterId && !(nurUngelesene && b.Gelesen))
            .OrderByDescending(b => b.ErstelltAm).ThenByDescending(b => b.Id)
            .Take(anzahl)
            .ToListAsync();

    /// <summary>Markiert eine eigene Benachrichtigung als gelesen und liefert ihren Link.</summary>
    public async Task<string?> OeffnenAsync(int mitarbeiterId, int id)
    {
        var benachrichtigung = await db.Benachrichtigungen.SingleOrDefaultAsync(b => b.Id == id && b.MitarbeiterId == mitarbeiterId);
        if (benachrichtigung is not null)
        {
            benachrichtigung.Gelesen = true;
            await db.SaveChangesAsync();
        }

        return benachrichtigung?.Link;
    }

    public Task AlleGelesenAsync(int mitarbeiterId) =>
        db.Benachrichtigungen.Where(b => b.MitarbeiterId == mitarbeiterId && !b.Gelesen)
            .ExecuteUpdateAsync(s => s.SetProperty(b => b.Gelesen, true));

    private bool Mail(Mitarbeiter person, Mailinhalt inhalt, string? link, string knopf = "")
    {
        if (string.IsNullOrEmpty(person.Email))
        {
            return false;
        }

        _mails.Add(Mailvorlage.Erstellen(person.Email, inhalt with
        {
            Anrede = person.Vorname,
            Knopf = link is null || _appUrl.Length == 0 ? null : (knopf, _appUrl + link)
        }));
        return queue.IstEingerichtet;
    }
}
