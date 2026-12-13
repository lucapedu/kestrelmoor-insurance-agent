# Security and governance: Kestrelmoor Insurance Agent

> Screenshots show the agent's display name in the lab tenant, which differs from the name used in these docs.

How the Kestrelmoor insurance agent is **observed, governed and secured**, using Microsoft Agent 365 terms (the control plane, not the builder). Kestrelmoor is fictional; this note is written as it would be for a client.

## What kind of agent this is

- **On-behalf-of (OBO) agent**, built in Copilot Studio (new agent experience). It acts with the **signed-in user's identity**: it only reads SharePoint content the user can read, and calls GetQuote with the user's own token.
- Not an AI Teammate: it has no agent user account, mailbox or licence of its own (that pattern is in Frontier preview).
- Channels: Microsoft 365 Copilot and Teams.

## Observe: is it registered and visible?

Checked in the lab tenant (lucalabs), 11 Dec 2026:

| Where | What it shows |
|---|---|
| Microsoft 365 admin center → Agents → All agents (Registry, filter Platform: Copilot Studio) | Kestrelmoor Insurance Agent, **Available**, version 1.0.14, owner and publisher: the lab admin, channels M365 Copilot + Teams |
| Same pane | **Entra agent ID** assigned automatically (2fa5886d-…), no registration step needed |
| Microsoft Entra admin center → Agents | 1 agent identity, 0 agent user accounts (as expected for an OBO agent); agent lifecycle policies (preview) available |
| Admin center tabs | Details, Users, Data & tools, Permissions, Activity, Connected agents. **Security** and "Agents at risk" are locked ("Unlock with Agent 365"): they need the Agent 365 licence (included in Microsoft 365 E7) |

Plus, outside Agent 365: Copilot Studio **Evaluate** (20-question set, 20/20) and **Monitor**, and Application Insights on the GetQuote API.

## Govern: who is accountable, and what can an admin do?

In the lab tenant, **owner and sponsor are both set to the lab admin account** on the agent identity in Entra. For a real client they would be different people:

| Role | Who (Kestrelmoor) | Responsibility |
|---|---|---|
| **Owner** (technical) | Lead engineer | Builds and publishes; fixes failures; keeps the evaluation set green |
| **Sponsor** (business) | Head of Customer Service | Accountable for what the agent tells customers; approves scope changes |
| **Manager** | M365 / AI admin | Approves activation, blocks the agent if needed, reassigns ownership when people leave |
| **Content owners** | One per product | Keep the policy documents in SharePoint current |

Admin actions available today in the admin center: **Block / Unblock** (stops it in Copilot, Teams and other M365 apps), **Assign new owner** (no orphaned agents: "Without owners: 0"), tags, delete and restore (30 days), and publish/approve requests for org-wide availability.

Change control: the agent is exported as a Power Platform solution into GitHub; instructions and the quote Skill are versioned; every change is re-tested with the evaluation set before publishing.

## Secure: least privilege, no secrets

| Area | Control |
|---|---|
| API access | Entra ID (App Service Authentication, Bicep): no token → 401. Function keys deleted |
| Permission scope | The agent identity itself is granted only **`Runtime.All`** (the Copilot Studio runtime permission, shown in Entra). Calls to GetQuote use the **user's** delegated scope **`Quotes.Read`** through the connector, admin-consented. Compare a typical third-party tool asking for `Directory.ReadWrite.All`: that would let it change the whole directory. Ours can only run itself and read quotes, as the user |
| SharePoint web part | Same scope via `AadHttpClient`, approved once in SharePoint admin → API access; CORS allows only the tenant's SharePoint origin, never `*` |
| Knowledge | Grounded only on the Insurance Policies SharePoint library; user's own permissions apply (OBO) |
| Secrets | None in the repo or pipeline: GitHub Actions uses OIDC federated credentials; storage via managed identity |
| Data | No personal data needed for answers or quotes; nothing sensitive in logs |
| Safety | Grounding rules, citations, refusal of out-of-scope questions; prompt-injection test passes |

## How each platform plugs into Agent 365

