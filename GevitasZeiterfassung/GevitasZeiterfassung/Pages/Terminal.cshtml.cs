using GevitasZeiterfassung.Services;

namespace GevitasZeiterfassung.Pages;

public class TerminalModel(BuchungsService buchungen, KontenService konten, Uhr uhr) : StempelSeite(buchungen, konten, uhr)
{
    public Task OnGetAsync() => StempeluhrLadenAsync(mitKrank: true, mitWegezeit: true, mitWechsel: true);
}
