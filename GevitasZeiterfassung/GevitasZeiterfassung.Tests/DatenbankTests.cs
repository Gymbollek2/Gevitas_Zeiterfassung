using GevitasZeiterfassung.Data;
using GevitasZeiterfassung.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace GevitasZeiterfassung.Tests;

public class DatenbankTests : AppTests
{
    [Fact]
    public async Task Vorhandene_Mitarbeiter_und_Zeiten_bleiben_beim_Wechsel_auf_Rollen_erhalten()
    {
        await using (var db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite($"Data Source={App.DbPath}").Options))
        {
            await db.GetService<IMigrator>().MigrateAsync("20261223232437_StempeluhrUndEmail");
            await db.Database.ExecuteSqlRawAsync("""
                INSERT INTO Users (UserID, Personalnummer, Vorname, Nachname, Password, Gruppe, Email, ErinnerungAktiv, PasswortAendern) VALUES
                    (1, 'admin', 'Alex', 'Admin', 'YWJj', 'Admin', NULL, 1, 0), (2, '7', 'Mia', 'Muster', 'YWJj', 'Mitarbeiter', 'mia@example.com', 0, 0);
                INSERT INTO Zeits (ZeitID, UserID, Datum, Beginn, Ende, ErinnerungGesendet) VALUES
                    (1, 2, '2026-07-10 00:00:00', '08:00:00', '16:30:00', 0), (2, 2, '2026-07-13 00:00:00', '22:00:00', '06:00:00', 0);
                """);
        }

        var personen = await App.WithDbAsync(db => db.Mitarbeiter.OrderBy(m => m.Id).ToListAsync());
        Assert.Equal([Rolle.Administrator, Rolle.Mitarbeiter], personen.Select(p => p.Rolle));
        Assert.All(personen, p => Assert.Equal((true, 480, 30), (p.Aktiv, p.SollMinutenProTag, p.Jahresurlaub)));
        Assert.Equal(("mia@example.com", false), (personen[1].Email, personen[1].ErinnerungAktiv));

        var zeiten = await App.WithDbAsync(db => db.Zeitbuchungen.OrderBy(z => z.Id).ToListAsync());
        Assert.Equal([(new DateOnly(2026, 7, 10), new TimeOnly(8, 0), new TimeOnly(16, 30)), (new DateOnly(2026, 7, 13), new TimeOnly(22, 0), new TimeOnly(6, 0))],
            zeiten.Select(z => (z.Datum, z.Beginn, z.Ende!.Value)));
        Assert.Equal("/", (await (await App.LoginAsync("7", "abc")).GetAsync("/")).Pfad);
    }

    [Fact]
    public async Task Modell_und_Migrationen_passen_zusammen()
    {
        Assert.False(await App.WithDbAsync(db => Task.FromResult(db.Database.HasPendingModelChanges())));
        await using var postgres = new PostgresDbContext(new DbContextOptionsBuilder<PostgresDbContext>().UseNpgsql("Host=.").Options);
        Assert.False(postgres.Database.HasPendingModelChanges());
        await using var sqlServer = new SqlServerDbContext(new DbContextOptionsBuilder<SqlServerDbContext>().UseSqlServer("Server=.").Options);
        Assert.False(sqlServer.Database.HasPendingModelChanges());
    }
}
