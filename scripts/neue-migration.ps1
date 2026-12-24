<#
.SYNOPSIS
Nach einer Änderung an den Modellen: erzeugt die Migrationen für Postgres, Azure SQL und die SQLite-Kopie. Die Anwendung darf dabei nicht laufen.
.EXAMPLE
./scripts/neue-migration.ps1 TelefonnummerErgaenzt
#>
param([Parameter(Mandatory)][string]$Name)
$ErrorActionPreference = 'Stop'
Push-Location "$PSScriptRoot\..\GevitasZeiterfassung\GevitasZeiterfassung"
try {
    dotnet tool restore | Out-Null
    dotnet restore --verbosity quiet
    foreach ($ziel in @('PostgresDbContext', 'Migrations/Postgres'), @('SqlServerDbContext', 'Migrations/SqlServer'), @('ApplicationDbContext', 'Migrations')) {
        dotnet ef migrations add $Name --context $ziel[0] --output-dir $ziel[1]
        if ($LASTEXITCODE -ne 0) { throw "Die Migration für $($ziel[0]) ist fehlgeschlagen." }
    }
}
finally { Pop-Location }
