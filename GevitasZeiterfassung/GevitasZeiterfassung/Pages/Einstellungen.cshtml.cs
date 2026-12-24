using System.ComponentModel.DataAnnotations;
using GevitasZeiterfassung.Data;
using GevitasZeiterfassung.Models;
using GevitasZeiterfassung.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;

namespace GevitasZeiterfassung.Pages;

public class EinstellungenModel(ApplicationDbContext db, UserService users, BenachrichtigungsService benachrichtigungen) : PageModel
{
    public bool PasswortAendern { get; private set; }
    public string? Email { get; private set; }
    public bool ErinnerungAktiv { get; private set; }

    public async Task OnGetAsync() => await LoadAsync();

    public async Task<IActionResult> OnPostPasswortAsync(string? aktuell, string? neu, string? wiederholung)
    {
        var user = await LoadAsync();
        if (!users.CheckPassword(user, aktuell ?? ""))
        {
            ModelState.AddModelError("", "Das aktuelle Passwort ist falsch.");
        }
        else if (neu is null || neu.Length < UserService.MinPasswordLength)
        {
            ModelState.AddModelError("", $"Das neue Passwort braucht mindestens {UserService.MinPasswordLength} Zeichen.");
        }
        else if (neu != wiederholung)
        {
            ModelState.AddModelError("", "Die neuen Passwörter stimmen nicht überein.");
        }
        else if (neu == aktuell)
        {
            ModelState.AddModelError("", "Das neue Passwort muss sich vom aktuellen unterscheiden.");
        }

        if (!ModelState.IsValid)
        {
            return Page();
        }

        users.SetPassword(user, neu!);
        user.PasswortAendern = false;
        benachrichtigungen.PasswortGeaendert(user);
        await benachrichtigungen.SpeichernAsync();

        // Das neue Passwort meldet alle anderen Geräte ab, dieses hier bleibt angemeldet.
        var anmeldung = await HttpContext.AuthenticateAsync();
        await HttpContext.SignInAsync(UserService.CreatePrincipal(user), anmeldung.Properties);

        this.Meldung("Dein Passwort wurde geändert.");
        return RedirectToPage(PasswortAendern ? "/Index" : "/Einstellungen");
    }

    public async Task<IActionResult> OnPostBenachrichtigungenAsync(string? email, bool erinnerung)
    {
        email = email.Bereinigt();
        if (email is not null && (email.Length > 254 || !new EmailAddressAttribute().IsValid(email)))
        {
            this.Fehler("Die E-Mail-Adresse ist ungültig.");
            return RedirectToPage();
        }

        if (await users.EmailVergebenAsync(email, User.GetUserId()))
        {
            this.Fehler("Diese E-Mail-Adresse verwendet schon jemand anderes.");
            return RedirectToPage();
        }

        var user = await LoadAsync();
        user.Email = email;
        user.ErinnerungAktiv = erinnerung;
        await db.SaveChangesAsync();
        this.Meldung("Deine Einstellungen wurden gespeichert.");
        return RedirectToPage();
    }

    private async Task<Mitarbeiter> LoadAsync()
    {
        var id = User.GetUserId();
        var user = await db.Mitarbeiter.SingleAsync(m => m.Id == id);
        PasswortAendern = user.PasswortAendern;
        Email = user.Email;
        ErinnerungAktiv = user.ErinnerungAktiv;
        return user;
    }
}
