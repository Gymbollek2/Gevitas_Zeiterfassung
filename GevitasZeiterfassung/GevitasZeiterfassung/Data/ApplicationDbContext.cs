using GevitasZeiterfassung.Models;
using Microsoft.EntityFrameworkCore;

namespace GevitasZeiterfassung.Data;

/// <summary>SQLite-Variante: die Kopie für den Notbetrieb. Gearbeitet wird sonst mit der <see cref="Hauptdatenbank"/>.</summary>
public class ApplicationDbContext : DbContext
{
    public ApplicationDbContext(DbContextOptions<ApplicationDbContext> options) : base(options)
    {
    }

    protected ApplicationDbContext(DbContextOptions options) : base(options)
    {
    }

    public DbSet<Mitarbeiter> Mitarbeiter { get; set; }
    public DbSet<Zeitbuchung> Zeitbuchungen { get; set; }
    public DbSet<Buchungsprotokoll> Buchungsprotokolle { get; set; }
    public DbSet<Tagesbemerkung> Tagesbemerkungen { get; set; }
    public DbSet<Abwesenheitsart> Abwesenheitsarten { get; set; }
    public DbSet<Abwesenheit> Abwesenheiten { get; set; }
    public DbSet<Antrag> Antraege { get; set; }
    public DbSet<Tagesberechtigung> Tagesberechtigungen { get; set; }
    public DbSet<Kontobuchung> Kontobuchungen { get; set; }
    public DbSet<Regelquittierung> Regelquittierungen { get; set; }
    public DbSet<Benachrichtigung> Benachrichtigungen { get; set; }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        // Die beiden ersten Tabellen gibt es seit Version 1, deshalb behalten sie ihre alten Namen.
        modelBuilder.Entity<Mitarbeiter>(e =>
        {
            e.ToTable("Users");
            e.Property(m => m.Id).HasColumnName("UserID");
            e.Property(m => m.PasswortHash).HasColumnName("Password");
            e.HasIndex(m => m.Personalnummer).IsUnique();
            e.HasOne(m => m.Vorgesetzter).WithMany().HasForeignKey(m => m.VorgesetzterId).OnDelete(DeleteBehavior.NoAction);
            e.HasOne(m => m.AbweichenderGenehmiger).WithMany().HasForeignKey(m => m.AbweichenderGenehmigerId).OnDelete(DeleteBehavior.NoAction);
        });

        modelBuilder.Entity<Zeitbuchung>(e =>
        {
            e.ToTable("Zeits");
            e.Property(b => b.Id).HasColumnName("ZeitID");
            e.Property(b => b.MitarbeiterId).HasColumnName("UserID");
            e.HasIndex(b => new { b.MitarbeiterId, b.Datum });
        });

        modelBuilder.Entity<Buchungsprotokoll>(e =>
        {
            e.HasIndex(p => new { p.MitarbeiterId, p.Datum });
            e.Property(p => p.Details).HasMaxLength(500);
            e.Property(p => p.Bemerkung).HasMaxLength(1000);
            e.Property(p => p.AusgefuehrtVonName).HasMaxLength(210);
            e.HasOne<Mitarbeiter>().WithMany().HasForeignKey(p => p.MitarbeiterId);
        });

        modelBuilder.Entity<Tagesbemerkung>(e =>
        {
            e.HasIndex(t => new { t.MitarbeiterId, t.Datum }).IsUnique();
            e.Property(t => t.Text).HasMaxLength(1000);
            e.HasOne<Mitarbeiter>().WithMany().HasForeignKey(t => t.MitarbeiterId);
        });

        modelBuilder.Entity<Abwesenheitsart>(e =>
        {
            e.HasKey(a => a.Code);
            e.Property(a => a.Code).HasMaxLength(10);
            e.Property(a => a.Name).HasMaxLength(150);
            e.Property(a => a.Farbe).HasMaxLength(20);
            e.Property(a => a.UmbuchenNach).HasMaxLength(10);
        });

        modelBuilder.Entity<Abwesenheit>(e =>
        {
            e.HasIndex(a => new { a.MitarbeiterId, a.Von, a.Bis });
            e.HasOne(a => a.Mitarbeiter).WithMany().HasForeignKey(a => a.MitarbeiterId);
            e.HasOne(a => a.Art).WithMany().HasForeignKey(a => a.ArtCode).OnDelete(DeleteBehavior.NoAction);
            e.Property(a => a.Bemerkung).HasMaxLength(1000);
        });

        modelBuilder.Entity<Antrag>(e =>
        {
            e.HasIndex(a => new { a.GenehmigerId, a.Status });
            e.HasIndex(a => new { a.AntragstellerId, a.Status });
            e.HasOne(a => a.Antragsteller).WithMany().HasForeignKey(a => a.AntragstellerId);

            // Azure SQL erlaubt nur einen Löschpfad je Tabelle; die Verweise löst MitarbeiterService beim Entfernen auf.
            e.HasOne(a => a.Genehmiger).WithMany().HasForeignKey(a => a.GenehmigerId).OnDelete(DeleteBehavior.NoAction);
            e.HasOne(a => a.EntschiedenVon).WithMany().HasForeignKey(a => a.EntschiedenVonId).OnDelete(DeleteBehavior.NoAction);
            e.HasOne(a => a.Abwesenheit).WithMany().HasForeignKey(a => a.AbwesenheitId).OnDelete(DeleteBehavior.NoAction);
            e.Property(a => a.Bemerkung).HasMaxLength(1000);
            e.Property(a => a.Entscheidungsbemerkung).HasMaxLength(1000);
        });

        modelBuilder.Entity<Tagesberechtigung>(e =>
        {
            e.HasIndex(t => new { t.MitarbeiterId, t.Datum }).IsUnique();
            e.HasOne<Mitarbeiter>().WithMany().HasForeignKey(t => t.MitarbeiterId);
        });

        modelBuilder.Entity<Kontobuchung>(e =>
        {
            e.HasIndex(k => new { k.MitarbeiterId, k.Datum });
            e.HasIndex(k => k.Vorgang);
            e.Property(k => k.Text).HasMaxLength(200);
            e.Property(k => k.Bemerkung).HasMaxLength(1000);
            e.HasOne<Mitarbeiter>().WithMany().HasForeignKey(k => k.MitarbeiterId);
        });

        modelBuilder.Entity<Regelquittierung>(e =>
        {
            e.HasIndex(r => new { r.MitarbeiterId, r.Datum, r.Regelcode }).IsUnique();
            e.Property(r => r.Regelcode).HasMaxLength(50);
            e.HasOne<Mitarbeiter>().WithMany().HasForeignKey(r => r.MitarbeiterId);
        });

        modelBuilder.Entity<Benachrichtigung>(e =>
        {
            e.HasIndex(b => new { b.MitarbeiterId, b.Gelesen });
            e.Property(b => b.Titel).HasMaxLength(200);
            e.Property(b => b.Text).HasMaxLength(2000);
            e.Property(b => b.Link).HasMaxLength(500);
            e.HasOne<Mitarbeiter>().WithMany().HasForeignKey(b => b.MitarbeiterId);
        });
    }
}
