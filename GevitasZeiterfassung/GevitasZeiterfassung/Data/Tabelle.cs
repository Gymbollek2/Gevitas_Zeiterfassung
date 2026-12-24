using System.Globalization;
using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata;

namespace GevitasZeiterfassung.Data;

/// <summary>
/// Eine Tabelle des Modells, deren Zeilen sich zwischen zwei Datenbanken kopieren lassen. Weil alles aus dem Modell kommt,
/// gehören neue Tabellen und Felder automatisch dazu.
/// </summary>
public abstract class Tabelle(string name, string schluesselspalte, bool nummeriert)
{
    private const int Blockgroesse = 2000;

    public string Name { get; } = name;
    public string Schluesselspalte { get; } = schluesselspalte;

    /// <summary>Der Schlüssel ist eine Nummer, die die Datenbank vergibt.</summary>
    public bool Nummeriert { get; } = nummeriert;

    /// <summary>Alle Tabellen, übergeordnete zuerst.</summary>
    public static IReadOnlyList<Tabelle> Alle(IModel model)
    {
        var offen = model.GetEntityTypes().ToList();
        var sortiert = new List<IEntityType>();
        while (offen.Count > 0)
        {
            var naechste = offen.First(t => t.GetForeignKeys().All(f => f.PrincipalEntityType == t || sortiert.Contains(f.PrincipalEntityType)));
            offen.Remove(naechste);
            sortiert.Add(naechste);
        }

        return sortiert.Select(typ =>
        {
            var schluessel = typ.FindPrimaryKey()!.Properties.Single();
            return (Tabelle)Activator.CreateInstance(typeof(Tabelle<,>).MakeGenericType(typ.ClrType, schluessel.ClrType),
                typ.GetTableName(), schluessel.GetColumnName(), schluessel.Name, schluessel.ClrType == typeof(int))!;
        }).ToList();
    }

    /// <summary>Kopiert den kompletten Inhalt in leere Tabellen.</summary>
    public static async Task AllesKopierenAsync(IReadOnlyList<Tabelle> tabellen, DbContext quelle, DbContext ziel)
    {
        foreach (var tabelle in tabellen)
        {
            // Verweist eine Tabelle auf sich selbst, müssen alle Zeilen zusammenbleiben.
            var aufSichSelbst = ziel.Model.GetEntityTypes().Single(t => t.GetTableName() == tabelle.Name).GetForeignKeys().Any(f => f.PrincipalEntityType == f.DeclaringEntityType);
            foreach (var block in (await tabelle.LesenAsync(quelle)).Chunk(aufSichSelbst ? int.MaxValue : Blockgroesse))
            {
                ziel.AddRange(block);
                await SpeichernAsync(ziel);
            }
        }
    }

    public static async Task LeerenAsync(IReadOnlyList<Tabelle> tabellen, DbContext db)
    {
        foreach (var tabelle in tabellen.Reverse())
        {
            await tabelle.LeerenAsync(db);
        }
    }

    /// <summary>Bringt die genannten Zeilen im Ziel auf den Stand der Quelle. Was es dort nicht mehr gibt, wird gelöscht.</summary>
    public static async Task ZeilenKopierenAsync(IReadOnlyList<Tabelle> tabellen, DbContext quelle, DbContext ziel, IEnumerable<(string Tabelle, string Schluessel)> zeilen)
    {
        var schluessel = zeilen.ToLookup(z => z.Tabelle, z => z.Schluessel);
        var entfallen = new List<object>();
        foreach (var tabelle in tabellen.Where(t => schluessel.Contains(t.Name)))
        {
            entfallen.AddRange(await tabelle.UebernehmenAsync(quelle, ziel, schluessel[tabelle.Name].Distinct().ToList()));
        }

        // Alles in einem Rutsch, dann findet EF eine Reihenfolge, die zu Verweisen und eindeutigen Feldern passt.
        ziel.RemoveRange(entfallen);
        await SpeichernAsync(ziel);
    }

    private static async Task SpeichernAsync(DbContext ziel)
    {
        // Verweise auf dieselbe Tabelle (Führungskraft, Vertretung) können im Kreis laufen, deshalb kommen sie erst danach dazu.
        var nachtraege = (
            from eintrag in ziel.ChangeTracker.Entries().Where(e => e.State == EntityState.Added).ToList()
            from verweis in eintrag.Metadata.GetForeignKeys().Where(f => f.PrincipalEntityType == eintrag.Metadata)
            let feld = eintrag.Property(verweis.Properties.Single().Name)
            where feld.CurrentValue is not null
            select (feld, wert: feld.CurrentValue)).ToList();
        nachtraege.ForEach(n => n.feld.CurrentValue = null);
        try
        {
            await ziel.SaveChangesAsync();
            nachtraege.ForEach(n => n.feld.CurrentValue = n.wert);
            await ziel.SaveChangesAsync();
        }
        finally
        {
            ziel.ChangeTracker.Clear();
        }
    }

    public abstract Task<IReadOnlyList<object>> LesenAsync(DbContext db);

    protected abstract Task LeerenAsync(DbContext db);

    /// <returns>Zeilen, die im Ziel zu löschen sind.</returns>
    protected abstract Task<IEnumerable<object>> UebernehmenAsync(DbContext quelle, DbContext ziel, IReadOnlyList<string> schluessel);
}

public class Tabelle<T, TKey>(string name, string schluesselspalte, string schluesselfeld, bool nummeriert) : Tabelle(name, schluesselspalte, nummeriert)
    where T : class where TKey : notnull
{
    private readonly Expression<Func<T, TKey>> _schluessel = zeile => EF.Property<TKey>(zeile, schluesselfeld);

    public override async Task<IReadOnlyList<object>> LesenAsync(DbContext db) => await db.Set<T>().AsNoTracking().OrderBy(_schluessel).ToListAsync();

    protected override Task LeerenAsync(DbContext db) => db.Set<T>().ExecuteDeleteAsync();

    protected override async Task<IEnumerable<object>> UebernehmenAsync(DbContext quelle, DbContext ziel, IReadOnlyList<string> schluessel)
    {
        var gesucht = schluessel.Select(s => (TKey)Convert.ChangeType(s, typeof(TKey), CultureInfo.InvariantCulture)).ToList();
        Expression<Func<T, bool>> auswahl = zeile => gesucht.Contains(EF.Property<TKey>(zeile, schluesselfeld));
        var vorhanden = (await ziel.Set<T>().Where(auswahl).ToListAsync()).ToDictionary(zeile => Schluessel(ziel.Entry(zeile)));
        foreach (var zeile in await quelle.Set<T>().AsNoTracking().Where(auswahl).ToListAsync())
        {
            if (vorhanden.Remove(Schluessel(quelle.Entry(zeile)), out var alt))
            {
                ziel.Entry(alt).CurrentValues.SetValues(zeile);
            }
            else
            {
                ziel.Add(zeile);
            }
        }

        return vorhanden.Values;
    }

    private TKey Schluessel(EntityEntry eintrag) => (TKey)eintrag.Property(schluesselfeld).CurrentValue!;
}
