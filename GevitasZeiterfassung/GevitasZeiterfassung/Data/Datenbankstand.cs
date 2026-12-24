using System.Threading.Channels;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace GevitasZeiterfassung.Data;

/// <summary>Mit welcher Datenbank die Anwendung gerade arbeitet.</summary>
public class Datenbankstand
{
    private readonly Channel<bool> _geaendert = Channel.CreateBounded<bool>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite });
    private volatile bool _notbetrieb;

    /// <summary>Die Hauptdatenbank ist nicht erreichbar, gearbeitet wird mit der SQLite-Kopie.</summary>
    public bool Notbetrieb { get => _notbetrieb; set => _notbetrieb = value; }

    /// <summary>Weckt den Abgleich, damit die Kopie nicht erst nach der nächsten Wartezeit nachzieht.</summary>
    public void Geaendert() => _geaendert.Writer.TryWrite(true);

    public async Task AufAenderungWartenAsync(TimeSpan hoechstens, CancellationToken cancellationToken)
    {
        using var ablauf = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        ablauf.CancelAfter(hoechstens);
        try
        {
            await _geaendert.Reader.ReadAsync(ablauf.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
        }
    }
}

public class AenderungMelden(Datenbankstand stand) : SaveChangesInterceptor
{
    public override ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData, int result, CancellationToken cancellationToken = default)
    {
        stand.Geaendert();
        return ValueTask.FromResult(result);
    }
}
