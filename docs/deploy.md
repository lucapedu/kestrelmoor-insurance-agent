# Deploy Kestrelmoor in your own tenant

This is the full set-up, in order, for a new Azure subscription and Microsoft 365 tenant. The lab was built in this order. Values in angle brackets (`<...>`) are yours; the table at the end lists every place where a lab value is written in the repo and must be replaced.

Prerequisites: .NET 10 SDK, Azure Functions Core Tools v4, Azure CLI, PowerShell 7, Power Platform CLI (`pac`), Node.js 22 (for the SharePoint web part). Run every command from the repo root unless a step says otherwise.

## 1. Entra app registrations (once, in the Entra admin center)

| App registration | Settings |
| --- | --- |
| **Kestrelmoor Quotes API** | Expose an API: Application ID URI `api://<api-client-id>`, delegated scope `Quotes.Read`. The app role `Quotes.Invoke` and v2 access tokens are added later by `infra/scripts/grant-agent-access.ps1`. |
| **Kestrelmoor Quotes Connector** | Used by the Copilot Studio custom connector to sign the user in. API permission: `Kestrelmoor Quotes API` / `Quotes.Read` (delegated, admin consent). A client secret, entered only in Power Platform. Redirect URI: copy it from the connector's Security tab after you import the solution (step 6). |
| **GitHub deploy app** (`gh-kestrelmoor-deploy`) | No secret. A federated credential for your repository and the `dev` environment, shaped like `infra/github-oidc-credential.json` (change the subject to your `repo:<owner>/<repo>:environment:dev`). Roles on the resource group: Contributor and Role Based Access Control Administrator (Bicep creates role assignments). |

## 2. GetQuote API: infrastructure and code

Create the resource group and deploy the infrastructure:

```powershell
az login --tenant <your-tenant>
az group create --name rg-kestrelmoor-dev --location uksouth
az deployment group create --resource-group rg-kestrelmoor-dev --template-file infra\main.bicep --parameters apiClientId=<api-client-id> --query properties.outputs
```

The outputs give `functionAppName` and `quoteUrl`. Before you deploy, set the SharePoint origin in `infra/main.bicep` (`cors.allowedOrigins`) to your tenant's `https://<tenant>.sharepoint.com`, or the web part's calls are blocked.

Publish the Function code. **In a new environment, publish it by hand the first time** (below): the pipeline's last job evaluates the Foundry agent, which only exists after step 5, so the first pipeline runs would fail there. Run the pipeline from step 5 on. **In this repo the pipeline does it** on every push to `main` (`.github/workflows/deploy.yml`: `dotnet publish`, then `Azure/functions-action` with `sku: flexconsumption`). It needs, in the GitHub repository settings:

| Kind | Name | Value |
| --- | --- | --- |
| Environment | `dev` | Must match the federated credential subject. |
| Secret | `AZURE_CLIENT_ID` | Client ID of the GitHub deploy app. |
| Secret | `AZURE_TENANT_ID`, `AZURE_SUBSCRIPTION_ID` | Your tenant and subscription. |
| Variable | `API_CLIENT_ID` | Client ID of the Kestrelmoor Quotes API app. |
| Variable | `ALLOWED_CALLER_OBJECT_IDS` | Empty at first. After step 5: the object ID of the Foundry project's managed identity. |
| Variable | `EVAL_SKIP_TAGS` | Optional. Eval case tags to skip. |

Also change `RESOURCE_GROUP` at the top of `deploy.yml` if you used another name.

To publish by hand instead (the Core Tools route; the lab always used the pipeline, so this one is not tested here):

```powershell
cd src\Kestrelmoor.Quotes
func azure functionapp publish <functionAppName>
```

Check: a call without a token must return `401`.

```powershell
(Invoke-WebRequest -Method Post -Uri https://<functionAppName>.azurewebsites.net/api/quote -ContentType 'application/json' -Body '{"product":"home","age":40,"postcode":"CB1 2AB"}' -SkipHttpErrorCheck).StatusCode
```

## 3. Foundry: first deploy and its connections

`infra/foundry.bicep` creates the Foundry account and project, the two model deployments, Azure AI Search and three project connections. On the first deploy, give it these parameters:

| Parameter | First deploy value | Why |
| --- | --- | --- |
| `developerPrincipalId` | `az ad signed-in-user show --query id --output tsv` | Lets you build the index and create agents from your PC. Required. |
| `agentIdentityPrincipalIds` | leave empty | The agent identities only exist after the first agent deploy (step 5). |
| `pipelinePrincipalId` | object ID of the GitHub deploy app's service principal | Foundry User for the eval gate. Empty = skip. |
| `quotesApiBaseUrl` | `https://<functionAppName>.azurewebsites.net/api` | Target of the `kestrelmoor-quotes` connection. |
| `quotesApiAudience` | `api://<api-client-id>` | Token audience for that connection. |
| `appInsightsName` | `appi-<functionAppName>` (created by `main.bicep`) | Target of the `kestrelmoor-tracing` connection. |

