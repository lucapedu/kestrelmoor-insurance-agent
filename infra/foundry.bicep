// Kestrelmoor Foundry twin: Foundry resource + project, model deployments,
// Azure AI Search (Basic, semantic ranker), managed identities and RBAC.
// No keys anywhere: local auth is disabled on Foundry and Search.

@description('Region for Foundry and Search.')
param location string = resourceGroup().location

@description('Short name used in resource names.')
param baseName string = 'kmfoundry'

@description('Object ID of the developer account (you), so you can build the index and create agents from your PC.')
param developerPrincipalId string

@description('Object IDs of the agent identities (Entra Agent ID) that Foundry creates on the first agent deploy: the project-level one and one per agent. Agents call tools as these identities, not as the project managed identity. Comma-separated. Leave empty on the very first deploy.')
param agentIdentityPrincipalIds string = ''

@description('Object ID of the GitHub Actions service principal (gh-kestrelmoor-deploy). It runs the agent eval gate (F4), so it needs Foundry User on the account. Empty = skip.')
param pipelinePrincipalId string = ''

@description('Name of the Application Insights resource (in this resource group) that receives agent traces. Empty = no tracing connection.')
param appInsightsName string = ''

@description('Base URL of the GetQuote API (the Function App), e.g. https://<app>.azurewebsites.net/api. Empty = no quotes connection.')
param quotesApiBaseUrl string = ''

@description('Application ID URI of the "Kestrelmoor Quotes API" app registration, e.g. api://<client-id>. Token audience for the GetQuote tool.')
param quotesApiAudience string = ''

// Standard = processed in the deployment's region (UK South), the stricter residency option.
// gpt-5.4-mini needs a quota raise on this subscription; swap these params when it is granted.
param chatModelName string = 'gpt-4.1-mini'
param chatModelVersion string = '2025-04-14'
param chatSku string = 'Standard'
param chatCapacity int = 50

param embeddingModelName string = 'text-embedding-3-large'
param embeddingModelVersion string = '1'
param embeddingSku string = 'Standard'
param embeddingCapacity int = 50

var suffix = uniqueString(resourceGroup().id)
var agentIds = empty(agentIdentityPrincipalIds) ? [] : split(agentIdentityPrincipalIds, ',')
var foundryName = '${baseName}-${take(suffix, 8)}'
var searchName = 'srch-${baseName}-${take(suffix, 8)}'
var tags = { project: 'kestrelmoor-insurance-agent', environment: 'dev', component: 'foundry-twin' }

// ---- Foundry resource and project --------------------------------------

resource foundry 'Microsoft.CognitiveServices/accounts@2025-06-01' = {
  name: foundryName
  location: location
  tags: tags
  kind: 'AIServices'
  sku: { name: 'S0' }
  identity: { type: 'SystemAssigned' }
  properties: {
    allowProjectManagement: true
    customSubDomainName: foundryName
    disableLocalAuth: true
    publicNetworkAccess: 'Enabled'
  }
}

resource project 'Microsoft.CognitiveServices/accounts/projects@2025-06-01' = {
  parent: foundry
  name: 'kestrelmoor-twin'
  location: location
  identity: { type: 'SystemAssigned' }
  properties: {
    displayName: 'Kestrelmoor Foundry twin'
    description: 'Pro-code twin of the Kestrelmoor insurance agent'
  }
}

// ---- Guardrails (F5) ------------------------------------------------------
// Our own content filter instead of the default one, so the safety settings are reviewed in code.
// Prompt shields: "Jailbreak" catches direct attacks in the user's message (on by default);
// "Indirect Attack" catches instructions hidden in documents and tool results (off by default),
// which matters here because the agent reads policy documents and GetQuote output.
var promptFilters = [for f in [ 'Hate', 'Sexual', 'Violence', 'Selfharm' ]: {
  name: f
  severityThreshold: 'Medium'
  blocking: true
  enabled: true
  source: 'Prompt'
}]
var completionFilters = [for f in [ 'Hate', 'Sexual', 'Violence', 'Selfharm' ]: {
  name: f
  severityThreshold: 'Medium'
  blocking: true
  enabled: true
  source: 'Completion'
}]

resource guardrails 'Microsoft.CognitiveServices/accounts/raiPolicies@2025-06-01' = {
  parent: foundry
  name: 'kestrelmoor-guardrails'
  properties: {
    basePolicyName: 'Microsoft.DefaultV2'
    mode: 'Blocking'
    contentFilters: concat(promptFilters, completionFilters, [
      { name: 'Jailbreak', blocking: true, enabled: true, source: 'Prompt' }
      { name: 'Indirect Attack', blocking: true, enabled: true, source: 'Prompt' }
      { name: 'Protected Material Text', blocking: true, enabled: true, source: 'Completion' }
      { name: 'Protected Material Code', blocking: false, enabled: true, source: 'Completion' }
    ])
  }
  // The account accepts one write at a time: wait for the project first.
  dependsOn: [ project ]
}

