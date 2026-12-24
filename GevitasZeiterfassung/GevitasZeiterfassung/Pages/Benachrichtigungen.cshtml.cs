using GevitasZeiterfassung.Models;
using GevitasZeiterfassung.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace GevitasZeiterfassung.Pages;

public class BenachrichtigungenModel(BenachrichtigungsService benachrichtigungen) : PageModel
{
    public IReadOnlyList<Benachrichtigung> Neueste { get; private set; } = [];

    public async Task OnGetAsync() => Neueste = await benachrichtigungen.NeuesteAsync(User.GetUserId(), 100);

    public async Task<IActionResult> OnPostOeffnenAsync(int id) =>
        await benachrichtigungen.OeffnenAsync(User.GetUserId(), id) is { } link && Url.IsLocalUrl(link) ? LocalRedirect(link) : RedirectToPage();

    public async Task<IActionResult> OnPostGelesenAsync()
    {
        await benachrichtigungen.AlleGelesenAsync(User.GetUserId());
        return RedirectToPage();
    }
}
