using System.Globalization;
using GevitasZeiterfassung.Services;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace GevitasZeiterfassung.Pages;

public static class PageModelExtensions
{
    /// <summary>Erfolgsmeldung, die nach der Weiterleitung einmal oben auf der Seite erscheint.</summary>
    public static void Meldung(this PageModel page, string text) => page.TempData["Meldung"] = text;

    public static void Fehler(this PageModel page, string text) => page.TempData["Fehler"] = text;

    public static void Melden(this PageModel page, Ergebnis ergebnis) =>
        page.TempData[ergebnis.Erfolg ? "Meldung" : "Fehler"] = ergebnis.Meldung;

    /// <summary>Liest den Monat aus der URL (2026-12); ungültige Angaben ergeben den Monat von <paramref name="sonst"/>.</summary>
    public static DateOnly MonatOder(this string? monat, DateOnly sonst) =>
        DateOnly.TryParseExact(monat, "yyyy-MM", CultureInfo.InvariantCulture, DateTimeStyles.None, out var beginn) && beginn.Year is > 2000 and < 2100
            ? beginn
            : new DateOnly(sonst.Year, sonst.Month, 1);
}
