# Zeiterfassung in Azure betreiben

## Alles auf einmal anlegen

`infra/main.bicep` legt Web-App (Linux, .NET 10), Azure SQL und den E-Mail-Versand an. Zugriffe laufen über eine
Managed Identity, deshalb gibt es keine Datenbank- oder Mail-Passwörter.

```powershell
az login
az group create -n gevitas-zeiterfassung -l germanywestcentral
az deployment group create -g gevitas-zeiterfassung -f infra/main.bicep -p location=swedencentral
```

Voreingestellt sind die **kostenlosen Stufen** (App Service F1 und das Gratisangebot von Azure SQL). Ist ihr Kontingent
verbraucht, pausieren sie, statt Kosten zu verursachen. Postgres gibt es in Azure nur gegen Geld, deshalb läuft dort Azure SQL.

- Das Gratisangebot reicht für rund 55 Stunden Datenbankbetrieb im Monat. Danach und immer wenn die Datenbank schläft, arbeitet
  die Anwendung mit ihrer SQLite-Kopie weiter und überträgt alles später (siehe [datenbank.md](datenbank.md)).
- Ohne Besucher schläft die Anwendung ein. Der nächste Aufruf dauert dann etwas länger.
- Solange sie schläft, erinnert sie niemanden ans Ausstempeln.
- Neue Abos haben nicht in jeder Region einen kostenlosen Platz. In Schweden, Österreich, Polen und Italien ging es.

Mit `-p kostenlos=false` läuft sie durchgehend und schneller, **kostet dann aber laufend Geld** (App Service B1 und
Azure SQL Basic, siehe [Azure-Preisrechner](https://azure.microsoft.com/de-de/pricing/calculator/)).

Der letzte Befehl fragt nach `ersterAdminPasswort`. Damit meldest du dich später einmalig als `admin` an und legst
dann ein eigenes Passwort fest. Am Ende stehen in den Outputs der App-Name und die URL.

## Anwendung veröffentlichen

```powershell
dotnet publish GevitasZeiterfassung/GevitasZeiterfassung -c Release -o publish
tar -a -cf publish.zip -C publish (Get-ChildItem publish -Name)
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
| `Database:…`, `ConnectionStrings:…` | siehe [datenbank.md](datenbank.md) |
| `ErsterAdmin:Passwort` | Legt bei leerer Datenbank den Benutzer `admin` an. Lokal (`appsettings.Local.json`, wird nicht eingecheckt) gelten diese Zugangsdaten immer. |
| `Zeiterfassung:Zeitzone` | Zeitzone fürs Stempeln, Standard `Europe/Berlin` |
| `Zeiterfassung:SollzeitProTag` | Standard `08:00` |
| `Zeiterfassung:ErinnerungNach` | Wann ans Ausstempeln erinnert wird, Standard `10:00` Stunden |
| `Email:Versand` | `Aus`, `Azure` oder `Smtp` |
| `Email:AppUrl` | Adresse der Anwendung. Ohne sie haben die Mails keinen Knopf zur passenden Seite. |

Rollen, Zuständigkeiten und die übrigen Regeln stehen in [rollen.md](rollen.md).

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

## Chrome meldet „Gefährliche Website“

Google stuft neue Anmeldeseiten auf `azurewebsites.net` manchmal fälschlich als Phishing ein, vor allem wenn sie das Logo
einer Firma zeigen. Den Eintrag kann nur Google löschen:

1. Den Fehler unter <https://safebrowsing.google.com/safebrowsing/report_error/> melden.
2. Hilft das nicht, die Adresse in der [Google Search Console](https://search.google.com/search-console) anmelden (Methode
   „HTML-Tag“), den Wert aus `content` als Einstellung `Google__Bestaetigung` in Azure eintragen und unter
   „Sicherheitsprobleme“ eine Überprüfung beantragen.

Dauerhaft hilft eine Adresse unter der Domain der Firma, zum Beispiel `zeiterfassung.<firma>.de`. Eigene Domains gibt es in
App Service erst ab einer kostenpflichtigen Stufe.
