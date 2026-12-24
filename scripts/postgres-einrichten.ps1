<#
.SYNOPSIS
Legt auf diesem Rechner die Postgres-Datenbank für die Zeiterfassung an und trägt die Verbindung in appsettings.Local.json ein.
.DESCRIPTION
Fragt einmal nach dem Passwort des Postgres-Benutzers "postgres". Die Tabellen und vorhandene Daten übernimmt die Anwendung
beim nächsten Start selbst. Das Skript lässt sich gefahrlos wiederholen.
#>
param(
    [string]$Server = '127.0.0.1',
    [int]$Port = 5432,
    [string]$Datenbank = 'zeiterfassung',
    [string]$Benutzer = 'gevitas',
    [string]$Einstellungen = "$PSScriptRoot\..\GevitasZeiterfassung\GevitasZeiterfassung\appsettings.Local.json"
)
$ErrorActionPreference = 'Stop'

$bin = Get-ChildItem 'C:\Program Files\PostgreSQL\*\bin' -Directory | Sort-Object { [int]$_.Parent.Name } -Descending | Select-Object -First 1
if (-not $bin) { throw 'PostgreSQL ist nicht installiert: winget install PostgreSQL.PostgreSQL.18' }

function Test-Bereit { & "$bin\pg_isready.exe" -q -h $Server -p $Port; $LASTEXITCODE -eq 0 }

if (-not (Test-Bereit)) {
    $dienst = "postgresql-x64-$($bin.Parent.Name)"
    $daten = "$($bin.Parent.FullName)\data"
    Write-Host "Postgres nimmt keine Verbindungen an. Der Dienst $dienst wird neu gestartet. Bitte bestätige die Nachfrage von Windows mit Ja."

    # Nach einem Absturz bleiben manchmal alte Prozesse hängen und blockieren den Neustart. Beendet werden nur die dieses Dienstes.
    $neustart = @"
`$alt = @()
if (Test-Path '$daten\postmaster.pid') {
    `$haupt = [int](Get-Content '$daten\postmaster.pid' -TotalCount 1)
    `$alt = @(Get-CimInstance Win32_Process -Filter "Name='postgres.exe'" | Where-Object { `$_.ProcessId -eq `$haupt -or `$_.ParentProcessId -eq `$haupt })
}
Stop-Service '$dienst' -Force -NoWait -ErrorAction SilentlyContinue
for (`$i = 0; `$i -lt 10 -and (Get-Service '$dienst').Status -ne 'Stopped'; `$i++) { Start-Sleep 1 }
`$alt | ForEach-Object { Stop-Process -Id `$_.ProcessId -Force -ErrorAction SilentlyContinue }
Start-Sleep 2
Start-Service '$dienst'
"@
    $befehl = [Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes($neustart))
    Start-Process powershell -Verb RunAs -Wait -WindowStyle Hidden -ArgumentList "-NoProfile -EncodedCommand $befehl"
    for ($i = 0; $i -lt 30 -and -not (Test-Bereit); $i++) { Start-Sleep -Seconds 1 }
    if (-not (Test-Bereit)) { throw "Postgres startet nicht. Der Grund steht im Protokoll unter $daten\log." }
}

$zeichen = [char[]]'abcdefghijkmnpqrstuvwxyzABCDEFGHJKLMNPQRSTUVWXYZ23456789'
$zufall = [byte[]]::new(24)
[Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($zufall)
$passwort = -join ($zufall | ForEach-Object { $zeichen[$_ % $zeichen.Length] })

$sql = New-TemporaryFile
@'
SELECT count(*) > 0 AS fremd FROM pg_database WHERE datname = :'datenbank' AND pg_get_userbyid(datdba) <> :'benutzer' \gset
\if :fremd
DO $$ BEGIN RAISE EXCEPTION 'Datenbankname ist schon vergeben'; END $$;
\endif
SELECT format('CREATE ROLE %I LOGIN', :'benutzer') WHERE NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = :'benutzer') \gexec
ALTER ROLE :"benutzer" PASSWORD :'passwort';
SELECT format('CREATE DATABASE %I OWNER %I ENCODING ''UTF8'' TEMPLATE template0', :'datenbank', :'benutzer') WHERE NOT EXISTS (SELECT 1 FROM pg_database WHERE datname = :'datenbank') \gexec
'@ | Set-Content $sql -Encoding ascii
Write-Host 'Bitte gib das Passwort des Postgres-Benutzers "postgres" ein. Du hast es bei der Installation von Postgres festgelegt.'
& "$bin\psql.exe" -h $Server -p $Port -U postgres -d postgres -q -v ON_ERROR_STOP=1 -v "benutzer=$Benutzer" -v "datenbank=$Datenbank" -v "passwort=$passwort" -f $sql
$ergebnis = $LASTEXITCODE
Remove-Item $sql
if ($ergebnis -ne 0) { throw "Die Datenbank konnte nicht angelegt werden, siehe Meldung darüber. Gehört '$Datenbank' schon zu einer anderen Anwendung, nimm mit -Datenbank einen anderen Namen." }

$json = if (Test-Path $Einstellungen) { [IO.File]::ReadAllText($Einstellungen) | ConvertFrom-Json } else { [pscustomobject]@{} }
if (-not $json.PSObject.Properties['ConnectionStrings']) { $json | Add-Member ConnectionStrings ([pscustomobject]@{}) }
$json.ConnectionStrings | Add-Member Postgres "Host=$Server;Port=$Port;Database=$Datenbank;Username=$Benutzer;Password=$passwort" -Force
[IO.File]::WriteAllText($Einstellungen, ($json | ConvertTo-Json -Depth 10))
Write-Host "Fertig. Die Datenbank $Datenbank ist angelegt, die Verbindung steht in appsettings.Local.json. Starte jetzt die Anwendung neu." -ForegroundColor Green
