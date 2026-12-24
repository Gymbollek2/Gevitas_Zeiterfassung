using System.ComponentModel.DataAnnotations;
using GevitasZeiterfassung.Data;
using GevitasZeiterfassung.Options;
using GevitasZeiterfassung.Services;
using GevitasZeiterfassung.Services.Email;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace GevitasZeiterfassung.Pages.Admin;

public class EmailModel(
    ApplicationDbContext db, IEmailSender sender, IOptions<EmailOptions> options, Uhr uhr, ILogger<EmailModel> logger) : PageModel
{
    public string? Absender => sender.Absender;
    public EmailVersand Versand => options.Value.Versand;
    public string? EigeneAdresse { get; private set; }

    public async Task OnGetAsync()
    {
        var userId = User.GetUserId();
        EigeneAdresse = await db.Mitarbeiter.Where(m => m.Id == userId).Select(m => m.Email).SingleAsync();
    }

    public async Task<IActionResult> OnPostAsync([Required, EmailAddress] string an, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            this.Fehler("Bitte gib eine gültige E-Mail-Adresse ein.");
            return RedirectToPage();
        }

        try
        {
            // Direkt statt über die Warteschlange, damit ein Fehler sofort sichtbar ist.
            await sender.SendAsync(Mailvorlage.Erstellen(an, new Mailinhalt("Der Versand funktioniert",
                "diese Testmail ist gut angekommen. Genauso sehen auch die anderen Mails der Zeiterfassung aus.")
            {
                Betreff = "Testmail der Gevitas Zeiterfassung",
                Rubrik = "Testmail",
                Status = "Alles in Ordnung",
                Ton = Mailton.Gut,
                Angaben = [("Versand über", Versand.ToString()), ("Verschickt am", $"{Zeitformat.Zeitpunkt(uhr.Jetzt)} Uhr")]
            }), cancellationToken);
            this.Meldung($"Die Testmail an {an} wurde verschickt.");
        }
        catch (Exception e)
        {
            logger.LogError(e, "Testmail fehlgeschlagen.");
            this.Fehler($"Die Testmail konnte nicht verschickt werden: {e.Message.Split('\n')[0]}");
        }

        return RedirectToPage();
    }
}
