using Microsoft.EntityFrameworkCore;

namespace GevitasZeiterfassung.Data;

/// <summary>Gleiches Modell für Azure SQL. Der eigene Typ ist nötig, weil EF Core Migrationen pro Datenbanksystem trennt.</summary>
public class SqlServerDbContext(DbContextOptions<SqlServerDbContext> options) : ApplicationDbContext(options)
{
    public static string Trigger(string tabelle) => $"aenderung_{tabelle}";

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        // Anders als IDENTITY lassen Sequenzen zu, dass der Abgleich Zeilen mit ihrer vorhandenen Nummer einfügt.
        SqlServerModelBuilderExtensions.UseKeySequences(modelBuilder);
        foreach (var tabelle in modelBuilder.Model.GetEntityTypes().ToList())
        {
            modelBuilder.Entity(tabelle.ClrType).ToTable(t => t.HasTrigger(Trigger(tabelle.GetTableName()!)));
        }
    }
}
