using Microsoft.Extensions.Caching.Memory;

namespace GevitasZeiterfassung.Services;

/// <summary>Bremst das Durchprobieren von Passwörtern: nach zu vielen Fehlversuchen ist kurz Pause.</summary>
public class LoginSperre(IMemoryCache cache)
{
    private const int MaxFehlversuche = 10;
    private static readonly TimeSpan Dauer = TimeSpan.FromMinutes(5);

    public bool IstGesperrt(string personalnummer) =>
        cache.TryGetValue(Key(personalnummer), out int fehlversuche) && fehlversuche >= MaxFehlversuche;

    public void Fehlversuch(string personalnummer)
    {
        cache.TryGetValue(Key(personalnummer), out int fehlversuche);
        cache.Set(Key(personalnummer), fehlversuche + 1, Dauer);
    }

    public void Zuruecksetzen(string personalnummer) => cache.Remove(Key(personalnummer));

    private static string Key(string personalnummer) => $"login:{personalnummer.ToLowerInvariant()}";
}
