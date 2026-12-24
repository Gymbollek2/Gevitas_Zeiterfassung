using Microsoft.EntityFrameworkCore;

namespace GevitasZeiterfassung.Data;

/// <summary>
/// Gleiches Modell für Postgres. Der eigene Typ ist nötig, weil EF Core Migrationen pro Datenbanksystem trennt.
/// </summary>
public class PostgresDbContext(DbContextOptions<PostgresDbContext> options) : ApplicationDbContext(options)
{
    // Alle Zeitpunkte sind Ortszeit der Firma (siehe Uhr), Postgres soll sie nicht in UTC umrechnen.
    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder) =>
        configurationBuilder.Properties<DateTime>().HaveColumnType("timestamp without time zone");
}
