using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace GevitasZeiterfassung.Pages;

[ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
[IgnoreAntiforgeryToken]
public class ErrorModel : PageModel
{
    public string Titel { get; private set; } = "";
    public string Text { get; private set; } = "";

    public void OnGet(int? code) => Show(code);

    public void OnPost(int? code) => Show(code);

    private void Show(int? code) => (Titel, Text) = code switch
    {
        400 => ("Seite abgelaufen", "Die Seite war zu lange geöffnet. Bitte lade sie neu und versuche es noch einmal."),
        403 => ("Kein Zugriff", "Dafür reicht deine Rolle nicht. Fehlt dir etwas, wende dich an die Personalabteilung."),
        404 => ("Nicht gefunden", "Diese Seite gibt es nicht."),
        _ => ("Etwas ist schiefgelaufen", "Bitte versuche es noch einmal. Bleibt der Fehler, wende dich an deine Personalabteilung.")
    };
}
