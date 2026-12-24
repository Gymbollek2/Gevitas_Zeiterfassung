# Datenbank

Die Anwendung arbeitet mit einer Hauptdatenbank: **Postgres** auf dem eigenen Rechner, **Azure SQL** in Azure. Daneben führt sie
ständig eine **SQLite-Kopie** mit. Fällt die Hauptdatenbank aus, geht es damit ohne Unterbrechung weiter.

## Auf dem eigenen Rechner einrichten

```powershell
./scripts/postgres-einrichten.ps1
```

Das Skript legt die Datenbank `zeiterfassung` samt eigenem Benutzer an und trägt die Verbindung in
`appsettings.Local.json` ein. Es fragt einmal nach dem Passwort des Postgres-Benutzers `postgres`. Beim nächsten Start legt
die Anwendung die Tabellen an und übernimmt alle Daten aus der bisherigen SQLite-Datei.

## Was automatisch passiert

| Wann | Was |
|---|---|
| beim Start | Neue Tabellen und Felder werden in beiden Datenbanken angelegt. |
| nach jeder Änderung | Die geänderten Zeilen landen sofort auch in SQLite. Änderungen direkt in der Hauptdatenbank (zum Beispiel mit pgAdmin) folgen nach höchstens 15 Sekunden. |
| Hauptdatenbank fällt aus | Die Anwendung wechselt zu SQLite. Eine Eingabe, die gerade unterwegs war, wird wiederholt. Administratoren sehen einen Hinweis. |
| Hauptdatenbank ist zurück | Alles aus dem Notbetrieb wird übertragen, danach läuft wieder die Hauptdatenbank. |
| Hauptdatenbank ist leer | Sie bekommt den ganzen Inhalt der SQLite-Datei. |
| SQLite-Datei ist beim Start gestört | Die Anwendung startet mit der Hauptdatenbank und holt die Kopie nach. Das passiert zum Beispiel, wenn Azure beim Hochladen die alte Version kurz weiterlaufen lässt. Eine beschädigte Datei wird als `….defekt-….bak` beiseitegelegt und ersetzt. |

Wurde dieselbe Zeile während des Ausfalls in beiden Datenbanken geändert, gilt die spätere Änderung. Zeilen, die nicht mehr
passen (zum Beispiel eine inzwischen vergebene Personalnummer), bleiben weg und stehen im Protokoll. Vor jeder Übertragung
wird die SQLite-Datei als `….abgleich-….bak` gesichert, die letzten fünf bleiben liegen.

Im Notbetrieb darf nur **eine** Instanz der Anwendung laufen, denn jede hat ihre eigene SQLite-Datei.

## Das Datenmodell ändern

1. Klasse in `Models` ändern, neue Tabellen zusätzlich in `ApplicationDbContext` eintragen.
2. `./scripts/neue-migration.ps1 NameDerAenderung` ausführen, das erzeugt die Migrationen für alle Datenbanken.

Der Rest passiert beim nächsten Start. Auch der Abgleich kennt neue Tabellen und Felder dann von selbst.

## Einstellungen

| Einstellung | Bedeutung |
|---|---|
| `Database:Provider` | `Postgres` oder `SqlServer` (beide mit SQLite-Kopie) oder `Sqlite` (nur SQLite) |
| `ConnectionStrings:Postgres`, `ConnectionStrings:SqlServer` | Verbindung zur Hauptdatenbank |
| `ConnectionStrings:Bisherige` | Nur für einen Umzug in Azure: alte Azure-SQL-Datenbank, aus der eine leere neue gefüllt wird |
| `ConnectionStrings:Sqlite` | Datei für die Kopie |
| `Database:AbgleichSekunden` | Wie oft nach Änderungen in der Hauptdatenbank gesehen wird. Nach einem Ausfall wird der Abstand länger, höchstens fünf Minuten. |

## Tests

Die Tests zum Ausfall starten einen eigenen Postgres-Server aus den installierten Programmen und eine eigene LocalDB-Instanz. Fehlt
eines davon, werden sie übersprungen. Mit
`TEST_POSTGRES="Host=localhost;Username=postgres;Password=…"` laufen auch alle übrigen Tests gegen Postgres.