| Platform | Integration | Blueprint | Agent identity | AI Teammate |
|---|---|---|---|---|
| Copilot Studio (this agent) | Automatic | One external blueprint (Microsoft's) | Created automatically | No |
| Agent Builder | Registry only | - | No Entra Agent ID | No |
| Microsoft Foundry (the Foundry twin) | Automatic | Per agent or per project | Automatic or by code | Yes (hosted agents) |
| Custom engine agents | Code-first (SDK + CLI) | Per agent recommended | 1..n, by code | Yes |
| AWS Bedrock / Google Vertex | Admin sync (preview) | - | No Entra Agent ID | No |

*Source: WM Reply Agent 365 webinar (Toby White and Pavel Danilchyk).* This is why the Copilot Studio agent sits under Microsoft's blueprint. Foundry creates its own blueprint and identity for each agent (see the blueprint section below).

## With an Agent 365 licence (client E7 tenant), I would also

1. Apply the **Default policy template** at activation: Entra (Identity Protection, network visibility, agent lifecycle management), SharePoint (restrict external sharing, access control, agent access insights), Purview (audit, know-your-data, AI compliance assessment), Defender (investigation and hunting, real-time protection, preview).
2. Use the **Security** tab and "Agents at risk" to review risks, and **Shadow AI** to find unmanaged agents.
3. Set an **Entra agent lifecycle policy** so agents without an active owner or sponsor are flagged and reviewed.
4. Keep **Power Platform DLP** so the agent can only use approved connectors (here: SharePoint and the Kestrelmoor Quotes connector).

## Licensing: per human, not per agent

Agent 365 is licensed **per human** (user, owner, sponsor or manager), standalone or through E7. Blueprints, agents and instances are not licensed separately, so one licensed sponsor can cover a fleet of on-behalf-of agents. Services can't be pooled to reduce licence counts. Microsoft recommends licensing everyone who interacts with a governed agent, every owner, sponsor and manager, and all M365 Copilot users; unlicensed users who benefit from premium features are out of compliance. For this lab agent, one standalone licence for the owner/sponsor (about £11.50 a month) would unlock the Security tab.

### What works with, and without, an Agent 365 licence

| Without a licence (what the lab tenant shows) | Unlocked by a licence (E7 or standalone) |
|---|---|
| Entra Agent ID: every agent gets an identity (ours: 2fa5886d-…) | Advanced usage insights |
| Agent 365 Registry (Agents → All agents) | DSPM for agents, DLP, sensitivity labels, Insider Risk for agents |
| Basic usage insights in M365 Copilot | Conditional Access and Identity Protection for agents |
| Admin actions: publish, deploy, block, delete, approve, reassign owner | Defender for Agents: threat detection, hunting, investigation |
| Agent audit logs and eDiscovery | Automated governance, policy templates, MCP/tool access control |

The lucalabs tenant has the left column only, which is why the **Security** tab and "Agents at risk" say "Unlock with Agent 365".

### Two agent shapes

| | On-behalf-of (OBO) agents: GA | Autonomous / AI Teammate: preview |
|---|---|---|
| Identity and permissions | Run with the delegated permissions of a licensed user; can never exceed that user's scope | Own Entra Agent ID with mailbox, OneDrive and principal name; permissions independent of any one human |
| Licensing | Per human: the sponsor's licence covers them all | Frontier preview: per agent instance; GA commercial model not yet published |
| Platforms | Copilot Studio, Foundry, Agents Toolkit, open source | Hosted/custom agents |
| Status | Today's GA scope of Agent 365 governance | Preview |

**Kestrelmoor Insurance Agent is an OBO agent (GA)**, covered by one licence for its owner and sponsor. An Agent 365 trial was started on 11 Dec 2026 (25 licences, one assigned to the lab admin, ends 10 Jan 2027), so the Security tab could be re-checked. On 12 Dec it was unlocked, but **Dynamic agent risk** showed "Not available", with runtime, exposure and blast radius all empty. That's expected here: risk signals come from Entra ID Protection and Defender detections, most of which need Entra ID P2 or Defender licences that this Business Standard lab doesn't have. The Foundry twin will also be OBO unless we deliberately choose the AI Teammate shape.

## Small fixes found during this review

- The admin center shows the default Copilot Studio description ("Help employees stay informed…"). **Set a real description** in Copilot Studio so admins know what the agent does at a glance.

*Sources: Microsoft Learn, "Build agents with Copilot Studio and Agent 365" and "Governance and lifecycle actions for agents"; Microsoft 365 admin center and Entra admin center in the lab tenant; WM Reply Agent 365 webinar (Toby White and Pavel Danilchyk; licensing section presented by Toby White).*

## Kestrelmoor agent blueprint (12 Dec 2026)

Created with the Agent 365 CLI (`a365 setup blueprint --agent-name "Kestrelmoor Foundry Agent" --no-endpoint`, version 3.0.6, after a `--dry-run`): an Entra agent identity blueprint with the lab admin as owner and sponsor, and no Azure infrastructure.

| Step | What the CLI did by default | What we did | Why |
|---|---|---|---|
| Delegated permissions | Asked an admin to consent to mail read/write and send, chats, all users' profiles, all site collections, all files, channel messages | **Denied** the consent, in the browser and in the CLI prompt | Those defaults suit an M365 "teammate" agent. Ours needs none of them. |
| Inheritable permissions | Set Microsoft Graph to `allAllowed` (scopes and roles) | **Deleted** the entry through Microsoft Graph (`DELETE .../agentIdentityBlueprint/inheritablePermissions/{Graph app ID}`) | With `allAllowed`, any future consent on the blueprint flows down to every agent identity created from it. |
| Result | | No delegated grants on the blueprint principal (checked with `oauth2PermissionGrants`), and an empty inheritable list | Least privilege by configuration, not by luck. |

Foundry creates its own blueprint and identity for each agent, and registers the agent in Agent 365 automatically. Pointing a Foundry agent at a custom blueprint isn't documented, so this repo doesn't claim one blueprint for both platforms. The Kestrelmoor blueprint is the governed template for agents we host ourselves.

`a365.generated.config.json` (CLI output that can hold a client secret) is in `.gitignore`.


## Protect: Defender sees both agents (12 Dec 2026)

Microsoft Defender → Advanced hunting has an `AgentsInfo` table that lists the tenant's agents, whatever platform built them. Both Kestrelmoor agents appear there, with no extra set-up:

```kusto
AgentsInfo
| where Platform in ("Microsoft Foundry", "Copilot Studio")
| summarize arg_max(Timestamp, *) by AgentId
| project Timestamp, Name, Platform, AgentId
```

| Agent | Platform |
|---|---|
| Kestrelmoor Insurance Agent (Copilot Studio) | Copilot Studio |
| kestrelmoor-insurance-twin (Foundry twin) | Microsoft Foundry |

So a security team can hunt across low-code and pro-code agents with one query. The Foundry agent also registered itself in the Microsoft 365 admin center's Agents registry (Platform: Microsoft Foundry), next to the Copilot Studio agent.

## Data: Power Platform data policy (DLP)

Policy **Kestrelmoor agent data policy**, scoped to the agent's environment only:

| Group | Connectors | Why |
|---|---|---|
| Business | SharePoint, OneDrive for Business, Microsoft Teams | What the agent uses: policy documents and the Teams / Microsoft 365 channel |
| Blocked | HTTP; Chat without Microsoft Entra ID authentication in Copilot Studio; Direct Line channels in Copilot Studio | No raw HTTP calls, no anonymous chat, no channels outside Microsoft 365 |
| Custom connectors | The GetQuote Function host (`https://kmquotes-…azurewebsites.net/*`) = Business; everything else (`*`) = Blocked | Only our own API can be called; any other custom connector is blocked by default |

Verified after the policy took effect: a home quote in Teams still works (£336.00 for age 40 in SW1A 1AA, the same price the Foundry twin gets from the same API).

## Data: audit log

Unified audit logging was **off by default** in this new tenant, and turning it on failed at first because the tenant was still "dehydrated": the Exchange Online organisation set-up hadn't completed. After "Complete organizational setup" in Purview, `Set-AdminAuditLogConfig -UnifiedAuditLogIngestionEnabled $true` was accepted. Ingestion takes time to switch on, so the search for the agent's `CopilotInteraction` records is **pending** and not yet verified.

Lesson: in a new tenant, turn on auditing on day one, before you need the evidence.

## Verified in the lab vs needs premium licences

The lab runs Microsoft 365 Business Standard, a Copilot trial and an Agent 365 trial. Everything in the first table was checked hands-on on 11 to 12 Dec 2026. The second table is what a client tenant with premium licences (for example E5 or E7) would add. Those items weren't tested here, so they're listed, not claimed.

| Control | Copilot Studio agent | Foundry twin | Evidence |
|---|---|---|---|
| Entra Agent ID (own identity) | Yes (Microsoft's blueprint) | Yes (Foundry-created blueprint per agent) | Entra → Agents |
| Agent 365 registry | Yes | Yes, registered automatically | Microsoft 365 admin center → Agents |
| Owner and sponsor | Yes | Yes (Kestrelmoor blueprint) | Agent and blueprint pages |
| Least-privilege API access | Delegated scope `Quotes.Read` | App role `Quotes.Invoke` / allow-list, project identity | Function logs, 28 unit tests |
| Custom blueprint without broad permissions | n/a | Kestrelmoor blueprint: no grants, no inheritable permissions | Graph checks (G2) |
| Defender hunting across platforms | Yes | Yes | `AgentsInfo` query (G3) |
| Data policy (DLP) | Yes: approved connectors only | n/a (Azure RBAC + guardrails instead) | Power Platform data policy (G4) |
| Prompt-injection protection | Copilot Studio content moderation | `kestrelmoor-guardrails` (jailbreak + indirect attack) | Eval Q20 (F4/F5) |
| Tracing / telemetry | Copilot Studio analytics | Foundry tracing to Application Insights | Traces (F5) |
| Evaluation | 20/20 (Copilot Studio Evaluate, 11 Dec) | CI gate 90%: 20/20 (12 Dec), 18/20 (13 Dec, stricter scoring), 20/20 after fixes (13 Dec) | `eval/evaluation.md` |
| Audit log | Enabled; `CopilotInteraction` search pending | Azure activity and App Insights | Purview Audit (G4) |
| Agent risk score (Security tab) | Tab unlocked, risk "Not available" | Not checked | Needs the premium signals below |

| Needs premium licences (not tested here) | Typical licence |
|---|---|
| Dynamic agent risk with real detections, "Agents at risk" | Entra ID P2 + Defender, with Agent 365 |
| Conditional Access for agent identities (G5) | Entra ID P1/P2 |
| DSPM for AI, sensitivity labels, Insider Risk for agents | Purview in E5 / E7 |
| Defender for Agents alerts and real-time protection | Defender in E5 / E7 with Agent 365 |
| Agent 365 policy templates and Shadow AI discovery | Agent 365 (E7 or standalone, full) |

