// Komplette Azure-Umgebung: Web-App, Azure SQL und E-Mail-Versand.
// Alle Zugriffe laufen über eine Managed Identity, es gibt keine Datenbank- oder Mail-Passwörter.
//
//   az group create -n gevitas-zeiterfassung -l germanywestcentral
//   az deployment group create -g gevitas-zeiterfassung -f infra/main.bicep

@description('Namenspräfix der Ressourcen.')
param name string = 'gevitas-zeiterfassung'

param location string = resourceGroup().location

@description('B1 ist die kleinste Stufe mit "Always On". Ohne läuft die Erinnerung ans Ausstempeln nicht zuverlässig.')
param appServiceSku string = 'B1'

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

resource sql 'Microsoft.Sql/servers@2021-11-01' = {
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
    name: 'zeiterfassung'
    location: location
    sku: {
      name: 'Basic'
    }
  }
}

resource plan 'Microsoft.Web/serverfarms@2023-12-01' = {
  name: '${name}-plan'
  location: location
  kind: 'linux'
  sku: {
    name: appServiceSku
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
      alwaysOn: true
      ftpsState: 'Disabled'
      minTlsVersion: '1.2'
      healthCheckPath: '/health'
    }
  }

  resource settings 'config' = {
    name: 'appsettings'
    properties: {
      // Sonst hält die App hinter dem Azure-Proxy jede Anfrage für HTTP und leitet endlos um.
      ASPNETCORE_FORWARDEDHEADERS_ENABLED: 'true'
      // Welche Identity DefaultAzureCredential benutzen soll.
      AZURE_CLIENT_ID: identity.properties.clientId
      Database__Provider: 'SqlServer'
      ConnectionStrings__DefaultConnection: 'Server=tcp:${sql.properties.fullyQualifiedDomainName},1433;Database=${sql::database.name};Authentication=Active Directory Managed Identity;User Id=${identity.properties.clientId};Encrypt=True'
      ErsterAdmin__Passwort: ersterAdminPasswort
      Email__Versand: 'Azure'
      Email__AppUrl: 'https://${app.properties.defaultHostName}'
      Email__Azure__Endpoint: email.outputs.endpoint
      Email__Azure__Absender: email.outputs.absender
    }
  }
}

output appName string = app.name
output url string = 'https://${app.properties.defaultHostName}'
output absender string = email.outputs.absender
