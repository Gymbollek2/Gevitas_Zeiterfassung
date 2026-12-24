using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using Microsoft.Data.SqlClient;

namespace GevitasZeiterfassung.Tests;

/// <summary>Ein Datenbankserver nur für die Tests, der sich an- und abschalten lässt.</summary>
public interface ITestserver : IDisposable
{
    /// <summary>Wert für Database:Provider.</summary>
    string Anbieter { get; }

    /// <summary>Warum es den Server auf diesem Rechner nicht gibt, sonst null.</summary>
    string? Fehlt { get; }

    string Verbindung(string datenbank);
    void Einschalten();

    /// <summary>Bricht alle Verbindungen sofort ab, wie bei einem Absturz.</summary>
    void Abschalten();
}

/// <summary>Ein eigener Postgres-Server aus den installierten Programmen. Der Server auf dem Rechner bleibt unberührt.</summary>
public sealed class PostgresServer : ITestserver
{
    /// <summary>Ordner mit initdb und pg_ctl, oder null, wenn Postgres nicht installiert ist.</summary>
    private static readonly string? Programme = Environment.GetEnvironmentVariable("POSTGRES_BIN")
        ?? new[] { @"C:\Program Files\PostgreSQL", "/usr/lib/postgresql" }
            .Where(Directory.Exists).SelectMany(Directory.GetDirectories)
            .Where(o => int.TryParse(Path.GetFileName(o), out _)).OrderByDescending(o => int.Parse(Path.GetFileName(o)))
            .Select(o => Path.Combine(o, "bin")).FirstOrDefault(Directory.Exists);

    private readonly string _ordner = Path.Combine(Path.GetTempPath(), $"gevitas-postgres-{Guid.NewGuid():N}");
    private readonly int _port;

    public PostgresServer()
    {
        using var platz = new TcpListener(IPAddress.Loopback, 0);
        platz.Start();
        _port = ((IPEndPoint)platz.LocalEndpoint).Port;
        platz.Stop();
        if (Programme is not null)
        {
            Ausfuehren(Programm("initdb"), "-D", _ordner, "-U", "postgres", "-A", "trust", "-E", "UTF8", "--locale=C", "--no-sync");
            Einschalten();
        }
    }

    public string Anbieter => "Postgres";
    public string? Fehlt => Programme is null ? "Postgres ist nicht installiert (oder POSTGRES_BIN setzen)." : null;
    public string Verbindung(string datenbank) => $"Host=127.0.0.1;Port={_port};Username=postgres;Database={datenbank}";

    public void Einschalten() =>
        Ausfuehren(Programm("pg_ctl"), "-D", _ordner, "-w", "-l", _ordner + ".log", "-o", $"-p {_port} -c listen_addresses=127.0.0.1 -c fsync=off", "start");

    public void Abschalten() => Ausfuehren(Programm("pg_ctl"), "-D", _ordner, "-w", "-m", "immediate", "stop");

    private static string Programm(string name) => Path.Combine(Programme!, name);

    internal static void Ausfuehren(string programm, params string[] argumente)
    {
        using var prozess = Process.Start(new ProcessStartInfo(programm, argumente) { UseShellExecute = true, WindowStyle = ProcessWindowStyle.Hidden })!;
        prozess.WaitForExit();
        if (prozess.ExitCode != 0)
        {
            throw new InvalidOperationException($"{programm} endete mit {prozess.ExitCode}.");
        }
    }

    public void Dispose()
    {
        if (Programme is not null)
        {
            Abschalten();
            Directory.Delete(_ordner, recursive: true);
            File.Delete(_ordner + ".log");
        }
    }
}

/// <summary>Eine eigene LocalDB-Instanz nur für die Tests, als Ersatz für Azure SQL. LocalDB gibt es nur unter Windows.</summary>
public sealed class SqlServerLokal : ITestserver
{
    private static readonly string? Programm = Directory.Exists(@"C:\Program Files\Microsoft SQL Server")
        ? Directory.GetFiles(@"C:\Program Files\Microsoft SQL Server", "SqlLocalDB.exe", SearchOption.AllDirectories).Order().LastOrDefault()
        : null;

    private readonly string _instanz = $"gevitas-test-{Guid.NewGuid():N}";

    public SqlServerLokal()
    {
        if (Programm is not null)
        {
            Ausfuehren("create", _instanz, "-s");
        }
    }

    public string Anbieter => "SqlServer";
    public string? Fehlt => Programm is null ? "SQL Server LocalDB ist nicht installiert." : null;
    public string Verbindung(string datenbank) => $@"Server=(localdb)\{_instanz};Database={datenbank};Integrated Security=True;TrustServerCertificate=True";

    // Eine gestoppte Instanz würde beim Verbinden von selbst wieder starten. Offline geschaltete Datenbanken verhalten sich wie eine Pause in Azure.
    public void Einschalten() => FuerAlleDatenbanken("SET ONLINE");
    public void Abschalten() => FuerAlleDatenbanken("SET OFFLINE WITH ROLLBACK IMMEDIATE");

    private void FuerAlleDatenbanken(string befehl, string danach = "")
    {
        using var verbindung = new SqlConnection(Verbindung("master"));
        verbindung.Open();
        using var alle = new SqlCommand("SELECT name FROM sys.databases WHERE name LIKE 'test[_]%'", verbindung);
        using var leser = alle.ExecuteReader();
        var namen = leser.Cast<System.Data.IDataRecord>().Select(z => z.GetString(0)).ToList();
        leser.Close();
        foreach (var name in namen)
        {
            new SqlCommand($"ALTER DATABASE [{name}] {befehl}; {string.Format(danach, name)}", verbindung).ExecuteNonQuery();
        }
    }

    private static void Ausfuehren(params string[] argumente) => PostgresServer.Ausfuehren(Programm!, argumente);

    public void Dispose()
    {
        if (Programm is null)
        {
            return;
        }

        // LocalDB legt die Dateien im Benutzerordner ab, beim Löschen der Instanz blieben sie liegen.
        Einschalten();
        FuerAlleDatenbanken("SET SINGLE_USER WITH ROLLBACK IMMEDIATE", "DROP DATABASE [{0}]");
        Ausfuehren("stop", _instanz, "-k");
        Ausfuehren("delete", _instanz);
    }
}
