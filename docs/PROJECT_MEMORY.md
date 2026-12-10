# Project Memory

Purpose: this file keeps the decisions, context, and progress of the UI and middle-tier integration. Read it at the start of each work session. Update it at the end of each cycle.
Style: ASD-STE100 (Simplified Technical English).
Last updated: 2026-12-11

## Document Map

| Document | Purpose |
| --- | --- |
| [`README.md`](../README.md) | Setup, configuration, API usage, build, and test commands. |
| [`ARCHITECTURE.md`](../ARCHITECTURE.md) | Runtime design of the four middle-tier services. |
| [`VALIDATION.md`](../VALIDATION.md) | Verification results and environment limits. |
| [`docs/ARCHITECTURE_SPEC.md`](ARCHITECTURE_SPEC.md) | Mandatory architectural invariants across the UI and middle tier. |
| [`docs/INTEGRATION_SPEC.md`](INTEGRATION_SPEC.md) | Operations, routes, payloads, and UI-to-middle-tier contract mapping. |
| [`docs/PROJECT_MEMORY.md`](PROJECT_MEMORY.md) | Product context, final decisions, and overall cycle status (this file). |
| [`docs/CYCLE_MEMORY.md`](CYCLE_MEMORY.md) | Completed Cycle 0 record and step-by-step plan for Cycles 1 to 6. |
| [`.agents/skills/coupletravel-development/SKILL.md`](../.agents/skills/coupletravel-development/SKILL.md) | Workspace skill with workflow rules, lessons learned, and Windows build/test runbook. |
| [`AGENTS.md`](../AGENTS.md) | Always-on workspace agent rules. |

## Terms

- **UI**: the React application in `C:\ProjectsETF\TravelAgent\TravelAgent`.
- **Middle tier**: the four .NET 10 services in `C:\ProjectsETF\TravelAgentService\TravelAgentService`.
- **Gateway**: the public YARP entry point on port `8080`.
- **Operation**: one named UI action handled by one `IOperationHandler<TInput, TOutput>` class.
- **Job**: one persisted research request and its execution lifecycle.
- **Mock**: synthetic test data marked with `isMock: true`.

---

## 1. Project context

- Product: CoupleTravel AI. It is an enterprise research solution. The first domain is travel research for couples.
- Two parts:
  - Middle tier (this repository): `C:\ProjectsETF\TravelAgentService\TravelAgentService`. It is a .NET 10 solution with four services: Gateway, Business Service, Database Service, External Gateway.
  - UI: `C:\ProjectsETF\TravelAgent\TravelAgent`. It is a React, Vite, TypeScript application with MVVM and feature modules (Discovery, Research, Rankings).
- Start state: the two parts did not communicate. The UI used a mock service and browser local storage.
- Main goal: align the data contract. The UI follows the middle tier.
- The assistant can edit only the middle-tier workspace. For the UI, the assistant writes the specification and the prompts. The user applies them to the UI project.
- Full specification: [INTEGRATION_SPEC.md](INTEGRATION_SPEC.md).
- Detailed Cycle 0 record and Cycle 1 to Cycle 6 plan: [CYCLE_MEMORY.md](CYCLE_MEMORY.md).

## 2. Working method

1. Work in cycles. One feature for each cycle.
2. In each cycle: implement, validate, get approval, then go to the next cycle.
3. Write all documents in ASD-STE100 style.
4. Ask the user when a point is not clear.

## 3. Decisions (final)

| # | Topic | Decision |
| --- | --- | --- |
| 1 | Source of truth | The middle tier contract. The UI adapts. |
| 2 | Connection | UI at `http://localhost:5173` calls the Gateway at `http://localhost:8080`. |
| 3 | Updates | The UI polls every 1 second with backoff. No SSE or WebSocket now. |
| 4 | Authentication | Later. Track it. See Section 5. |
| 5 | Currency | Many currencies. Do not use a fixed INR. |
| 6 | Preferences | Free text. The UI can show the eight old values as suggestions. |
| 7 | Statuses | The UI uses the nine middle-tier statuses. |
| 8 | Mock flag | The UI shows a notice when `isMock` is true. |
| 9 | Country | New required `country` field (ISO alpha-2). The backend checks it against an allow-list. |
| 10 | Destination | Optional. If missing, the whole country is researched. |
| 11 | Departure date | Keep in the UI. Add to the middle tier as optional. Use it in ranking as a season score. The mock agent uses a fixed season table. |
| 12 | Explanation | Structured: `summary`, `highlights[]`, `limitations`. |
| 13 | Images | Local in the UI for now. A backend image agent is a future task. |
| 14 | Architecture style | Operation-based. One handler for each operation. Separate REST routes are thin entry points (hybrid). An envelope endpoint can come later. |
| 15 | Country list | New route `GET /api/v1/countries`. The UI builds its dropdown from it. |
| 16 | Domains | Travel only. Operation names have no prefix. |
| 17 | Future operations | None planned now. |
| 18 | Docs style | ASD-STE100 for all documents. |
| 19 | Destination weights | Six components: budget 25%, romance 25%, preferences 20%, season 10%, convenience 10%, confidence 10%. The total is 100%. |
| 20 | Old documents | Rewrite README, ARCHITECTURE, and VALIDATION in ASD-STE100 after Cycle 0. |

## 4. Operations

`StartResearch`, `GetJobStatus`, `GetResults`, `CancelResearch`, `ListCountries`, `CheckHealth`. Details and routes are in the specification, Section 2.

## 5. Tracked for later

- Authentication at the Gateway, job owner checks, secure service-to-service calls, TLS.
- Backend image agent and `imageUrl`.
- Real search, real language-model research, real prices, vector search.
- An envelope endpoint (`POST /api/v1/operations`), if needed.
- Rewrite `README.md`, `ARCHITECTURE.md`, and `VALIDATION.md` in ASD-STE100. DONE on 2026-12-11.

## 6. Open items

None. All planning questions are answered.

## 7. Cycle progress

| Cycle | Name | Status |
| --- | --- | --- |
| 0 | Contract in the middle tier | Implemented and validated (build, 28 unit tests, OpenAPI export). Waiting for user sign-off (and optional live Postgres smoke run). |
| 1 | API base in the UI | Not started |
| 2 | Start research | Not started |
| 3 | Status and polling | Not started |
| 4 | Results | Not started |
| 5 | Cancel and failure | Not started |
| 6 | Remove mock code | Not started |
| 7 | Hardening | Not started |

## 8. Facts about the code (for quick reference)

- Backend contract file: `libraries/CoupleTravel.Contracts/Research.cs`.
- Backend statuses: Queued, PreparingResearch, DiscoveringDestinations, CollectingSources, EvaluatingSources, RankingDestinations, Completed, Failed, Cancelled.
- Operation handlers: `src/CoupleTravel.BusinessService/Operations/Operations.cs`.
- Season fixture table: `src/CoupleTravel.BusinessService/Agents/Research/SeasonTable.cs`.
- Ranking: `src/CoupleTravel.BusinessService/Agents/Ranking/DestinationRankingService.cs`. Destination weights: budget 25%, romance 25%, preferences 20%, season 10%, convenience 10%, confidence 10%.
- The mock research agent knows whole-country fixtures for `ID`, `TH`, `VN`, `JP`, `SG`, Bali specifically, and three fallback candidates for named places.
- Gateway rate limit: 60 requests for each client IP each minute.
- UI contract interface: `src/core/application/contracts.ts` (`TravelDiscoveryService`, `ResearchUpdates`). The UI wires adapters in `src/app/providers/composition.ts`.
- UI model types: `src/core/model/travel.ts`.
