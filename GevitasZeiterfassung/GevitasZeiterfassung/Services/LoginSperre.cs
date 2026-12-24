using Microsoft.Extensions.Caching.Memory;

namespace GevitasZeiterfassung.Services;

/// <summary>Bremst das Durchprobieren von Passwörtern: nach zu vielen Fehlversuchen ist kurz Pause.</summary>
public class LoginSperre(IMemoryCache cache)
{
    private const int MaxFehlversuche = 10;
    private static readonly TimeSpan Dauer = TimeSpan.FromMinutes(5);

    public bool IstGesperrt(string konto) =>
        cache.TryGetValue(Key(konto), out int fehlversuche) && fehlversuche >= MaxFehlversuche;

    public void Fehlversuch(string konto)
    {
        cache.TryGetValue(Key(konto), out int fehlversuche);
        cache.Set(Key(konto), fehlversuche + 1, Dauer);
    }

    public void Zuruecksetzen(string konto) => cache.Remove(Key(konto));

    private static string Key(string konto) => $"login:{konto.ToLowerInvariant()}";
}