resource chatDeployment 'Microsoft.CognitiveServices/accounts/deployments@2025-06-01' = {
  parent: foundry
  name: chatModelName
  sku: { name: chatSku, capacity: chatCapacity }
  properties: {
    model: { format: 'OpenAI', name: chatModelName, version: chatModelVersion }
    raiPolicyName: guardrails.name
  }
}

// Deployments on one account must be created one after another.
resource embeddingDeployment 'Microsoft.CognitiveServices/accounts/deployments@2025-06-01' = {
  parent: foundry
  name: embeddingModelName
  sku: { name: embeddingSku, capacity: embeddingCapacity }
  properties: {
    model: { format: 'OpenAI', name: embeddingModelName, version: embeddingModelVersion }
  }
  dependsOn: [ chatDeployment ]
}

// ---- Azure AI Search ----------------------------------------------------

resource search 'Microsoft.Search/searchServices@2023-11-01' = {
  name: searchName
  location: location
  tags: tags
  sku: { name: 'basic' }
  identity: { type: 'SystemAssigned' }
  properties: {
    replicaCount: 1
    partitionCount: 1
    semanticSearch: 'free'
    disableLocalAuth: true
    publicNetworkAccess: 'enabled'
  }
}

// Project connection to Search (Entra auth, no key).
resource searchConnection 'Microsoft.CognitiveServices/accounts/projects/connections@2025-06-01' = {
  parent: project
  name: 'kestrelmoor-search'
  properties: {
    category: 'CognitiveSearch'
    target: 'https://${search.name}.search.windows.net'
    authType: 'AAD'
    isSharedToAll: true
    metadata: {
      ApiType: 'Azure'
      ResourceId: search.id
      location: search.location
    }
  }
  // Last write on the account: after both model deployments.
  dependsOn: [ embeddingDeployment ]
}

// Project connection for the GetQuote OpenAPI tool. In new Foundry, a managed-identity
// OpenAPI tool MUST go through a connection that holds the target and the token audience;
// putting the audience on the tool itself fails with "remote tool call failed".
// The token is issued to the PROJECT managed identity (authType ProjectManagedIdentity).
resource quotesConnection 'Microsoft.CognitiveServices/accounts/projects/connections@2025-06-01' = if (!empty(quotesApiBaseUrl) && !empty(quotesApiAudience)) {
  parent: project
  name: 'kestrelmoor-quotes'
  properties: {
    category: 'OpenAPI'
    group: 'GenericProtocol'
    // Valid service value (what the portal creates), not yet in the Bicep type definitions.
    #disable-next-line BCP036
    authType: 'ProjectManagedIdentity'
    target: quotesApiBaseUrl
    audience: quotesApiAudience
    isSharedToAll: false
    metadata: {
      type: 'openapi'
    }
  }
  dependsOn: [ searchConnection ]
}

// ---- Tracing (F5) --------------------------------------------------------
// Agent runs (model calls, tool calls, timings) go to the same Application Insights as the
// GetQuote Function, so one place shows both sides. Same shape as the portal creates; the
// project identity writes the telemetry, so no instrumentation key is used for auth.
resource appInsights 'Microsoft.Insights/components@2020-02-02' existing = if (!empty(appInsightsName)) {
  name: empty(appInsightsName) ? 'none' : appInsightsName
}

resource tracingConnection 'Microsoft.CognitiveServices/accounts/projects/connections@2025-06-01' = if (!empty(appInsightsName)) {
  parent: project
  name: 'kestrelmoor-tracing'
  properties: {
    category: 'AppInsights'
    // Valid service value (what the portal creates), not yet in the Bicep type definitions.
    #disable-next-line BCP036
    authType: 'ProjectManagedIdentity'
    target: appInsights.id
    isSharedToAll: false
    metadata: {
      ApiType: 'Azure'
      ResourceId: appInsights.id
      ApplicationInsightsConnectionString: appInsights!.properties.ConnectionString
    }
  }
  dependsOn: [ quotesConnection ]
}

// The project identity publishes the traces (Entra auth to Application Insights).
resource projectPublishesTraces 'Microsoft.Authorization/roleAssignments@2022-04-01' = if (!empty(appInsightsName)) {
  name: guid(appInsights.id, project.id, roles.monitoringMetricsPublisher)
  scope: appInsights
  properties: {
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', roles.monitoringMetricsPublisher)
    principalId: project.identity.principalId
    principalType: 'ServicePrincipal'
  }
}

// ---- Role assignments (least privilege) ----------------------------------

