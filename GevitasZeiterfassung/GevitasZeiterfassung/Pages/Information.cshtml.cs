using GevitasZeiterfassung.Models;
using GevitasZeiterfassung.Options;
using GevitasZeiterfassung.Services;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.Options;

namespace GevitasZeiterfassung.Pages;

/// <summary>Die geltenden Regeln in Klartext, erzeugt aus den Einstellungen in appsettings.json.</summary>
public class InformationModel(KalenderService kalender, Uhr uhr, IOptions<ZeiterfassungOptions> optionen) : PageModel
{
    public ZeiterfassungOptions Regeln => optionen.Value;
    public DateOnly Heute { get; } = uhr.Heute;
    public IReadOnlyList<Abwesenheitsart> Arten { get; private set; } = [];

    public async Task OnGetAsync() => Arten = await kalender.ArtenAsync(fuerPersonal: true);
}
