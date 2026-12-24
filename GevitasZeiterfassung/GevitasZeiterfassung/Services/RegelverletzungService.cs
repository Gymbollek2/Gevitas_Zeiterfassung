using GevitasZeiterfassung.Data;
using GevitasZeiterfassung.Models;
using GevitasZeiterfassung.Options;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace GevitasZeiterfassung.Services;

public record Regelverletzung(DateOnly Datum, string Code, string Beschreibung, bool Quittiert, bool Quittierbar);

/// <summary>
/// Ermittelt Buchungen mit Besonderheiten (fehlende Buchungen, Arbeitszeit &gt; 10 Std., Rahmenverletzungen,
/// Saldo-Grenzen, Ruhezeit) und verwaltet deren Quittierung durch die Mitarbeitenden.
/// </summary>
public class RegelverletzungService(ApplicationDbContext db, KontenService konten, Uhr uhr, IOptions<ZeiterfassungOptions> optionen)
{
    /// <summary>Diese Hinweise erscheinen nicht als Regelverletzung (rein informativ).</summary>
    private static readonly HashSet<string> NurInformativ = [Regelcodes.PauseErgaenzt];

    /// <summary>Diese Verletzungen müssen korrigiert werden und können nicht quittiert werden.</summary>
    private static readonly HashSet<string> NichtQuittierbar = [Regelcodes.FehlendeGehenBuchung];

    private readonly ZeiterfassungOptions _optionen = optionen.Value;

    public async Task<List<Regelverletzung>> ErmittelnAsync(int mitarbeiterId, DateOnly von, DateOnly bis, bool mitQuittierten)
    {
        // Nur abgeschlossene Tage prüfen
        var letzterTag = uhr.Heute.AddDays(-1);
        if (bis > letzterTag)
        {
            bis = letzterTag;
        }

        if (bis < von)
        {
            return [];
        }

        var tage = await konten.AuswertenAsync(mitarbeiterId, von.AddDays(-1), bis);
        var quittiert = await db.Regelquittierungen.AsNoTracking()
            .Where(q => q.MitarbeiterId == mitarbeiterId && q.Datum >= von && q.Datum <= bis)
            .Select(q => new { q.Datum, q.Regelcode })
            .ToListAsync();
        var quittiertSet = quittiert.Select(q => (q.Datum, q.Regelcode)).ToHashSet();

        var ergebnis = new List<Regelverletzung>();
        TagesAuswertung? vortag = null;
        foreach (var tag in tage)
        {
            if (tag.Datum >= von)
            {
                var hinweise = tag.Ergebnis.Hinweise.Where(h => !NurInformativ.Contains(h.Code)).ToList();
                var ruhe = RuhezeitMinuten(vortag?.Ergebnis.LetztesEnde, tag.Ergebnis.ErsterBeginn);
                if (ruhe is int r && r < _optionen.MinRuhezeitMinuten)
                {
                    hinweise.Add(new Regelhinweis(Regelcodes.Ruhezeit,
                        $"Nur {Zeitformat.Dauer(r)} Std. Ruhezeit statt {Zeitformat.Dauer(_optionen.MinRuhezeitMinuten)}"));
                }

                foreach (var h in hinweise)
                {
                    var istQuittiert = quittiertSet.Contains((tag.Datum, h.Code));
                    if (istQuittiert && !mitQuittierten)
                    {
                        continue;
                    }

                    ergebnis.Add(new Regelverletzung(tag.Datum, h.Code, h.Text, istQuittiert, !NichtQuittierbar.Contains(h.Code)));
                }
            }

            vortag = tag;
        }

        return ergebnis;
    }

    public async Task<Ergebnis> QuittierenAsync(int mitarbeiterId, DateOnly datum, string code, bool quittieren)
    {
        if (NichtQuittierbar.Contains(code))
        {
            return Ergebnis.Fehler("Trage hier bitte das fehlende Ende nach, quittieren reicht nicht.");
        }

        if (datum.Year < 2000 || (await ErmittelnAsync(mitarbeiterId, datum, datum, mitQuittierten: true)).All(r => r.Code != code))
        {
            return Ergebnis.Fehler("Diesen Hinweis gibt es nicht mehr.");
        }

        var vorhanden = await db.Regelquittierungen.FirstOrDefaultAsync(q => q.MitarbeiterId == mitarbeiterId && q.Datum == datum && q.Regelcode == code);
        if (quittieren && vorhanden is null)
        {
            db.Regelquittierungen.Add(new Regelquittierung { MitarbeiterId = mitarbeiterId, Datum = datum, Regelcode = code, QuittiertAm = uhr.Jetzt });
        }
        else if (!quittieren && vorhanden is not null)
        {
            db.Regelquittierungen.Remove(vorhanden);
        }

        await db.SaveChangesAsync();
        return Ergebnis.Ok(quittieren ? $"Der Hinweis vom {Zeitformat.Datum(datum)} ist quittiert." : $"Der Hinweis vom {Zeitformat.Datum(datum)} ist wieder offen.");
    }

    /// <summary>Ruhezeit zwischen dem letzten Ende des Vortags und dem ersten Beginn des Tages.</summary>
    public static int? RuhezeitMinuten(int? letztesEndeVortag, int? ersterBeginn) =>
        letztesEndeVortag is int ende && ersterBeginn is int beginn ? 24 * 60 - ende + beginn : null;
}
