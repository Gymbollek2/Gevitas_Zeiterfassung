using GevitasZeiterfassung.Data;
using GevitasZeiterfassung.Models;
using GevitasZeiterfassung.Services.Email;
using Microsoft.EntityFrameworkCore;

namespace GevitasZeiterfassung.Services;

/// <summary>
/// Umbuchungen (Sonderarbeitszeit/Wegezeit → Gleitzeitsaldo) durch Mitarbeitende sowie
/// Kontokorrekturen und Stornos durch die Personalabteilung.
/// </summary>
public class KontobuchungService(ApplicationDbContext db, Uhr uhr, BenachrichtigungsService benachrichtigungen)
{
    public async Task<Ergebnis> UmbuchenAsync(int mitarbeiterId, Konto quelle, string? stunden, DateOnly datum, string? bemerkung, int ausfuehrenderId)
    {
        if (quelle is not (Konto.Sonderarbeitszeit or Konto.Wegezeit))
        {
            return Ergebnis.Fehler("Umbuchen kannst du nur vom Sonderarbeitszeit- oder Wegezeitkonto.");
        }

        if (!Zeitformat.TryParseDauer(stunden, out var minuten) || minuten <= 0)
        {
            return Ergebnis.Fehler("Bitte gib die Stunden so ein: 2:30.");
        }

        if (datum > uhr.Heute)
        {
            return Ergebnis.Fehler("Umbuchungen in der Zukunft sind nicht möglich.");
        }

        var vorgang = Guid.NewGuid();
        var text = quelle == Konto.Sonderarbeitszeit ? "Umbuchung Sonderarbeitszeitkonto auf Saldo" : "Umbuchung Wegezeit auf Saldo";
        db.Kontobuchungen.AddRange(
            Buchung(mitarbeiterId, datum, quelle, -minuten, text, bemerkung, vorgang, ausfuehrenderId),
            Buchung(mitarbeiterId, datum, Konto.Saldo, minuten, text, bemerkung, vorgang, ausfuehrenderId));
        await db.SaveChangesAsync();
        return Ergebnis.Ok($"{Zeitformat.Dauer(minuten)} Std. wurden vom Konto {quelle.Text()} auf deinen Gleitzeitsaldo umgebucht.");
    }

    public async Task<Ergebnis> KorrigierenAsync(int mitarbeiterId, Konto konto, string? stunden, DateOnly datum, string? bemerkung, int ausfuehrenderId)
    {
        if (!Zeitformat.TryParseDauer(stunden, out var minuten) || minuten == 0)
        {
            return Ergebnis.Fehler("Bitte gib die Stunden so ein: 2:30 oder -1:15.");
        }

        if (string.IsNullOrWhiteSpace(bemerkung))
        {
            return Ergebnis.Fehler("Bitte begründe die Korrektur.");
        }

        db.Kontobuchungen.Add(Buchung(mitarbeiterId, datum, konto, minuten, "Korrektur durch die Personalabteilung", bemerkung, Guid.NewGuid(), ausfuehrenderId));
        var stundenText = $"{(minuten > 0 ? "+" : "")}{Zeitformat.Dauer(minuten)} Std.";
        await MeldenAsync(mitarbeiterId, $"Die Personalabteilung hat dein Konto {konto.Text()} korrigiert: {stundenText}",
            new Mailinhalt(minuten > 0 ? "Du hast Stunden gutgeschrieben bekommen" : "Dein Konto wurde korrigiert",
                $"die Personalabteilung hat zum {Zeitformat.Datum(datum)} dein Konto angepasst:")
            {
                Betreff = $"{konto.Text()}: {stundenText}",
                Zahl = (stundenText, konto.Text()),
                Zitat = ("Personalabteilung", bemerkung.Trim())
            });
        return Ergebnis.Ok($"Korrektur von {Zeitformat.Dauer(minuten)} Std. auf {konto.Text()} gebucht.");
    }

    public async Task<Ergebnis> StornierenAsync(int mitarbeiterId, Guid vorgang)
    {
        var buchungen = await db.Kontobuchungen.Where(k => k.MitarbeiterId == mitarbeiterId && k.Vorgang == vorgang && !k.Storniert).ToListAsync();
        if (buchungen.Count == 0)
        {
            return Ergebnis.Fehler("Die Buchung wurde nicht gefunden oder ist bereits storniert.");
        }

        foreach (var b in buchungen)
        {
            b.Storniert = true;
        }

        await MeldenAsync(mitarbeiterId, $"Die Personalabteilung hat „{buchungen[0].Text}“ rückgängig gemacht.",
            new Mailinhalt("Eine Kontobuchung wurde storniert", $"die Personalabteilung hat „{buchungen[0].Text}“ vom {Zeitformat.Datum(buchungen[0].Datum)} rückgängig gemacht. Diese Stunden zählen nicht mehr:")
            {
                Angaben = [.. buchungen.Select(b => (b.Konto.Text(), $"{(b.Minuten > 0 ? "+" : "")}{Zeitformat.Dauer(b.Minuten)} Std."))]
            });
        return Ergebnis.Ok("Die Buchung wurde storniert.");
    }

    public Task<List<Kontobuchung>> ListeAsync(int mitarbeiterId) =>
        db.Kontobuchungen.AsNoTracking()
            .Where(k => k.MitarbeiterId == mitarbeiterId)
            .OrderByDescending(k => k.Datum).ThenByDescending(k => k.Id)
            .ToListAsync();

    private async Task MeldenAsync(int mitarbeiterId, string kurz, Mailinhalt mail)
    {
        await benachrichtigungen.MeldenAsync(mitarbeiterId, kurz, "/", "Konten ansehen", mail with
        {
            Rubrik = "Konten",
            Hinweis = "Stimmt etwas nicht? Dann melde dich bei deiner Personalabteilung."
        });
        await benachrichtigungen.SpeichernAsync();
    }

    private Kontobuchung Buchung(int mitarbeiterId, DateOnly datum, Konto konto, int minuten, string text, string? bemerkung, Guid vorgang, int ausfuehrenderId) => new()
    {
        MitarbeiterId = mitarbeiterId,
        Datum = datum,
        Konto = konto,
        Minuten = minuten,
        Text = text,
        Bemerkung = bemerkung.Bereinigt(),
        Vorgang = vorgang,
        ErstelltVonId = ausfuehrenderId,
        ErstelltAm = uhr.Jetzt
    };
}