var roles = {
  reader: 'acdd72a7-3385-48ef-bd42-f606fba81ae7'
  searchIndexDataReader: '1407120a-92aa-4202-b7e9-c0e197c71c8f'
  searchIndexDataContributor: '8ebe5a00-799e-43f5-93ac-243d3dce84a7'
  searchServiceContributor: '7ca78c08-252a-4471-8644-bb5ff32d4ba0'
  cognitiveServicesOpenAIUser: '5e0bd9bd-7b93-4f28-af87-19fc36ad61bd'
  azureAIUser: '53ca6127-db72-4b80-b1b0-d745d6d5456d'
  monitoringMetricsPublisher: '3913510d-42f4-4e42-8a64-420c390055eb'
}

// The project (agent runtime) can read the index, nothing more.
resource projectReadsSearch 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(search.id, project.id, roles.searchIndexDataReader)
  scope: search
  properties: {
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', roles.searchIndexDataReader)
    principalId: project.identity.principalId
    principalType: 'ServicePrincipal'
  }
}

// Search can call the embedding model (to vectorise queries and documents).
resource searchUsesEmbeddings 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(foundry.id, search.id, roles.cognitiveServicesOpenAIUser)
  scope: foundry
  properties: {
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', roles.cognitiveServicesOpenAIUser)
    principalId: search.identity.principalId
    principalType: 'ServicePrincipal'
  }
}

// The project's own identity needs "Foundry User" (formerly Azure AI User) on the project
// for project-side features such as memory stores and evaluations, which call the models
// as the project. The portal shows "Setup incomplete" without it.
resource projectFoundryUser 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(project.id, 'project-mi', roles.azureAIUser)
  scope: project
  properties: {
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', roles.azureAIUser)
    principalId: project.identity.principalId
    principalType: 'ServicePrincipal'
  }
}

// The agents' own identities (Entra Agent ID) call the Azure AI Search tool at run time.
// The tool needs TWO read-only roles: "Reader" to read the index definition (fields),
// and "Search Index Data Reader" to query documents. Neither can change anything.
// Lesson learned: with only Index Data Reader the tool fails with "remote tool call failed".
resource agentReadsSearch 'Microsoft.Authorization/roleAssignments@2022-04-01' = [for agentId in agentIds: {
  name: guid(search.id, agentId, roles.searchIndexDataReader)
  scope: search
  properties: {
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', roles.searchIndexDataReader)
    principalId: agentId
    principalType: 'ServicePrincipal'
  }
}]

resource agentReadsSearchSchema 'Microsoft.Authorization/roleAssignments@2022-04-01' = [for agentId in agentIds: {
  name: guid(search.id, agentId, roles.reader)
  scope: search
  properties: {
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', roles.reader)
    principalId: agentId
    principalType: 'ServicePrincipal'
  }
}]

// Same schema-read role for the project identity (it already has Index Data Reader above).
resource projectReadsSearchSchema 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(search.id, project.id, roles.reader)
  scope: search
  properties: {
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', roles.reader)
    principalId: project.identity.principalId
    principalType: 'ServicePrincipal'
  }
}

// You (developer): build agents in Foundry, build the index in Search.
resource devFoundryUser 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(foundry.id, developerPrincipalId, roles.azureAIUser)
  scope: foundry
  properties: {
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', roles.azureAIUser)
    principalId: developerPrincipalId
    principalType: 'User'
  }
}

// F4 eval gate: the pipeline deploys an agent version and calls the agent and the judge model.
resource pipelineFoundryUser 'Microsoft.Authorization/roleAssignments@2022-04-01' = if (!empty(pipelinePrincipalId)) {
  name: guid(foundry.id, pipelinePrincipalId, roles.azureAIUser)
  scope: foundry
  properties: {
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', roles.azureAIUser)
    principalId: pipelinePrincipalId
    principalType: 'ServicePrincipal'
  }
}

resource devSearchContributor 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(search.id, developerPrincipalId, roles.searchServiceContributor)
  scope: search
  properties: {
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', roles.searchServiceContributor)
    principalId: developerPrincipalId
    principalType: 'User'
  }
}

resource devSearchData 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(search.id, developerPrincipalId, roles.searchIndexDataContributor)
  scope: search
  properties: {
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', roles.searchIndexDataContributor)
    principalId: developerPrincipalId
    principalType: 'User'
  }
}

// ---- Outputs -------------------------------------------------------------

output foundryName string = foundry.name
output projectEndpoint string = 'https://${foundry.name}.services.ai.azure.com/api/projects/${project.name}'
output searchName string = search.name
output searchEndpoint string = 'https://${search.name}.search.windows.net'
output chatDeploymentName string = chatDeployment.name
output embeddingDeploymentName string = embeddingDeployment.name
