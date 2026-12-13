# Project Memory

Purpose: this file keeps the decisions, context, and progress of the UI and middle-tier integration. Read it at the start of each work session. Update it at the end of each cycle.
Style: ASD-STE100 (Simplified Technical English).
Last updated: 2026-12-13

## 0. Current state and handoff (2026-12-13)

Read this section first.

**For research work, follow [`RESEARCH_PLAN.md`](RESEARCH_PLAN.md).** The user approved it on 2026-12-12.

| Research topic | State |
| --- | --- |
| Done | R0 (documents only), committed as `038b0bc`. R1 (Agent Service), committed as `f77f6c7`. R2 (gatekeeper and structured output) and R3 (Tavily search), committed as `ce543d5`. R4 (storage, weekly collector, country list), committed as `adfa3c1`. R5 (note reader and search planner), committed as `21d964e`. R6 (ranking from stored data, traveller count, fixed preference list), committed by the user as `6dc901d` (middle tier) and `e759e38` (UI). R7 (research on demand and wait screen), committed by the user as `95490b8` (middle tier) and `9b52bf5` (UI). |
| Now | Live test of real research (Singapore, India). Result: the pipeline works, the ranking is not good enough. See `CYCLE_MEMORY.md` Section 1P. |
| Next cycle | R8 (UI and data flags). Not started. The user can choose ranking fixes first. |
| Design | [`LOW_LEVEL_DESIGN.md`](LOW_LEVEL_DESIGN.md): classes, routes, tables, data flows, limits, weaknesses. |
| Code | Five services. With `RESEARCH_MODE=Stored`, a search collects its country first when the stored content is missing or older than 30 days. The website offers 40 countries. The default is mock. |
| **Local setup is LIVE** | On 2026-12-13 the local files were set to `OpenAI:Mode=OpenAI` (`gpt-6-luna`), `WebSearch:Mode=Tavily`, `RESEARCH_MODE=Stored`. These files are not in Git. A search for a new country spends credits. Do not run `compose-smoke.ps1` until the mode is mock again. |

| Open point | Decide before |
| --- | --- |
| Result of the manual test below. The user did not report it. | Public release |
| Which ranking fixes to do (Section 1P.4). Proposed, not approved. | Next work |
| How to get costs: A city estimate from search, B a maintained table, C vendor APIs. Proposed: A, then B. Not approved. MCP is not needed. | Next work |
| Switch the local setup back to mock after the test. | End of the live test |
| Exchange rates in `Ranking/CurrencyTable.cs` are fixed and rounded. The assistant wrote them from its own knowledge. | Public release |
| Commercial or personal product (Tavily terms). | Public release |
| The product is now a general travel site, not couples only (user decision, 2026-12-12). The plan, the contract text, and the UI still say couples. The romance score (25%) stays for now (user decision, 2026-12-13). Its replacement needs a new read of the stored items. | Public release |

| Topic | State |
| --- | --- |
| Progress | Cycles 0 to 5 are done and approved. Cycle 6 is implemented and validated. Cycle 7 is not started. |
| Next step | Research cycle R8. See the research tables above. |
| Git | The user committed Cycles 1 to 6 on 2026-12-12. Middle tier `64cb64a`, UI `790562e`. Both matched `origin/main`. |
| Deployment guide | `docs/DEPLOYMENT_GUIDE.md` is committed. It is out of date about the UI. |
| Data path | The UI uses the Gateway only. The mock adapter is deleted. The middle tier still returns mock research data. |
| Run | `.\start-middle-tier.ps1` here, then `.\start-ui.ps1` in the UI repository. Open `http://localhost:5173`. |
| Test counts | UI: 94 passed. Middle tier: 132 passed, 2 skipped (live provider tests), with a disposable database. |
| Detail | `CYCLE_MEMORY.md` Sections 1A to 1G record the changes, the validation, and the known limits of each cycle. |

### Manual test list for the user

| # | Step | Expected result |
| --- | --- | --- |
| 1 | Open `http://localhost:5173`. | The country list shows 40 countries. |
| 2 | Search with the default values. | The research page opens, then the rankings page. |
| 3 | Choose another country and currency. | Costs show in that currency. |
| 4 | Open "Why this escape?". | The explanation and the sources show. |
| 5 | Refresh the rankings page. | The same results show. |
| 6 | Set the budget to `0` and search. | A field error shows. No job starts. |
| 7 | Press "Cancel research" immediately after a search. | The cancelled page shows, or the rankings if the job already finished. |
| 8 | Open `/research/00000000-0000-0000-0000-000000000001`. | The page says the chapter is missing. |

