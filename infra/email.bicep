// E-Mail-Versand über Azure Communication Services. Lässt sich auch einzeln bereitstellen (siehe docs/azure.md).

param name string = 'gevitas-zeiterfassung'

@description('Object-ID, die Mails verschicken darf (Managed Identity der App).')
param principalId string

param principalType string = 'ServicePrincipal'

var uniqueName = '${name}-${uniqueString(resourceGroup().id)}'

// "Communication and Email Service Owner"
var emailRoleId = '09976791-48a7-449e-bb21-39d1a415f350'

resource emailService 'Microsoft.Communication/emailServices@2023-04-01' = {
  name: '${uniqueName}-mail'
  location: 'global'
  properties: {
    dataLocation: 'Germany'
  }

  // Kostenlose Domain von Azure (….azurecomm.net), braucht keine DNS-Einträge.
  resource domain 'domains' = {
    name: 'AzureManagedDomain'
    location: 'global'
    properties: {
      domainManagement: 'AzureManaged'
    }

    resource absender 'senderUsernames' = {
      name: 'gevitas_zeiterfassung'
      properties: {
        username: 'Gevitas_Zeiterfassung'
        displayName: 'Gevitas_Zeiterfassung'
      }
    }
  }
}

resource communication 'Microsoft.Communication/communicationServices@2023-04-01' = {
  name: uniqueName
  location: 'global'
  properties: {
    dataLocation: 'Germany'
    linkedDomains: [
      emailService::domain.id
    ]
  }
}

resource sendPermission 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(communication.id, principalId, emailRoleId)
  scope: communication
  properties: {
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', emailRoleId)
    principalId: principalId
    principalType: principalType
  }
}

output endpoint string = 'https://${communication.properties.hostName}'
output absender string = '${emailService::domain::absender.properties.username}@${emailService::domain.properties.fromSenderDomain}'
