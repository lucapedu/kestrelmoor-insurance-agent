# Kestrelmoor insurance agent

[![Build, test and deploy](https://github.com/lucapedu/kestrelmoor-insurance-agent/actions/workflows/deploy.yml/badge.svg)](https://github.com/lucapedu/kestrelmoor-insurance-agent/actions/workflows/deploy.yml)

A Microsoft 365 Copilot agent for a fictional UK insurer, **Kestrelmoor Insurance**. Customers and staff ask it about cover, exclusions and claims. It answers from the policy documents, with citations, and it gets live prices from a secured C# API on Azure.

It is built **twice, on one API**: a low-code agent in **Copilot Studio** (in Teams and Microsoft 365 Copilot) and a pro-code twin in **C# on Microsoft Foundry**. Both answer the same 20 evaluation questions and call the same GetQuote Function.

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
        agent[Copilot Studio agent<br/>Kestrelmoor Insurance Agent]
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

## Two builds, one API

| | Copilot Studio agent | Foundry twin (C#) |
| --- | --- | --- |
| Where users meet it | Teams and Microsoft 365 Copilot | Any app, through the Responses API (CLI in `src/Kestrelmoor.FoundryAgent`) |
| Defined in | Power Platform solution (`agent/solution/`) | C# with `Azure.AI.Projects` (`AgentFactory.cs`), instructions in `agent/foundry/` |
| Knowledge | SharePoint site, 8 policy documents | Azure AI Search index: 46 policy sections, hybrid + semantic ranking, built by `tools/Kestrelmoor.PolicyIndexer` |
| GetQuote auth | Custom connector, OAuth 2.0 **as the user** (scope `Quotes.Read`) | Project connection, **as the Foundry project's managed identity** (app role `Quotes.Invoke`) |
| GetQuote route | `POST /api/quote` (validation errors as `400`) | `POST /api/agent/quote` (validation errors as data, so the model can explain them) |
| Safety | Copilot Studio content moderation | Named content filter `kestrelmoor-guardrails` in Bicep: jailbreak + indirect attack shields |
| Observability | Copilot Studio analytics | Foundry tracing to the same Application Insights as the Function |
| Evaluation | Copilot Studio Evaluate tab: 20/20 (Compare meaning, 11 Dec) | `tools/Kestrelmoor.AgentEval` in GitHub Actions, gate 90%: 20/20 on 12 Dec; 18/20 on 13 Dec after stricter scoring found two real misses, then 20/20 after the fixes (see [eval/evaluation.md](eval/evaluation.md)) |
| Infrastructure | `infra/main.bicep` (Function, Key Vault) | `infra/foundry.bicep` (Foundry, model deployments, AI Search, connections, roles) |
| Best when | Fast delivery inside Microsoft 365, makers can own it | Custom orchestration, CI quality gates, full control of tools and identity |

**Why both?** Most clients start low-code and some outgrow it. Building both against one API and one eval set shows where each fits, and that the switch doesn't mean starting again. The API, the policies and the questions stay the same.

### The Foundry twin

```mermaid
flowchart LR
    cli([Client app / CLI])
    subgraph Foundry [Microsoft Foundry project: kestrelmoor-twin]
        agent[Agent: kestrelmoor-insurance-twin<br/>gpt-4.1-mini, Standard, UK South<br/>guardrails: kestrelmoor-guardrails]
        search[(Azure AI Search<br/>kestrelmoor-policies<br/>hybrid + semantic)]
        conn[Connection: kestrelmoor-quotes<br/>project managed identity]
    end
    subgraph Azure [Azure: rg-kestrelmoor-dev]
        auth[Easy Auth]
        func[GetQuote Function<br/>role or scope check]
        ai[(Application Insights)]
    end
    cli -- Responses API --> agent
    agent -- search --> search
    agent -- quote --> conn
    conn --> auth --> func
    agent --> ai
    func --> ai
```

```powershell
az login
dotnet run --project src\Kestrelmoor.FoundryAgent -- deploy        # new agent version from agent/foundry/
dotnet run --project src\Kestrelmoor.FoundryAgent -- ask "My 9-year-old dog needs surgery costing 3000 pounds. How much will I pay?"
dotnet run --project tools\Kestrelmoor.AgentEval                    # the 20-question eval, report in eval/foundry/results/
```

Set-up order in a new environment: deploy `infra/foundry.bicep`, run `tools/Kestrelmoor.PolicyIndexer`, deploy the agent once (Foundry then creates the agent identities), then run `infra/scripts/grant-agent-access.ps1` as an admin to grant the identities their roles.

### Multi-agent: triage and specialists

A triage agent decides who answers; specialist agents do the work. The triage agent is an LLM call, but what happens with its answer is plain C# (`MultiAgent.RunAsync` and `MultiAgent.ParseRoute` in [`src/Kestrelmoor.FoundryAgent/MultiAgent.cs`](src/Kestrelmoor.FoundryAgent/MultiAgent.cs)): reviewable, unit-testable and visible in the console. Every step is still a normal Foundry agent call, traced in Application Insights.

```mermaid
flowchart TD
    user([Customer message])
    triage["kestrelmoor-triage<br/>no tools, temperature 0<br/>replies POLICY, QUOTE, BOTH or OTHER"]
    route{"MultiAgent.RunAsync<br/>C# routing"}
    split["BOTH: same full message to both,<br/>each told which part to answer<br/>run in parallel"]
    decline["OTHER: fixed decline<br/>no specialist called"]
    twin["kestrelmoor-insurance-twin<br/>policy specialist, same 20-question eval gate<br/>tools: Azure AI Search + GetQuote"]
    quoter["kestrelmoor-quoter<br/>quoting specialist<br/>tool: GetQuote only"]
    search[("Azure AI Search<br/>kestrelmoor-policies")]
    conn["Connection: kestrelmoor-quotes<br/>project managed identity"]
    func["GetQuote Function<br/>Easy Auth + caller check"]
    merge["One answer: Your cover, Your quote,<br/>one numbered source list"]

    user --> triage --> route
    route -- POLICY --> twin
    route -- QUOTE --> quoter
    route -- BOTH --> split
    route -- OTHER --> decline
    split -- "answer the cover part only" --> twin
    split -- "answer the quote part only" --> quoter
    twin --> search
    quoter --> conn --> func
    twin --> merge
    quoter --> merge
```

| Agent | Role | Tools | Identity used for tools |
|---|---|---|---|
| `kestrelmoor-triage` | Picks the route; never answers | None | None needed |
| `kestrelmoor-insurance-twin` | Policy answers with citations | Azure AI Search, and GetQuote (it is the full twin; for BOTH it is told not to quote) | Agent identity with search roles (already granted); GetQuote as the project managed identity |
| `kestrelmoor-quoter` | Prices new policies | GetQuote (OpenAPI) | Project managed identity, through the `kestrelmoor-quotes` connection |

Why code orchestration: in new Foundry, "connected agents" are classic-only and the SDK's workflow agent type is marked deprecated, so a small C# router is the supported, reviewable option. The policy specialist is the twin that already passes the eval gate, so no proven agent was rebuilt and no new role grants were needed.

Honest limits: for BOTH, each specialist receives the **whole** message with an instruction saying which part to answer; the separation is by instruction, not by tooling. The policy specialist still has GetQuote, because it is the evaluated twin; in tests it followed the instruction and only the quoter called GetQuote, but nothing enforces that. Only the quoter is tool-restricted (GetQuote only). A stricter version would be a dedicated policy agent with only the search tool (its own identity, so it needs its own search roles).

```powershell
dotnet run --project src\Kestrelmoor.FoundryAgent -- deploy-multi   # triage + quoter agents from agent/foundry/multi/
dotnet run --project src\Kestrelmoor.FoundryAgent -- multi "What does home insurance cover for a burst pipe, and quote me home cover, age 40, postcode LS1 4AP"
```

## Repository layout

| Folder | Contents |
| --- | --- |
| `src/Kestrelmoor.Quotes/` | GetQuote Azure Function (C#, .NET 10, isolated worker) |
| `tests/Kestrelmoor.Quotes.Tests/` | xUnit tests for the pricing logic and the caller authorisation (30 tests) |
| `tests/Kestrelmoor.AgentEval.Tests/` | xUnit tests for the eval's fact and policy-to-amount matching (21 tests) |
| `docs/deploy.md` | Full set-up in a new tenant, and every lab value to replace |
| `infra/main.bicep` | GetQuote's Azure resources, including authentication |
| `infra/foundry.bicep` | Foundry account and project, models, AI Search, connections, guardrails, tracing, roles |
| `infra/scripts/grant-agent-access.ps1` | One-off admin step: app role and Search roles for the Foundry identities |
| `.github/workflows/deploy.yml` | Build, test, deploy, smoke test, then deploy and evaluate the Foundry agent on every push to `main` |
| `agent/solution/` | The agent as a Power Platform solution (unpacked source) |
| `agent/instructions.md` | The agent's instructions, readable without opening the solution |
| `agent/getquote.openapi.yaml` | OpenAPI definition used by the custom connector |
| `sample-policies/` | The 8 fictional Kestrelmoor policies used as the agent's knowledge |
| `spfx/quote-webpart/` | SharePoint web part (SPFx, React + Fluent UI) that calls GetQuote |
| `src/Kestrelmoor.FoundryAgent/` | Foundry twin: deploy, ask and chat (C#, `Azure.AI.Projects`) |
| `agent/foundry/` | Foundry twin's instructions and GetQuote OpenAPI definition |
| `data/policies/` | The 8 policies as Markdown, the source of the search index |
| `tools/Kestrelmoor.PolicyIndexer/` | Builds the AI Search index: one chunk per policy section, with vectors |
| `tools/Kestrelmoor.AgentEval/` | Eval gate for the Foundry twin (exact checks + LLM judge) |
| `eval/` | Both eval sets and results (`eval/evaluation.md`, `eval/foundry/`) |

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

Gadget cover has two excesses in the policy: £75 for mobile phones and £50 for other gadgets. `excess` carries the phone figure (the highest), and a note states both.

Price = base premium × age factor × area factor, plus Insurance Premium Tax (12%, or 20% for travel, as in the UK). Invalid input returns `400` with every validation error, so the agent can ask for exactly what is missing.

`POST /api/agent/quote` applies the same rules and the same authorisation, for the Foundry agent. Invalid input returns `200` with `{ "quoted": false, "errors": [...] }`, because Foundry's OpenAPI tool ends the whole response on any non-2xx answer, and the model would never see the reason.

## SharePoint web part (SPFx 1.24)

`spfx/quote-webpart` is a React + Fluent UI form that calls the same GetQuote API as the agent. It uses `AadHttpClient` to get an Entra token for `Quotes.Read` (approved once in SharePoint admin, API access), and the Function App allows only the SharePoint origin via CORS in Bicep. Changing an input clears the quote, and late responses are ignored. Build, configuration and deployment: [spfx/quote-webpart/README.md](spfx/quote-webpart/README.md).

## Security

- **No shared keys.** The API requires a Microsoft Entra ID token issued for the *Kestrelmoor Quotes API* app registration (scope `Quotes.Read`). App Service Authentication checks it before any code runs; a call without a token gets `401`.
- **User identity for the Copilot Studio agent.** Its connector signs in as the user (OAuth 2.0, single sign-on in Teams), so every call from Teams or SPFx is made on behalf of a real person with the scope `Quotes.Read`. The Foundry agents are different: they call GetQuote as the project's managed identity (app-only, allow-listed), because no user signs in to them.
- **No secrets in the repo.** Storage is reached through the Function App's managed identity (`allowSharedKeyAccess: false`). GitHub Actions signs in to Azure with OIDC federated credentials, so no Azure password is stored in GitHub. The connector's client secret lives only in Power Platform.
- **Least privilege.** The deployment identity has Contributor and Role Based Access Control Administrator on one resource group only.
- **Permission, not just authentication.** Easy Auth only proves a token is for this API, and any identity in the tenant can get one. So the Function also checks *what* the caller may do: users need the delegated scope `Quotes.Read`, and apps and agents need the app role `Quotes.Invoke`. Named service principals can be allow-listed (`Quotes__AllowedCallerObjectIds`, set from a GitHub variable), because a new app role only reaches a cached managed identity token after it refreshes (up to 24 hours).
- **Foundry runs keyless.** Local auth is disabled on Foundry and AI Search; the agent's tools run as Entra identities with read-only roles (Search Index Data Reader + Reader).
- **No personal data in logs.** The API logs the product, quote ID and premium, never the age or postcode. A refused call logs only the claim *types* in the token and whether it was app-only, never claim values such as object IDs, app IDs or names (covered by a unit test).
- **Secrets have a home.** A Key Vault (RBAC mode) is deployed with the app. The Function's managed identity can only read secrets, and every access is audited in Log Analytics.

## Quality

- 55 unit tests: 30 for the API (pricing, with the clock injected through `TimeProvider` so results never change from day to day, and caller authorisation), 21 for the eval's whole-number and policy-to-amount matching, and 4 Jest tests for the web part's quote state (stale quotes and late responses).
- The pipeline runs the .NET tests before deploying, checks that the live API refuses a call without a token, and then runs the Foundry eval against the agent deployed to dev. The web part's Jest tests run in its own build (`npm run build`), which is done by hand, not in CI.
- **Copilot Studio agent:** 20/20 on the eval set (Compare meaning), with citations. Tuning fixed real problems: picking the wrong policy, asking for details it already had, inventing a contact email address, and a multi-policy question. See [eval/evaluation.md](eval/evaluation.md).
- **Foundry twin:** every push deploys a new agent version and runs the same 20 questions in GitHub Actions. Exact checks (right tool, key figures, no prompt leak) plus an LLM judge (Microsoft.Extensions.AI.Evaluation: equivalence, relevance, groundedness against the sections the agent cited). The run fails under 90%. Results, with the scoring used each time:
  - **12 Dec (CI #26): 20/20**, tool calls 20/20, groundedness 5.0. Key figures checked as substrings.
  - **13 Dec (CI #37): 18/20**, tool calls 20/20, groundedness 5.0. Stricter scoring: figures matched as whole numbers, and policy answers must cite a real section. It exposed two real misses that had been passing: Q10 left out the £100 renters excess (it had passed only because "£10,000" contains "100"), and Q19 answered "Paris" before declining (now also a deterministic check).
  - **13 Dec, local, after fixes: 20/20 and 20/20** in two back-to-back runs. Fixes: never answer the off-topic part (Q19); temperature 0.2 instead of the default 1.0 (at 1.0 a different question failed each run); search top K 10 instead of 5, because multi-policy questions need the cover and excess sections of two policies (Q7 and Q10 had dropped excess figures). See [eval/evaluation.md](eval/evaluation.md).
  - **13 Dec (CI #38): 19/20**, agent v12. The only miss is Q9: the figures were right (£3,000 a month, 24 months) but the answer cited no policy section, so the citation rule failed it. Fix: the citation rule now explicitly covers calculations; then **20/20 and 20/20** locally (agent v13).
  - **13 Dec (CI #39): 20/20**, agent v13.
  - Since then, multi-policy answers are also checked amount by policy: each required amount must appear in a sentence about the right policy, so swapped excesses fail (Q7, Q10). **13 Dec, CI on `b2763c3`: 20/20**, agent v14, with that check on.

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

**Full set-up in your own tenant** (app registrations, GitHub settings, Function publishing, Foundry connections, search index, agent access, and every lab value to replace): [docs/deploy.md](docs/deploy.md). The short version follows.

Deploy to your own subscription, from the repo root:

```powershell
az login
az group create --name rg-kestrelmoor-dev --location uksouth
az deployment group create --resource-group rg-kestrelmoor-dev --template-file infra\main.bicep --parameters apiClientId=<your API app client ID> --query properties.outputs
```

The Function code is published by the pipeline on every push to `main`; to publish by hand, run `func azure functionapp publish <functionAppName>` from `src\Kestrelmoor.Quotes` (see [docs/deploy.md](docs/deploy.md)).

Import the agent into a Power Platform environment, from the repo root:

```powershell
cd agent\solution\KestrelmoorInsuranceAgent
dotnet build
pac solution import --path bin\Debug\KestrelmoorInsuranceAgent.zip
```

The solution holds the agent (instructions, topics, knowledge, the 20 test cases), the **Kestrelmoor Quotes** custom connector and its connection reference. Environment-specific values are not in the repo: the connector's tenant ID is a placeholder (`00000000-0000-0000-0000-000000000000`) and the knowledge source points at the lab's SharePoint site. After importing, set the connector's security settings (tenant, API app client ID, client secret), create the connection, and point the knowledge source at your own policies site.

What has been verified: the solution packs with both `pac solution pack` and `dotnet build`, and the packed zip contains the agent, its 20 test cases, the connection reference and the connector assets with matching identifiers. Both pack tools print a diagnostic about the connector root component; the zip contents are complete despite it. A clean import into a second environment has **not** been tested yet.

## Next iterations

- **Application Insights dashboard**: calls, latency, failures and a custom event per quote. Agent tracing is already on in the Foundry twin.
- **"Email me this quote" tool**: the agent sends the quote by email after the user confirms, using only the Mail.Send permission (least privilege).
- **Stricter multi-agent separation**: a dedicated policy agent with only the search tool (and its own search roles), and a routing eval that checks the triage agent's choice for each of the 20 questions. The triage → specialists flow itself is built (see "Multi-agent: triage and specialists").
- **Hosted workflow**: move the C# routing to a Foundry workflow once that API is generally available in the .NET SDK.
- **Excess per item type in the API contract**: Gadget has two excesses, but `excess` is one number, so the web part and the Teams quote show £75 as the main figure and the £50 only in the notes. The proper fix is a list of excesses (`[{ "appliesTo": "mobile phones", "amount": 75 }, ...]`) shown in the main row, which changes the API, the connector and both clients together.
- **Structured multi-policy answers in the eval**: the policy-to-amount check reads prose with a heuristic (the closest policy named before each amount). A stronger check asks the agent for one labelled line per policy and validates each policy and excess pair, keeping the judge for the explanation.
- **Web part build in CI**: a job that runs `npm ci` and `npm run build` in `spfx/quote-webpart` on every push, so its Jest tests gate merges too.

Already built and documented: multi-agent triage (Foundry twin) and Agent 365 governance across both agents (`docs/governance/`).