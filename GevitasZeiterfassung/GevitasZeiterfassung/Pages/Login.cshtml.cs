using System.ComponentModel.DataAnnotations;
using GevitasZeiterfassung.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace GevitasZeiterfassung.Pages;

public class LoginModel(UserService users, LoginSperre sperre) : PageModel
{
    [BindProperty]
    [Required(ErrorMessage = "Bitte gib deine Personalnummer ein.")]
    [MaxLength(50, ErrorMessage = "Die Personalnummer ist zu lang.")]
    public string Personalnummer { get; set; } = "";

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

        var personalnummer = Personalnummer.Trim();
        if (sperre.IstGesperrt(personalnummer))
        {
            ModelState.AddModelError("", "Zu viele Fehlversuche. Bitte warte 5 Minuten und versuche es dann noch einmal.");
            return Page();
        }

        var user = await users.AuthenticateAsync(personalnummer, Passwort);
        if (user is null)
        {
            sperre.Fehlversuch(personalnummer);
            ModelState.AddModelError("", "Personalnummer oder Passwort ist falsch.");
            return Page();
        }

        sperre.Zuruecksetzen(personalnummer);
        await HttpContext.SignInAsync(UserService.CreatePrincipal(user), AngemeldetBleiben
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