```powershell
$me = az ad signed-in-user show --query id --output tsv
az deployment group create --resource-group rg-kestrelmoor-dev --name foundry --template-file infra\foundry.bicep --parameters developerPrincipalId=$me quotesApiBaseUrl=https://<functionAppName>.azurewebsites.net/api quotesApiAudience=api://<api-client-id> appInsightsName=appi-<functionAppName> --query properties.outputs
```

The outputs give `foundryName`, `searchName` and `projectEndpoint`. Connections created:

| Connection | Created when | Auth |
| --- | --- | --- |
| `kestrelmoor-search` | always | Entra ID, no key |
| `kestrelmoor-quotes` | `quotesApiBaseUrl` and `quotesApiAudience` are both set | Project managed identity |
| `kestrelmoor-tracing` | `appInsightsName` is set | Project managed identity |

If you later grant a role by hand with the CLI and then redeploy the Bicep, the deploy fails with `RoleAssignmentExists`: delete the hand-made assignment first.

## 4. Search index

```powershell
dotnet run --project tools\Kestrelmoor.PolicyIndexer -- <searchName> <foundryName>
```

Builds `kestrelmoor-policies` from `data/policies/` (one chunk per policy section, with vectors). The citation links point at this GitHub repository (`urlBase` in `tools/Kestrelmoor.PolicyIndexer/Program.cs`): change it if you fork.

## 5. Foundry agent and access

```powershell
$env:FOUNDRY_PROJECT_ENDPOINT = "<projectEndpoint>"
dotnet run --project src\Kestrelmoor.FoundryAgent -- deploy
```

Without `FOUNDRY_PROJECT_ENDPOINT` the code uses the lab's endpoint (the default in `src/Kestrelmoor.FoundryAgent/AgentSettings.cs`). The pipeline's eval job uses that default too, so in a fork change the default or set the variable in `deploy.yml`.

The first deploy makes Foundry create the agent identities. Then, as an admin, in PowerShell 7:

```powershell
./infra/scripts/grant-agent-access.ps1 -ResourceGroup rg-kestrelmoor-dev -FoundryName <foundryName> -ProjectName kestrelmoor-twin -AgentName kestrelmoor-insurance-twin -QuotesApiAppId <api-client-id> -QuotesApiBaseUrl https://<functionAppName>.azurewebsites.net/api
```

It adds the `Quotes.Invoke` app role, assigns it to the project managed identity, sets v2 tokens on the API, and redeploys `foundry.bicep` with the agent identities' Search roles. Finally, put the project identity's object ID in the GitHub variable `ALLOWED_CALLER_OBJECT_IDS` and run the pipeline again:

```powershell
az ad sp list --display-name "<foundryName>/projects/kestrelmoor-twin" --query "[0].id" --output tsv
```

Check: `dotnet run --project src\Kestrelmoor.FoundryAgent -- ask "How much is home insurance for a 40-year-old in CB1 2AB?"` returns a price.

## 6. Copilot Studio agent

Import the solution as described in the README ("Run it yourself"). After the import: set the connector's security settings (your tenant ID instead of the `00000000-...` placeholder, the connector app's client ID and secret, resource `api://<api-client-id>`), set the connector host to your Function App, create the connection, and point the SharePoint knowledge source at your own policies library.

## 7. SharePoint web part

See [spfx/quote-webpart/README.md](../spfx/quote-webpart/README.md).

## Lab values to replace

Every place where the repo holds a lab-specific value:

| Value | Where in the repo |
| --- | --- |
| Function App host (`kmquotes-<suffix>.azurewebsites.net`) | `agent/getquote.openapi.yaml` (`host`); `agent/foundry/getquote.openapi.json` (`servers.url`); `agent/solution/.../Connectors/new_kestrelmoor-20quotes_openapidefinition.json` (`host`); `spfx/quote-webpart/src/webparts/kestrelmoorQuote/KestrelmoorQuoteWebPart.ts` (`apiUrl`) |
| Quotes API Application ID URI (`api://<api-client-id>`) | `KestrelmoorQuoteWebPart.ts` (`apiResource`); connector `..._connectionparameters.json` (`AzureActiveDirectoryResourceId`, `ResourceUri`); GitHub variable `API_CLIENT_ID`; `foundry.bicep` parameter `quotesApiAudience` |
| Connector app client ID | connector `..._connectionparameters.json` (`clientId`); the secret is set only after import |
| Tenant ID | connector `..._connectionparameters.json` (`TenantId`, a zero-GUID placeholder in the repo); GitHub secret `AZURE_TENANT_ID` |
| SharePoint origin (`https://<tenant>.sharepoint.com`) | `infra/main.bicep` (`cors.allowedOrigins`); the Copilot Studio knowledge source (`agent/solution/.../botcomponents/...SharedDocuments.../data`) |
| Foundry project endpoint | `src/Kestrelmoor.FoundryAgent/AgentSettings.cs` default, or `FOUNDRY_PROJECT_ENDPOINT` |
| Citation link base | `tools/Kestrelmoor.PolicyIndexer/Program.cs` (`urlBase`) |
| GitHub OIDC subject | `infra/github-oidc-credential.json` (`subject`) |
| Resource group | `.github/workflows/deploy.yml` (`RESOURCE_GROUP`) |
