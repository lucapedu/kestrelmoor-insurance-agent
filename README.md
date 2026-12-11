# Kestrelmoor insurance agent

[![Build, test and deploy](https://github.com/lucapedu/kestrelmoor-insurance-agent/actions/workflows/deploy.yml/badge.svg)](https://github.com/lucapedu/kestrelmoor-insurance-agent/actions/workflows/deploy.yml)

A Microsoft 365 Copilot agent for a fictional UK insurer, **Kestrelmoor Insurance**. Customers and staff ask it about cover, exclusions and claims. It answers from the policy documents in SharePoint, with citations, and it gets live prices from a secured C# API on Azure.

> Kestrelmoor is fictional. All policies and data in this repo are sample data made for this project.

## What it does

| Ask | What happens |
| --- | --- |
| "Is my bike covered if it's stolen outside the gym?" | Answers from the Home policy in SharePoint and cites it. |
| "My 9-year-old dog needs £3,000 surgery. How much will I pay?" | Works out the excess and co-payment from the Pet policy (£679.20). |
| "How much would home insurance cost for a 40-year-old in CB1 2AB?" | Calls the GetQuote API and returns £268.80 a year, £22.40 a month, £250 excess. |
| "Can I drive my car in the USA?" | Says no and points to the Motor policy, instead of inventing cover. |

## Architecture

See [docs/architecture.md](docs/architecture.md) for the full diagram and the reasons behind each choice.

```mermaid
flowchart LR
    user([User in Teams / Copilot])
    subgraph M365 [Microsoft 365 tenant]
        agent[Copilot Studio agent<br/>Luca Insurance Agent]
        sp[(SharePoint<br/>8 policy documents)]
        conn[Custom connector<br/>Kestrelmoor Quotes<br/>OAuth 2.0]
        entra{{Microsoft Entra ID<br/>scope Quotes.Read}}
    end
    subgraph Azure [Azure: rg-kestrelmoor-dev, UK South]
        auth[App Service Authentication<br/>rejects calls without a token]
        func[GetQuote<br/>C# .NET 10 Function<br/>Flex Consumption]
        ai[(Application Insights)]
    end
    user --> agent
    agent -- grounded answers --> sp
    agent -- quote tool --> conn
    conn -- signs in the user --> entra
    conn -- bearer token --> auth --> func
    func --> ai
```

## Repository layout

| Folder | Contents |
| --- | --- |
| `src/Kestrelmoor.Quotes/` | GetQuote Azure Function (C#, .NET 10, isolated worker) |
| `tests/Kestrelmoor.Quotes.Tests/` | xUnit tests for the pricing logic (12 tests) |
| `infra/main.bicep` | All Azure resources, including authentication |
| `.github/workflows/deploy.yml` | Build, test, deploy and smoke test on every push to `main` |
| `agent/solution/` | The agent as a Power Platform solution (unpacked source) |
| `agent/instructions.md` | The agent's instructions, readable without opening the solution |
| `agent/getquote.openapi.yaml` | OpenAPI definition used by the custom connector |
| `sample-policies/` | The 8 fictional Kestrelmoor policies used as the agent's knowledge |
| `spfx/quote-webpart/` | SharePoint web part (SPFx, React + Fluent UI) that calls GetQuote |

## The GetQuote API

`POST /api/quote`

```json
{ "product": "home", "age": 40, "postcode": "CB1 2AB" }
```

Returns:

```json
{
  "quoteId": "KM-HOM-cc445485d4ac4",
  "product": "Home",
  "annualPremium": 268.80,
  "monthlyPremium": 22.40,
  "excess": 250,
  "currency": "GBP",
  "validUntil": "2027-01-09",
  "notes": ["Includes Insurance Premium Tax at 12%."]
}
```

Products: `home`, `motor`, `travel`, `pet`, `landlord`, `renters`, `gadget`, `income-protection`.

Price = base premium × age factor × area factor, plus Insurance Premium Tax (12%, or 20% for travel, as in the UK). Invalid input returns `400` with every validation error, so the agent can ask for exactly what is missing.

## SharePoint web part (SPFx 1.24)

`spfx/quote-webpart` is a React + Fluent UI form that calls the same GetQuote API as the agent. It uses `AadHttpClient` to get an Entra token for `Quotes.Read` (approved once in SharePoint admin, API access), and the Function App allows only the SharePoint origin via CORS in Bicep.

## Security

- **No shared keys.** The API requires a Microsoft Entra ID token issued for the *Kestrelmoor Quotes API* app registration (scope `Quotes.Read`). App Service Authentication checks it before any code runs; a call without a token gets `401`.
- **User identity, not a service account.** The connector signs in as the user (OAuth 2.0, single sign-on in Teams), so every call is made on behalf of a real person.
- **No secrets in the repo.** Storage is reached through the Function App's managed identity (`allowSharedKeyAccess: false`). GitHub Actions signs in to Azure with OIDC federated credentials, so no Azure password is stored in GitHub. The connector's client secret lives only in Power Platform.
- **Least privilege.** The deployment identity has Contributor and Role Based Access Control Administrator on one resource group only.
- **No personal data in logs.** The API logs the product, quote ID and premium, never the age or postcode.
- **Secrets have a home.** A Key Vault (RBAC mode) is deployed with the app. The Function's managed identity can only read secrets, and every access is audited in Log Analytics.

## Quality

- 12 unit tests on the pricing logic, with the clock injected through `TimeProvider` so results never change from day to day.
- The pipeline runs every test before deploying, then checks that the live API refuses a call without a token.
- The agent passes 10 of 10 test questions, with citations. Tuning fixed three real problems: picking the wrong policy, asking for details it already had, and inventing a contact email address.

## Run it yourself

Prerequisites: .NET 10 SDK, Azure Functions Core Tools v4, Azure CLI, Power Platform CLI.

Run the API locally, from the repo root:

```powershell
cd C:\path\to\kestrelmoor-insurance-agent
dotnet test Kestrelmoor.slnx
cd src\Kestrelmoor.Quotes
func start
```

Then send the requests in `src/Kestrelmoor.Quotes/GetQuote.http`.

Deploy to your own subscription, from the repo root:

```powershell
az login
az group create --name rg-kestrelmoor-dev --location uksouth
az deployment group create --resource-group rg-kestrelmoor-dev --template-file infra\main.bicep --parameters apiClientId=<your API app client ID> --query properties.outputs
```

Import the agent into a Power Platform environment, from the repo root:

```powershell
cd agent\solution\KestrelmoorInsuranceAgent
dotnet build
pac solution import --path bin\Debug\KestrelmoorInsuranceAgent.zip
```

## Next iterations

- **Application Insights dashboard**: calls, latency, failures and a custom event per quote. Tracing is already covered in the Foundry version.
- **"Email me this quote" tool**: the agent sends the quote by email after the user confirms, using only the Mail.Send permission (least privilege).
- **Foundry version of the agent**: the same assistant in C# on Microsoft Foundry, for when requirements outgrow low-code.