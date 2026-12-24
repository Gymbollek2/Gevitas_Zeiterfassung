using GevitasZeiterfassung.Models;
using GevitasZeiterfassung.Services;

namespace GevitasZeiterfassung.Tests;

/// <summary>Jeder Test bekommt eine eigene Anwendung mit leerer Datenbank; die Klassen laufen deshalb parallel.</summary>
public abstract class AppTests : IDisposable
{
    protected static readonly DateOnly Heute = new(2026, 7, 15);

    protected TestApp App { get; } = new();

    public void Dispose()
    {
        App.Dispose();
        GC.SuppressFinalize(this);
    }

    protected Task<int> AddZeitAsync(int mitarbeiterId, DateOnly datum, string beginn, string? ende, BuchungsArt art = BuchungsArt.Arbeit) => App.WithDbAsync(db =>
    {
        db.Zeitbuchungen.Add(new Zeitbuchung
        {
            MitarbeiterId = mitarbeiterId, Datum = datum, Beginn = TimeOnly.Parse(beginn), Ende = ende is null ? null : TimeOnly.Parse(ende), Art = art
        });
        return db.SaveChangesAsync();
    });

    protected Task<Ergebnis> StempelnAsync(int id, TerminalAktion aktion) => App.MitAsync((BuchungsService s) => s.TerminalAsync(id, aktion));

    protected Task<List<TagesAuswertung>> TageAsync(int id, DateOnly von, DateOnly bis) => App.MitAsync((KontenService s) => s.AuswertenAsync(id, von, bis));

    protected async Task<TagesAuswertung> TagAsync(int id, DateOnly datum) => (await TageAsync(id, datum, datum)).Single();

    protected static void Erfolg(Ergebnis ergebnis) => Assert.True(ergebnis.Erfolg, ergebnis.Meldung);

    protected static void Fehler(Ergebnis ergebnis, string meldung)
    {
        Assert.False(ergebnis.Erfolg, ergebnis.Meldung);
        Assert.Contains(meldung, ergebnis.Meldung);
    }

    protected async Task WaitForMailsAsync(int anzahl)
    {
        for (var i = 0; i < 100 && App.Emails.Gesendet.Count < anzahl; i++)
        {
            await Task.Delay(50);
        }

        Assert.Equal(anzahl, App.Emails.Gesendet.Count);
    }
}
