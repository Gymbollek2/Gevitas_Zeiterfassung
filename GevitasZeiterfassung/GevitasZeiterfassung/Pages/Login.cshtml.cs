using System.ComponentModel.DataAnnotations;
using GevitasZeiterfassung.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace GevitasZeiterfassung.Pages;

public class LoginModel(UserService users, LoginSperre sperre) : PageModel
{
    [BindProperty]
    [Display(Name = "Personalnummer oder E-Mail-Adresse")]
    [Required(ErrorMessage = "Bitte gib deine Personalnummer oder E-Mail-Adresse ein.")]
    [MaxLength(254, ErrorMessage = "Die Personalnummer oder E-Mail-Adresse ist zu lang.")]
    public string Kennung { get; set; } = "";

    [BindProperty]
    [Required(ErrorMessage = "Bitte gib dein Passwort ein.")]
    public string Passwort { get; set; } = "";

    [BindProperty]
    public bool AngemeldetBleiben { get; set; }

    public IActionResult OnGet() => User.Identity?.IsAuthenticated == true ? RedirectToPage("/Index") : Page();

    public async Task<IActionResult> OnPostAsync(string? returnUrl)
    {
        if (!ModelState.IsValid)
        {
            return Page();
        }

        var kennung = Kennung.Trim();
        var user = await users.FindenAsync(kennung);

        // Fehlversuche mit Personalnummer und E-Mail-Adresse zählen zusammen, sonst gäbe es doppelt so viele.
        var konto = user?.Personalnummer ?? kennung;
        if (sperre.IstGesperrt(konto))
        {
            ModelState.AddModelError("", "Zu viele Fehlversuche. Bitte warte 5 Minuten und versuche es dann noch einmal.");
            return Page();
        }

        if (!users.CheckPassword(user, Passwort))
        {
            sperre.Fehlversuch(konto);
            ModelState.AddModelError("", "Personalnummer, E-Mail-Adresse oder Passwort ist falsch.");
            return Page();
        }

        sperre.Zuruecksetzen(konto);
        await HttpContext.SignInAsync(UserService.CreatePrincipal(user!), AngemeldetBleiben
            ? new AuthenticationProperties { IsPersistent = true, ExpiresUtc = DateTimeOffset.UtcNow.AddDays(30) }
            : new AuthenticationProperties());

        return LocalRedirect(Url.IsLocalUrl(returnUrl) ? returnUrl : "/");
    }

    public async Task<IActionResult> OnPostAbmeldenAsync()
    {
        await HttpContext.SignOutAsync();
        return RedirectToPage("/Login");
    }
}
