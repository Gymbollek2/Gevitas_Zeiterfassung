// Komplette Azure-Umgebung: Web-App, Azure SQL und E-Mail-Versand.
// Alle Zugriffe laufen über eine Managed Identity, es gibt keine Datenbank- oder Mail-Passwörter.
//
//   az group create -n gevitas-zeiterfassung -l germanywestcentral
//   az deployment group create -g gevitas-zeiterfassung -f infra/main.bicep

@description('Namenspräfix der Ressourcen.')
param name string = 'gevitas-zeiterfassung'

param location string = resourceGroup().location

@description('''
Mit den kostenlosen Stufen von App Service und Azure SQL. Ist das Kontingent verbraucht, pausieren sie, statt Kosten zu verursachen.
Pausiert die Datenbank, arbeitet die Anwendung mit ihrer SQLite-Kopie weiter. Die Anwendung selbst schläft ohne Besucher ein: Der
erste Aufruf dauert dann etwas, und solange sie schläft, erinnert sie niemanden ans Ausstempeln.
Mit false kostet es laufend Geld (App Service B1 und Azure SQL Basic).
''')
param kostenlos bool = true

@description('Name der Datenbank.')
param datenbank string = 'gevitas'

@description('Nur für einen Umzug: Name der bisherigen Datenbank auf demselben Server. Ihre Daten übernimmt die Anwendung, solange die neue leer ist.')
param bisherigeDatenbank string = ''

@secure()
@description('Startpasswort des ersten Admins (Personalnummer "admin"). Muss beim ersten Anmelden geändert werden.')
param ersterAdminPasswort string

var suffix = uniqueString(resourceGroup().id)
var appName = '${name}-${suffix}'

resource identity 'Microsoft.ManagedIdentity/userAssignedIdentities@2023-01-31' = {
  name: '${name}-identity'
  location: location
}

module email 'email.bicep' = {
  name: 'email'
  params: {
    name: name
    principalId: identity.properties.principalId
  }
}

resource sql 'Microsoft.Sql/servers@2023-08-01' = {
  name: appName
  location: location
  properties: {
    minimalTlsVersion: '1.2'
    administrators: {
      administratorType: 'ActiveDirectory'
      principalType: 'Application'
      login: identity.name
      sid: identity.properties.principalId
      tenantId: subscription().tenantId
      azureADOnlyAuthentication: true
    }
  }

  resource firewall 'firewallRules' = {
    name: 'AllowAzureServices'
    properties: {
      startIpAddress: '0.0.0.0'
      endIpAddress: '0.0.0.0'
    }
  }

  resource database 'databases' = {
    name: datenbank
    location: location
    sku: kostenlos ? { name: 'GP_S_Gen5', tier: 'GeneralPurpose', family: 'Gen5', capacity: 2 } : { name: 'Basic' }
    properties: kostenlos ? {
      useFreeLimit: true
      freeLimitExhaustionBehavior: 'AutoPause'
      autoPauseDelay: 60
      minCapacity: json('0.5')
      maxSizeBytes: 34359738368
      requestedBackupStorageRedundancy: 'Local'
    } : {}
  }
}

var verbindung = 'Server=tcp:${sql.properties.fullyQualifiedDomainName},1433;Authentication=Active Directory Managed Identity;User Id=${identity.properties.clientId};Encrypt=True'

resource plan 'Microsoft.Web/serverfarms@2023-12-01' = {
  name: '${name}-plan'
  location: location
  kind: 'linux'
  sku: {
    name: kostenlos ? 'F1' : 'B1'
  }
  properties: {
    reserved: true
  }
}

resource app 'Microsoft.Web/sites@2023-12-01' = {
  name: appName
  location: location
  identity: {
    type: 'UserAssigned'
    userAssignedIdentities: {
      '${identity.id}': {}
    }
  }
  properties: {
    serverFarmId: plan.id
    httpsOnly: true
    siteConfig: {
      linuxFxVersion: 'DOTNETCORE|10.0'
      alwaysOn: !kostenlos
      ftpsState: 'Disabled'
      minTlsVersion: '1.2'
      healthCheckPath: kostenlos ? null : '/health'
    }
  }

  resource settings 'config' = {
    name: 'appsettings'
    properties: union({
      // Sonst hält die App hinter dem Azure-Proxy jede Anfrage für HTTP und leitet endlos um.
      ASPNETCORE_FORWARDEDHEADERS_ENABLED: 'true'
      // Welche Identity DefaultAzureCredential benutzen soll.
      AZURE_CLIENT_ID: identity.properties.clientId
      Database__Provider: 'SqlServer'
      ConnectionStrings__SqlServer: '${verbindung};Database=${sql::database.name}'
      // /home bleibt bei Neustarts erhalten, deshalb liegt dort die Kopie für den Notbetrieb.
      ConnectionStrings__Sqlite: 'Data Source=/home/data/zeiterfassung.db'
      ErsterAdmin__Passwort: ersterAdminPasswort
      Email__Versand: 'Azure'
      Email__AppUrl: 'https://${app.properties.defaultHostName}'
      Email__Azure__Endpoint: email.outputs.endpoint
      Email__Azure__Absender: email.outputs.absender
    }, empty(bisherigeDatenbank) ? {} : { ConnectionStrings__Bisherige: '${verbindung};Database=${bisherigeDatenbank};Connect Timeout=60' })
  }
}

output appName string = app.name
output url string = 'https://${app.properties.defaultHostName}'
output absender string = email.outputs.absender
