using GevitasZeiterfassung.Options;
using Microsoft.Extensions.Options;

namespace GevitasZeiterfassung.Services;

/// <summary>Liefert die Ortszeit der Firma, unabhängig von der Zeitzone des Servers.</summary>
public class Uhr(TimeProvider timeProvider, IOptions<ZeiterfassungOptions> options)
{
    private readonly TimeZoneInfo _zone = TimeZoneInfo.FindSystemTimeZoneById(options.Value.Zeitzone);

    /// <summary>Auf die Minute abgerundet, so wie auch gestempelt wird.</summary>
    public DateTime Jetzt
    {
        get
        {
            var now = TimeZoneInfo.ConvertTime(timeProvider.GetUtcNow(), _zone).DateTime;
            return now.Date.AddMinutes(Math.Floor(now.TimeOfDay.TotalMinutes));
        }
    }

    public DateOnly Heute => DateOnly.FromDateTime(Jetzt);
}
