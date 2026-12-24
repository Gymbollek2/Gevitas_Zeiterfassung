using Microsoft.EntityFrameworkCore;

namespace GevitasZeiterfassung.Data;

/// <summary>
/// Gleiches Modell für Azure SQL. Der eigene Typ ist nötig, weil EF Core Migrationen pro Datenbanksystem trennt.
/// </summary>
public class SqlServerDbContext(DbContextOptions<SqlServerDbContext> options) : ApplicationDbContext(options);
