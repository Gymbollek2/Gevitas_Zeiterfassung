using GevitasZeiterfassung.Models;
using GevitasZeiterfassung.Options;
using Microsoft.Extensions.Options;

namespace GevitasZeiterfassung.Services;

/// <summary>Bestimmt Arbeitstage und Sollzeit unter Berücksichtigung von Wochenenden und Feiertagen.</summary>
public class Arbeitstagkalender(FeiertagsService feiertage, IOptions<ZeiterfassungOptions> optionen)
{
    private readonly HashSet<DayOfWeek> _arbeitstage = optionen.Value.Arbeitstage is { Count: > 0 } arbeitstage
        ? [.. arbeitstage]
        : [DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday];

    public string? Feiertag(DateOnly datum) => feiertage.Feiertag(datum);

    public bool IstArbeitstag(DateOnly datum) => _arbeitstage.Contains(datum.DayOfWeek) && Feiertag(datum) is null;

    public int SollMinuten(Mitarbeiter mitarbeiter, DateOnly datum) =>
        datum >= mitarbeiter.Erfassungsbeginn && IstArbeitstag(datum) ? mitarbeiter.SollMinutenProTag : 0;
}
