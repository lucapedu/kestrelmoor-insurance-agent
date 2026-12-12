# Architecture

## Overview

```mermaid
flowchart TB
    user([User in Teams / Microsoft 365 Copilot])

    subgraph M365 [Microsoft 365 tenant: lucalabs]
        agent[Copilot Studio agent<br/>Kestrelmoor Insurance Agent<br/>instructions + grounding rules]
        sp[(SharePoint site<br/>Insurance Policies<br/>8 policy documents)]
        conn[Power Platform custom connector<br/>Kestrelmoor Quotes<br/>OAuth 2.0, user identity]
        entra{{Microsoft Entra ID<br/>API app: Kestrelmoor Quotes API<br/>scope Quotes.Read}}
    end

    subgraph Azure [Azure subscription: rg-kestrelmoor-dev, UK South]
        auth[App Service Authentication<br/>Easy Auth: 401 without a valid token]
        func[GetQuote Function<br/>C# .NET 10 isolated<br/>Flex Consumption, Linux]
        st[(Storage account<br/>managed identity only)]
        ai[(Application Insights<br/>+ Log Analytics)]
    end

    subgraph GitHub [GitHub: lucapedu/kestrelmoor-insurance-agent]
        repo[Source: C#, tests, Bicep,<br/>agent solution, OpenAPI]
        gha[GitHub Actions<br/>build, test, Bicep, deploy, smoke test]
    end

    user -- asks a question --> agent
    agent -- knowledge with citations --> sp
    agent -- quote tool --> conn
    conn -- sign-in, single sign-on --> entra
    entra -- access token --> conn
    conn -- HTTPS + bearer token --> auth
    auth --> func
    func --> st
    func -- telemetry --> ai
    repo --> gha
    gha -- OIDC sign-in, no stored password --> Azure
```

## Request flow for a quote

```mermaid
sequenceDiagram
    actor U as User
    participant A as Copilot Studio agent
    participant C as Custom connector
    participant E as Entra ID
    participant EA as Easy Auth
    participant F as GetQuote (C#)

    U->>A: "Home insurance for a 40-year-old in CB1 2AB?"
    A->>A: Picks the GetQuote tool, fills product, age, postcode
    A->>C: Call GetQuote
    C->>E: Token for scope Quotes.Read, as the user
    E-->>C: Access token
    C->>EA: POST /api/quote + Bearer token
    EA->>EA: Validate issuer, audience, signature
    EA->>F: Forward request
    F-->>A: 200 OK, annualPremium 268.80
    A-->>U: "£268.80 a year, £22.40 a month, £250 excess"
```

## Design decisions

| Decision | Why | Alternative considered |
| --- | --- | --- |
| Copilot Studio for the agent | Low-code, built-in SharePoint grounding, publishes to Teams and Microsoft 365 Copilot, fits how a client's business team can own it | Declarative agent (cheaper, but less control over tools and topics); Foundry agent (full control and custom models, more to run) |
| Logic in a C# API, not in the agent | Pricing rules are testable, versioned and reusable by other front ends (SPFx web part, apps) | Power Automate flow (harder to test and review) |
| Azure Functions Flex Consumption | Scales to zero, pay per use, fast cold start, supports .NET 10 and managed identity for deployment storage | App Service plan (always-on cost) |
| .NET 10 | Long-term support release, so it stays supported for the life of the project | .NET 11 (newer but short-term support) |
| Entra ID with Easy Auth | Authentication is enforced by the platform before code runs; no shared secret to rotate or leak | Function keys (shared secret, no user identity) |
| Connector uses the user's identity | Every call is traceable to a person and respects their access | A service account (simpler, but hides who did what) |
| Bicep for all Azure resources | Repeatable environments; the auth configuration is code, not portal clicks | Portal setup (not repeatable) |
| GitHub Actions with OIDC | No long-lived Azure credentials stored in GitHub | Service principal secret in GitHub secrets |
| Agent stored as a Power Platform solution | Source control for the agent too; can be imported into test and production environments | Leaving it only in the default environment |

## What a production version would add

- Separate dev, test and production environments, with the solution deployed by pipeline (`pac solution import`).
- An evaluation set run on every change to the agent's instructions or knowledge.
- Data loss prevention policies for the connector, and agent governance in Agent 365.
- Key Vault for any secrets the integrations need, and alerts in Application Insights.
