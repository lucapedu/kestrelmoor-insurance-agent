<#
.SYNOPSIS
  Gives the Foundry agent identities least-privilege access, after the first agent deploy.

.DESCRIPTION
  Foundry creates the agent identities (Entra Agent ID) when the first agent version is
  deployed, so this cannot all live in foundry.bicep. Run it once per environment, as an
  admin, after `dotnet run --project src/Kestrelmoor.FoundryAgent -- deploy`.

  1. Adds the application role Quotes.Invoke to the "Kestrelmoor Quotes API" app (if missing)
     and makes the API issue v2 access tokens (Easy Auth validates the v2 issuer).
  2. Assigns Quotes.Invoke to the Foundry PROJECT managed identity: the GetQuote tool's
     connection uses authType ProjectManagedIdentity, so the token is issued to that identity.
  3. Redeploys infra/foundry.bicep with the agent identity IDs (Reader + Search Index Data
     Reader on Azure AI Search, read-only) and the GetQuote connection (kestrelmoor-quotes).

  Safe to re-run: every step checks before it changes anything.

.EXAMPLE
  ./infra/scripts/grant-agent-access.ps1 -ResourceGroup rg-kestrelmoor-dev -FoundryName kmfoundry-s2akdlt3 -ProjectName kestrelmoor-twin -AgentName kestrelmoor-insurance-twin -QuotesApiAppId <app id> -QuotesApiBaseUrl https://<function-app>.azurewebsites.net/api
#>
param(
    [Parameter(Mandatory)] [string] $ResourceGroup,
    [Parameter(Mandatory)] [string] $FoundryName,
    [Parameter(Mandatory)] [string] $ProjectName,
    [Parameter(Mandatory)] [string] $AgentName,
    [Parameter(Mandatory)] [string] $QuotesApiAppId,
    [Parameter(Mandatory)] [string] $QuotesApiBaseUrl,
    # Token audience for the GetQuote connection. Easy Auth accepts both forms. Managed identity
    # tokens are cached per audience for up to 24 h, so switching form forces a fresh token
    # (for example right after a new app role assignment).
    [string] $QuotesApiAudience = "api://$QuotesApiAppId",
    # GitHub Actions identity: gets Foundry User so the eval gate (F4) can run the agent.
    [string] $PipelineSpName = "gh-kestrelmoor-deploy",
    # Application Insights for agent traces (F5). Empty = the one in the resource group.
    [string] $AppInsightsName = ""
)
$ErrorActionPreference = "Stop"
$tmp = [System.IO.Path]::GetTempPath()

# --- Find the agent identities Foundry created ---------------------------------------
$projectAgentName = "$FoundryName-$ProjectName-AgentIdentity"
$agentAgentName   = "$FoundryName-$ProjectName-$AgentName-AgentIdentity"
$agentIds = @(az ad sp list --all --query "[?displayName=='$projectAgentName' || displayName=='$agentAgentName'].id" --output tsv)
if ($agentIds.Count -eq 0) { throw "No agent identities found. Deploy the agent first." }
Write-Host "Agent identities: $($agentIds.Count)"

# --- 1. App role Quotes.Invoke on the Quotes API ----------------------------------------
$roleId = az ad app show --id $QuotesApiAppId --query "appRoles[?value=='Quotes.Invoke'].id | [0]" --output tsv
if (-not $roleId) {
    $existing = az ad app show --id $QuotesApiAppId --query appRoles --output json
    $roleId = [guid]::NewGuid().ToString()
    $newRole = "{""allowedMemberTypes"":[""Application""],""description"":""Lets an agent or service request quotes."",""displayName"":""Invoke Quotes API"",""id"":""$roleId"",""isEnabled"":true,""value"":""Quotes.Invoke""}"
    $trimmed = $existing.Trim().TrimStart('[').TrimEnd(']').Trim()
    $json = if ($trimmed) { "[$trimmed,$newRole]" } else { "[$newRole]" }
    Set-Content -Path "$tmp/quotes-roles.json" -Value $json
    az ad app update --id $QuotesApiAppId --app-roles "@$tmp/quotes-roles.json"
    Write-Host "Added app role Quotes.Invoke"
}
# `az ad app update --set api.requestedAccessTokenVersion=2` doesn't work, so PATCH via Graph.
$appObjectId = az ad app show --id $QuotesApiAppId --query id --output tsv
Set-Content -Path "$tmp/tokenversion.json" -Value '{"api":{"requestedAccessTokenVersion":2}}'
az rest --method PATCH --uri "https://graph.microsoft.com/v1.0/applications/$appObjectId" --body "@$tmp/tokenversion.json" --headers "Content-Type=application/json"

# --- 2. Assign Quotes.Invoke to the project identity (the GetQuote connection's caller) ---
$apiSpId = az ad sp show --id $QuotesApiAppId --query id --output tsv
$projectMi = az ad sp list --all --query "[?displayName=='$FoundryName/projects/$ProjectName'].id | [0]" --output tsv
foreach ($p in @($projectMi)) {
    $has = az rest --method GET --uri "https://graph.microsoft.com/v1.0/servicePrincipals/$p/appRoleAssignments" --query "value[?appRoleId=='$roleId'] | length(@)" --output tsv
    if ($has -eq "0") {
        Set-Content -Path "$tmp/assign.json" -Value "{""principalId"":""$p"",""resourceId"":""$apiSpId"",""appRoleId"":""$roleId""}"
        az rest --method POST --uri "https://graph.microsoft.com/v1.0/servicePrincipals/$p/appRoleAssignments" --body "@$tmp/assign.json" --headers "Content-Type=application/json" --output none
        Write-Host "Assigned Quotes.Invoke to $p"
    }
}

# --- 3. Search roles for the agent identities (Bicep) ---------------------------------------
$devId = az ad signed-in-user show --query id --output tsv
if (-not $AppInsightsName) {
    $AppInsightsName = az resource list --resource-group $ResourceGroup --resource-type Microsoft.Insights/components --query "[0].name" --output tsv
}
$pipelineId = az ad sp list --display-name $PipelineSpName --query "[0].id" --output tsv
az deployment group create --resource-group $ResourceGroup --name foundry --template-file "infra/foundry.bicep" `
    --parameters developerPrincipalId=$devId "agentIdentityPrincipalIds=$($agentIds -join ',')" `
    quotesApiBaseUrl=$QuotesApiBaseUrl "quotesApiAudience=$QuotesApiAudience" "pipelinePrincipalId=$pipelineId" "appInsightsName=$AppInsightsName" `
    --query properties.provisioningState --output tsv
