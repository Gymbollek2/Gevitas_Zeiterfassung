# Zeiterfassung in Azure betreiben

## Alles auf einmal anlegen

`infra/main.bicep` legt Web-App (Linux, .NET 10), Azure SQL und den E-Mail-Versand an. Zugriffe laufen über eine
Managed Identity, deshalb gibt es keine Datenbank- oder Mail-Passwörter.

**Das kostet laufend Geld** (App Service B1 und Azure SQL Basic). Die Preise stehen im
[Azure-Preisrechner](https://azure.microsoft.com/de-de/pricing/calculator/).

```powershell
az login
az group create -n gevitas-zeiterfassung -l germanywestcentral
az deployment group create -g gevitas-zeiterfassung -f infra/main.bicep
```

Der letzte Befehl fragt nach `ersterAdminPasswort`. Damit meldest du dich später einmalig als `admin` an und legst
dann ein eigenes Passwort fest. Am Ende stehen in den Outputs der App-Name und die URL.

## Anwendung veröffentlichen

```powershell
dotnet publish GevitasZeiterfassung/GevitasZeiterfassung -c Release -o publish
Compress-Archive publish/* publish.zip -Force
az webapp deploy -g gevitas-zeiterfassung -n <App-Name> --src-path publish.zip --type zip
```

Aus Visual Studio geht es ebenfalls. Bei einer schon vorhandenen Web-App muss vorher der Laufzeitstapel auf .NET 10
und im Veröffentlichungsprofil das Zielframework auf `net10.0` gestellt werden.

Die Datenbank wird beim ersten Start automatisch angelegt und bei neuen Versionen aktualisiert.

## Einstellungen

In Azure unter „Umgebungsvariablen“, lokal in `appsettings.json`. Verschachtelte Namen werden in Azure mit `__`
geschrieben, also `Email__Versand`.

| Einstellung | Bedeutung |
| --- | --- |
| `Database:Provider` | `Sqlite` (lokal) oder `SqlServer` (Azure SQL) |
| `ConnectionStrings:DefaultConnection` | Verbindung zur Datenbank |
| `ErsterAdmin:Passwort` | Legt bei leerer Datenbank den Benutzer `admin` an. Lokal (`appsettings.Local.json`, wird nicht eingecheckt) gelten diese Zugangsdaten immer. |
| `Zeiterfassung:Zeitzone` | Zeitzone fürs Stempeln, Standard `Europe/Berlin` |
| `Zeiterfassung:SollzeitProTag` | Standard `08:00` |
| `Zeiterfassung:ErinnerungNach` | Wann ans Ausstempeln erinnert wird, Standard `10:00` Stunden |
| `Email:Versand` | `Aus`, `Azure` oder `Smtp` |
| `Email:AppUrl` | Adresse der Anwendung. Ohne sie haben die Mails keinen Knopf zur passenden Seite. |

Rollen, Zuständigkeiten und die übrigen Regeln stehen in [rollen.md](rollen.md).

SQLite ist nur für den lokalen Betrieb gedacht. Auf dem Netzlaufwerk von App Service drohen Sperrprobleme.

## E-Mail über Azure

`main.bicep` richtet das schon ein. Nur den Mailversand anlegen, zum Beispiel für lokale Tests:

```powershell
$ich = az ad signed-in-user show --query id -o tsv
az deployment group create -g gevitas-zeiterfassung -f infra/email.bicep -p principalId=$ich principalType=User --query properties.outputs
```

Die beiden Outputs kommen nach `Email:Azure:Endpoint` und `Email:Azure:Absender`, dazu `Email:Versand` = `Azure`.
Lokal wird die Anmeldung von `az login` benutzt.

Der Dienst kann nur senden, einen Posteingang gibt es nicht.

### Mails landen im Spam

Die kostenlose Adresse (`…azurecomm.net`) ist nur zum Testen geeignet, viele Anbieter sortieren sie als Spam ein.
Für den echten Betrieb braucht es eine eigene Domain:

1. Im Azure-Portal im E-Mail-Dienst eine benutzerdefinierte Domain hinzufügen.
2. Die angezeigten Einträge (Bestätigung, SPF, DKIM) beim Domain-Anbieter eintragen und in Azure bestätigen.
3. Zusätzlich einen DMARC-Eintrag anlegen, für den Anfang `v=DMARC1; p=none` unter `_dmarc`.
4. Unter der Domain den Absender `Gevitas_Zeiterfassung` anlegen und die Domain mit dem Kommunikationsdienst verbinden.
5. `Email:Azure:Absender` auf die neue Adresse ändern.

## E-Mail über ein eigenes SMTP-Postfach

```powershell
cd GevitasZeiterfassung/GevitasZeiterfassung
dotnet user-secrets set "Email:Versand" "Smtp"
dotnet user-secrets set "Email:Smtp:Host" "smtp.anbieter.de"
dotnet user-secrets set "Email:Smtp:Benutzername" "…"
dotnet user-secrets set "Email:Smtp:Passwort" "…"
```

Der Absender steht in `Email:Smtp:Absender`. Voreingestellt sind Port 587 und STARTTLS; für Port 465 zusätzlich
`Email:Smtp:Port` = `465` und `Email:Smtp:Sicherheit` = `SslOnConnect` setzen. Port 25 ist in Azure gesperrt.
Das Passwort gehört nicht in `appsettings.json`, weil die Datei im Git-Repository liegt.

Ob der Versand klappt, zeigt die Seite **E-Mail** in der Anwendung (nur für Admins).

## Icon des Absenders

Oben in jeder Mail steht das Icon der Zeiterfassung, es hängt an der Mail und wird nicht aus dem Netz geladen.

Das Bild neben dem Absender im Posteingang legt dagegen das Mailprogramm fest. Bei einem eigenen Postfach (Microsoft 365,
Google Workspace) lädst du dafür `docs/absender-icon.png` als Profilbild des Postfachs hoch. Die kostenlose Adresse von
Azure hat kein Profil. Dort geht es nur mit eigener Domain und BIMI, was meist ein kostenpflichtiges Zertifikat braucht.