---
## Document Map

| Document | Purpose |
| --- | --- |
| [`README.md`](../README.md) | Setup, configuration, API usage, build, and test commands. |
| [`ARCHITECTURE.md`](../ARCHITECTURE.md) | Runtime design of the middle-tier services. |
| [`VALIDATION.md`](../VALIDATION.md) | Verification results and environment limits. |
| [`docs/ARCHITECTURE_SPEC.md`](ARCHITECTURE_SPEC.md) | Mandatory architectural invariants across the UI and middle tier. |
| [`docs/INTEGRATION_SPEC.md`](INTEGRATION_SPEC.md) | Operations, routes, payloads, and UI-to-middle-tier contract mapping. |
| [`docs/PROJECT_MEMORY.md`](PROJECT_MEMORY.md) | Product context, final decisions, and overall cycle status (this file). |
| [`docs/CYCLE_MEMORY.md`](CYCLE_MEMORY.md) | Record of Cycles 0 to 6 and the original plan. |
| [`docs/RESEARCH_PLAN.md`](RESEARCH_PLAN.md) | Approved plan for real research (Cycles R0 to R8). |
| [`docs/LOW_LEVEL_DESIGN.md`](LOW_LEVEL_DESIGN.md) | Code-level design and data flows. |
| [`.agents/skills/coupletravel-development/SKILL.md`](../.agents/skills/coupletravel-development/SKILL.md) | Workspace skill with workflow rules, lessons learned, and Windows build/test runbook. |
| [`AGENTS.md`](../AGENTS.md) | Always-on workspace agent rules. |

## Terms

- **UI**: the React application in `C:\ProjectsETF\TravelAgent\TravelAgent`.
- **Middle tier**: the .NET 10 services in `C:\ProjectsETF\TravelAgentService\TravelAgentService`. Five services.
- **Gateway**: the public YARP entry point on port `8080`.
- **Operation**: one named UI action handled by one `IOperationHandler<TInput, TOutput>` class.
- **Job**: one persisted research request and its execution lifecycle.
- **Mock**: synthetic test data marked with `isMock: true`.

---

## 1. Project context

