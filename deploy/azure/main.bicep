targetScope = 'resourceGroup'

param location string = resourceGroup().location

@description('Pullable Linux image for the host target, pinned by digest.')
@minLength(1)
param hostImage string

@description('Pullable Linux image for the cli target, pinned by digest.')
@minLength(1)
param cliImage string

@description('Enable only once current.json points to a verified catalogue.')
param serve bool = false

@description('External HTTPS issuer, exactly as it appears in tokens.')
@minLength(9)
param issuer string

@description('REST access token audience. MCP tokens target the public /mcp URL.')
@minLength(1)
param audience string

@minLength(1)
param readScope string = 'reference.read'

@description('Reviewed source for manual staging. The job definition never grants approval.')
@minLength(1)
param sourceId string

@minValue(1)
param requestsPerMinute int = 600

var suffix = uniqueString(resourceGroup().id)
var appName = 'reference-${suffix}'
var origin = 'https://${appName}.${environment.properties.defaultDomain}'
var containerUrl = '${storage.properties.primaryEndpoints.blob}${container.name}'

resource environment 'Microsoft.App/managedEnvironments@2025-07-01' = {
  name: 'env-${suffix}'
  location: location
  properties: {
    appLogsConfiguration: {
      destination: 'azure-monitor'
    }
  }
}

resource workspace 'Microsoft.OperationalInsights/workspaces@2023-09-01' = {
  name: 'logs-${suffix}'
  location: location
  properties: {
    sku: { name: 'PerGB2018' }
    retentionInDays: 30
  }
}

resource diagnostics 'Microsoft.Insights/diagnosticSettings@2021-05-01-preview' = {
  scope: environment
  name: 'reference-data'
  properties: {
    workspaceId: workspace.id
    logs: [
      {
        categoryGroup: 'allLogs'
        enabled: true
      }
    ]
  }
}

resource storage 'Microsoft.Storage/storageAccounts@2025-01-01' = {
  name: 'refdata${suffix}'
  location: location
  sku: { name: 'Standard_LRS' }
  kind: 'StorageV2'
  properties: {
    supportsHttpsTrafficOnly: true
    minimumTlsVersion: 'TLS1_2'
    allowBlobPublicAccess: false
    allowSharedKeyAccess: false
  }
}

resource blobs 'Microsoft.Storage/storageAccounts/blobServices@2025-01-01' = {
  name: 'default'
  parent: storage
  properties: {
    isVersioningEnabled: true
    deleteRetentionPolicy: { enabled: true, days: 30 }
    containerDeleteRetentionPolicy: { enabled: true, days: 30 }
  }
}

resource container 'Microsoft.Storage/storageAccounts/blobServices/containers@2025-01-01' = {
  name: 'catalogue'
  parent: blobs
  properties: {
    publicAccess: 'None'
  }
}

resource reader 'Microsoft.ManagedIdentity/userAssignedIdentities@2023-01-31' = {
  name: 'reader-${suffix}'
  location: location
}

resource writer 'Microsoft.ManagedIdentity/userAssignedIdentities@2023-01-31' = {
  name: 'writer-${suffix}'
  location: location
}

// Storage Blob Data Reader and Contributor, scoped to this one container.
var readRole = subscriptionResourceId('Microsoft.Authorization/roleDefinitions', '2a2b9908-6ea1-4ae2-8e65-a410df84e7d1')
var writeRole = subscriptionResourceId('Microsoft.Authorization/roleDefinitions', 'ba92f5b4-2d11-453d-a403-e96b0029c9fe')

resource grantReader 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  scope: container
  name: guid(container.id, reader.id, readRole)
  properties: {
    roleDefinitionId: readRole
    principalType: 'ServicePrincipal'
    principalId: reader.properties.principalId
  }
}

resource grantWriter 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  scope: container
  name: guid(container.id, writer.id, writeRole)
  properties: {
    roleDefinitionId: writeRole
    principalType: 'ServicePrincipal'
    principalId: writer.properties.principalId
  }
}

resource job 'Microsoft.App/jobs@2025-07-01' = {
  name: 'ingest-${suffix}'
  location: location
  dependsOn: [
    grantWriter
    diagnostics
  ]
  identity: {
    type: 'UserAssigned'
    userAssignedIdentities: {
      '${writer.id}': {}
    }
  }
  properties: {
    environmentId: environment.id
    configuration: {
      triggerType: 'Manual'
      replicaTimeout: 3600
      replicaRetryLimit: 0
      manualTriggerConfig: {
        parallelism: 1
        replicaCompletionCount: 1
      }
    }
    template: {
      containers: [
        {
          name: 'operator'
          image: cliImage
          command: [
            '/bin/sh'
            '/app/operator.sh'
          ]
          env: [
            { name: 'BlobIdentityClientId', value: writer.properties.clientId }
            { name: 'BlobContainer', value: containerUrl }
            { name: 'SOURCE_ID', value: sourceId }
          ]
          resources: {
            cpu: 2
            memory: '4Gi'
          }
        }
      ]
    }
  }
}

resource app 'Microsoft.App/containerApps@2025-07-01' = if (serve) {
  name: appName
  location: location
  dependsOn: [
    grantReader
    diagnostics
  ]
  identity: {
    type: 'UserAssigned'
    userAssignedIdentities: {
      '${reader.id}': {}
    }
  }
  properties: {
    environmentId: environment.id
    configuration: {
      activeRevisionsMode: 'Single'
      ingress: {
        external: true
        allowInsecure: false
        targetPort: 8080
        transport: 'auto'
      }
    }
    template: {
      scale: {
        minReplicas: 1
        maxReplicas: 1
      }
      containers: [
        {
          name: 'host'
          image: hostImage
          args: [
            '--root'
            '/tmp/catalogue'
            '--urls'
            'http://0.0.0.0:8080'
          ]
          env: [
            { name: 'Hosted', value: 'true' }
            { name: 'TrustEdge', value: 'true' }
            { name: 'PublicOrigin', value: origin }
            { name: 'Issuer', value: issuer }
            { name: 'Audience', value: audience }
            { name: 'ReadScope', value: readScope }
            { name: 'RequestsPerMinute', value: string(requestsPerMinute) }
            { name: 'BlobIdentityClientId', value: reader.properties.clientId }
            { name: 'BlobContainer', value: containerUrl }
          ]
          probes: [
            {
              type: 'Liveness'
              httpGet: { path: '/health', port: 8080 }
              initialDelaySeconds: 10
              periodSeconds: 30
            }
            {
              type: 'Readiness'
              httpGet: { path: '/ready', port: 8080 }
              periodSeconds: 10
              failureThreshold: 20
            }
          ]
          resources: {
            cpu: 1
            memory: '2Gi'
          }
        }
      ]
    }
  }
}

output blobContainer string = containerUrl
output manualJob string = job.name
output publicOrigin string = origin