- Product: CoupleTravel AI. It is an enterprise research solution. The first domain is travel research for couples.
- Two parts:
  - Middle tier (this repository): `C:\ProjectsETF\TravelAgentService\TravelAgentService`. It is a .NET 10 solution with five services: Gateway, Business Service, Agent Service, Database Service, External Gateway.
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
| 3 | Updates | The UI polls every 2 seconds with backoff (changed in R7). No SSE or WebSocket now. |
| 4 | Authentication | Later. Track it. See Section 5. |
| 5 | Currency | Many currencies. Do not use a fixed INR. |
| 6 | Preferences | A fixed list of 14 topics. No free typing (user decision, 2026-12-13, R6). |
| 7 | Statuses | The UI uses the ten middle-tier statuses. R7 added `WaitingForCollection`. |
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
| 22 | Travellers | The form asks for 1 to 20 travellers, default 1. The budget covers all of them (user decision, 2026-12-13). |
| 21 | Real research | Follow `RESEARCH_PLAN.md` (Tavily, OpenAI, Agent Service, C# score). Its Decisions table is final. |

## 4. Operations

`StartResearch`, `GetJobStatus`, `GetResults`, `CancelResearch`, `ListCountries`, `CheckHealth`. Details and routes are in the specification, Section 2.

## 5. Tracked for later

- Authentication at the Gateway, job owner checks, secure service-to-service calls, TLS.
- Backend image agent and `imageUrl`.
- Real search and real language-model research: now planned in `RESEARCH_PLAN.md`.
- Real prices and vector search.
- An envelope endpoint (`POST /api/v1/operations`), if needed.
- Rewrite `README.md`, `ARCHITECTURE.md`, and `VALIDATION.md` in ASD-STE100. DONE on 2026-12-11.

## 6. Open items

| # | Item | Action |
| --- | --- | --- |
| 1 | The Gateway CORS policy does not expose `Retry-After` and `X-Correlation-ID`. | Optional. The user did not approve a change. The UI works without it. See `CYCLE_MEMORY.md` Section 1A.4. |
| 2 | `npm audit` findings in the UI dev tools. | Separate task. Not blocking. |
| 3 | Polling and the Gateway limit (60 requests each minute). | Closed in R7: the UI polls every 2 seconds. |
| 4 | `docs/DEPLOYMENT_GUIDE.md` says the UI cannot read status or results. | That is out of date. Ask the user before you edit it. |
| 5 | Not tested: other browsers, keyboard-only use, screen readers. | Test before a release. |

## 7. Cycle progress

| Cycle | Name | Status |
| --- | --- | --- |
| 0 | Contract in the middle tier | Done. Implemented and validated. The user approved it on 2026-12-12 by asking for Cycle 1. The live Postgres smoke run was not done. |
| 1 | API base in the UI | Done. Implemented and validated. The user approved it on 2026-12-12 by asking for Cycle 2. |
| 1A | Start scripts (`start-middle-tier.ps1`, `start-ui.ps1`) | Done. Tooling only. The user approved it on 2026-12-12 by asking for Cycle 2. |
| 2 | Start research | Done. Implemented and validated. The user approved it on 2026-12-12 by asking for Cycle 3. |
| 3 | Status and polling | Done. Implemented and validated. The user approved it on 2026-12-12 by asking for Cycle 4. |
| 4 | Results | Done. Implemented and validated. The user approved it on 2026-12-12 by asking for Cycle 5. |
| 5 | Cancel and failure | Done. Implemented and validated. The user approved it on 2026-12-12 by asking for Cycle 6. |
| 6 | Remove mock code | Implemented and validated (2026-12-12: UI checks, 90 tests, middle-tier build, tests and smoke, end-to-end in Edge). Waiting for user sign-off. |
| 7 | Hardening | Not started |

## 8. Facts about the code (for quick reference)

- Backend contract file: `libraries/CoupleTravel.Contracts/Research.cs`.
- Backend statuses: Queued, PreparingResearch, DiscoveringDestinations, CollectingSources, EvaluatingSources, RankingDestinations, Completed, Failed, Cancelled.
- Operation handlers: `src/CoupleTravel.BusinessService/Operations/Operations.cs`.
- Note reader and planner: `Agents/NoteExtractorAgent.cs`, `Agents/SearchPlannerAgent.cs`. Trend value: `Ranking/TrendValue.cs`. AI cost limit: `Harness/AiBudget.cs`.
- Season fixture table: `src/CoupleTravel.AgentService/Agents/SeasonTable.cs`.
- Collection: `src/CoupleTravel.AgentService/Collection/`. Storage rules: `src/CoupleTravel.DatabaseService/Repositories/CollectionRepository.cs`. Country lists: Business Service `Countries` (`Supported`, `Collectable`, `Excluded`) and Agent Service `Collection:Countries` (weekly group).
- Web search adapter: `src/CoupleTravel.ExternalGateway/Providers/WebSearch/TavilySearchProvider.cs`. Setting `WebSearch:Mode` (`Mock` or `Tavily`).
- Gatekeeper: `src/CoupleTravel.AgentService/Agents/GatekeeperAgent.cs`. Fixed topics: `libraries/CoupleTravel.Contracts/TravelTopics.cs`.
- Stored research: `Agents/StoredResearchAgent.cs`, `Ranking/PlaceScores.cs`, `Ranking/CurrencyTable.cs`. Setting `Research:Mode`.
- Ranking: `src/CoupleTravel.AgentService/Ranking/DestinationRankingService.cs`. Destination weights: budget 25%, romance 25%, preferences 20%, season 10%, convenience 10%, confidence 10%.
- The mock research agent knows whole-country fixtures for `ID`, `TH`, `VN`, `JP`, `SG`, Bali specifically, and three fallback candidates for named places.
- Gateway rate limit: 60 requests for each client IP each minute.
- UI contract interface: `src/core/application/contracts.ts` (`TravelDiscoveryService`, `ResearchUpdates`). The UI wires adapters in `src/app/providers/composition.ts`.
- UI model types: `src/core/model/travel.ts`.
- UI HTTP code: `src/infrastructure/api/` (client, `ApiError`, generated `schema.d.ts`) and `src/infrastructure/services/` (`HttpTravelDiscoveryService`, `HttpResearchUpdates`).
- UI test fixture: `src/test/results.fixture.json` is a real results payload.
- The mock agent finishes a job in about one second.
