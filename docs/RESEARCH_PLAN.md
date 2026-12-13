# Research plan: real research for CoupleTravel AI

Purpose: this file is the approved plan for real research. Each cycle runs in its own tab.
Status: **APPROVED** by the user on 2026-12-12. R0 to R7 are done.
Related files: [`AGENTS.md`](../AGENTS.md), [`PROJECT_MEMORY.md`](PROJECT_MEMORY.md), [`CYCLE_MEMORY.md`](CYCLE_MEMORY.md), [`ARCHITECTURE_SPEC.md`](ARCHITECTURE_SPEC.md).

## Terms

- **Agent**: a part that uses AI to do one job.
- **Collection run**: one pass that searches, stores, and cleans content for one or more countries.
- **Gatekeeper**: the agent that blocks input that is not travel research.
- **Note**: the facts that the AI reads from one content item about one place.
- **Estimate**: a value from AI or a rule of thumb. It is not verified.
- **Mock**: fixture data for tests.

## Context

Today a search returns made-up data. `MockResearchAgent.cs` uses a fixed list of places, fake `example.com` links, and costs from the list position. No AI or web search runs.

Goal: agents collect travel content, we store it and keep it current, and our own formula ranks destinations. Users are travellers from India.

## How to work: one tab for each cycle

A new tab has no memory of earlier chats. The repository carries the knowledge.

| Step | Rule |
| --- | --- |
| Where the plan lives | This file. `AGENTS.md` and `PROJECT_MEMORY.md` Section 0 point to it. |
| Start of a tab | Paste the start prompt below. |
| During the cycle | Do only that cycle. When the user names this document and a cycle, implement it. No separate approval for the cycle plan. Ask only for an unclear point, a paid call, or a commit. |
| End of a cycle | Update `PROJECT_MEMORY.md` Section 0 (state, next cycle, open points), `CYCLE_MEMORY.md` (changes, test results, limits), and the status column in the Cycles table of this file. |
| Git | Ask before each commit. Commit before you close the tab. |

Start prompt:

```
Read AGENTS.md, then docs/PROJECT_MEMORY.md Section 0, then docs/RESEARCH_PLAN.md.
Implement cycle R<number> only, then validate and report.
Ask before any paid API call and before any commit.
```

## Decisions

| Topic | Decision |
| --- | --- |
| Web search | Tavily, free plan (1,000 basic searches each month). No own scraper. |
| AI | OpenAI `gpt-6-luna`. Listed price: $0.10 input, $0.50 output per 1M tokens. |
| Countries | All Asian countries, India included. Leave out countries with a serious safety warning: `AF`, `IL`, `IQ`, `IR`, `KP`, `LB`, `MM`, `PK`, `PS`, `SY`, `YE` (decided 2026-12-13). |
| Top group (collected weekly) | `IN`, `TH`, `AE`, `MY`, `SG`, `VN`, `MV`, `LK`, `JP`, `ID`, `NP`. |
| Other countries | Collected when a user asks. The user waits. |
| Sources | Travel blogs and websites found by Tavily. Exclude `reddit.com`, `linkedin.com`, `youtube.com` (rules limit collection). |
| Stored data | Title, link, short text, dates, our notes. No full articles. No author names. |
| Old data | Delete items older than 180 days, only after a successful run. |
| Final score | C# formula. AI extracts facts and ratings only. |
| Travellers | The form asks for `1` to `20` travellers, default `1`. The budget covers all of them (decided 2026-12-13). |
| Preferences | A fixed list of 14 topics. No free typing (decided 2026-12-13). |
| Default mode | Mock. Live mode needs an explicit setting. Tests make no paid call. |
| UI edits | The assistant edits `C:\ProjectsETF\TravelAgent\TravelAgent` directly. |

## Services

```
UI -> Gateway -> Business Service --job--> Database Service
                                               ^
                                         Agent Service (new) -> External Gateway -> Tavily, OpenAI
```

| Service | Duty |
| --- | --- |
| Gateway | Public entry. No change. |
| Business Service | Public operations, request checks, country rules. Delegates work through jobs. |
| Agent Service (new, internal) | Workers, orchestration, tool harness, agents, collection, ranking. |
| Database Service | Storage and the work queue. |
| External Gateway | The only service that calls Tavily and OpenAI. |

Inside `src/CoupleTravel.AgentService`:

| Folder | Contents |
| --- | --- |
| `Workers/` | `ResearchWorker` (user jobs), `CollectionWorker` (weekly and manual runs) |
| `Orchestration/` | Order of steps |
| `Agents/` | `GatekeeperAgent`, `SearchPlannerAgent`, `NoteExtractorAgent` |
| `Collection/` | Search, remove repeats, save, delete old |
| `Ranking/` | Trend value and destination score (plain C#) |
| `Harness/` | Tools `web.search`, `llm.guard`, `llm.plan`, `llm.extract`, with limits |

## Gatekeeper

User free text reaches only the gatekeeper. It never reaches the planner, the note reader, or a search query.

| Layer | Rule |
| --- | --- |
| 1: code | Length, characters, no links, allowed country, fixed travel topics, fixed note shape and tags. A rejection is final. |
| 2: AI | Judges what passed layer 1: travel research only, no instructions to an AI. Returns `allowed` and a reason code. No tools. |

| Checked | When |
| --- | --- |
| User free text | Each search that has it |
| Planner questions | Once for each run |
| Page text | In batches, before the note reader |
| AI notes | Code only: the place must appear in the source text |

If OpenAI does not answer, reject. Searches of stored data with no free text still work. Log each rejection with a reason and job ID, never keys or full user text.

## Collection and search

| Planner step | Who |
| --- | --- |
| Load known places and past questions | Code |
| Ask fixed trend questions for travellers from India | Code |
| List the places, each with its link | AI (note reader) |
| Choose places by trend value (recent mentions against earlier ones, user searches) | Code |
| Write questions for what we do not know yet | AI (planner) |
| Check, remove repeats, search, save, record what was new | Code |

Tourism statistics: arrivals from India by country and month, with the source link, in a file updated by hand. They only move searches toward rising countries.

| Search case | Behaviour |
| --- | --- |
| Data newer than 30 days | Rank from stored data. |
| No data or older data | Collect that country first. The page asks the user to wait. |
| Two users ask for the same new country | One collection runs. Both wait. |
| User cancels or leaves | Collection finishes and is stored. |
| Budget used up, or too little content | A clear failure message. |

At most 2 of the 4 workers may serve jobs that need a new collection.

## Score

| Part | Weight | Source |
| --- | --- | --- |
| Budget | 25% | AI daily estimate x days, fixed currency rate table. Marked as estimate. |
| Romance | 25% | Average AI rating. Newer items count more. |
| Preferences | 20% | Match with stored tags, in code. |
| Season | 10% | Months in the notes, else `SeasonTable.cs`, else neutral. |
| Convenience | 10% | Neutral in the first version. |
| Confidence | 10% | Number of different websites that mention the place. |

## Limits

| Item | Limit |
| --- | --- |
| Weekly run | 100 searches in total (about 430 each month) |
| New country | 10 searches, at most 5 new countries each day |
| Tavily month | Stop at 1,000. The count is stored in the database. |
| AI | Stop a run at $0.50. Set a monthly budget in the OpenAI account. |

## Cycles

| Cycle | Work | Done when | Status |
| --- | --- | --- | --- |
| R0 | Documents only: update `ARCHITECTURE_SPEC.md`, `ARCHITECTURE.md`, `INTEGRATION_SPEC.md`, `AGENTS.md`, the skill file, and memory files. | The documents agree. | Done (2026-12-12) |
| R1 | Move the agents into Agent Service. Mock data, no behaviour change. | All tests and the compose smoke test pass with the same results. | Done (2026-12-12) |
| R2 | Gatekeeper, and structured output in the OpenAI adapter. | Attack examples are blocked in tests. | Done (2026-12-12) |
| R3 | Tavily in the External Gateway. | One live search returns real links. | Done (2026-12-12) |
| R4 | Storage, weekly collector with fixed questions, country list. | A run stores items. A failed run deletes nothing. | Done (2026-12-13) |
| R5 | Note reader and search planner. | Each note points to a stored item. Invented places are rejected. | Done (2026-12-13) |
| R6 | Ranking formula. Search reads stored data. | Same data and input give the same order. | Done (2026-12-13) |
| R7 | Research on demand and the wait screen. | A new country waits, then shows results. The next search is immediate. | Done (2026-12-13) |
| R8 | UI and data flags. | Real sources are not mock. Estimates are marked. | Not started |
| Later | Real flight and hotel prices, YouTube, Reddit, user votes, sign-in. | New plan. | Not started |

## Files by cycle

Paths are under `src/` unless stated.

| Cycle | Files |
| --- | --- |
| R1 | New `AgentService/`; move `BusinessService/Agents/`, `Services/ResearchWorker.cs`, worker, tool and ranking options; split `IDatabaseServiceClient`; move `ServiceClient` base to `libraries/CoupleTravel.Common`; `docker/agent.Dockerfile`, `compose.yaml`, `CoupleTravel.sln`, `setup.ps1`, CI; new test project for `HarnessTests`, `RankingTests`, `WorkerTests` |
| R2 | `AgentService/Agents/GatekeeperAgent`, `ExternalGateway/Providers/OpenAI/OpenAiProvider.cs`, `libraries/CoupleTravel.Contracts/External.cs`, `ResearchWorker` (error code `request_rejected`), UI error message |
| R3 | `ExternalGateway/Services/ProviderOptions.cs`, `Program.cs`, `appsettings.json`, new `Providers/WebSearch/TavilySearchProvider.cs`, `config/appsettings.ExternalGateway.example.json` |
| R4 | New `Contracts/Collection.cs`; `DatabaseService` context, one migration, new repository and controller; `AgentService` collector and `CollectionWorker`; `SeasonTable.cs`; country list in Business Service settings |
| R5 | `AgentService/Agents/SearchPlannerAgent`, `NoteExtractorAgent`, AI tools |
| R6 | New `StoredResearchAgent`, `DestinationRankingService.cs`, `.env.example` |
| R7 | Orchestrator, `ResearchWorker.cs`; UI `HttpResearchUpdates.ts` (poll each 2 seconds), `UIModules/Research/*` |
| R8 | `Contracts/Research.cs`, `docs/openapi.json`; UI `schema.d.ts` (`npm run api:generate`), `core/model/travel.ts`, `HttpTravelDiscoveryService.ts`, `UIModules/Rankings/*` |

Notes:
- R2 and R5: raise the 25, 30, and 35 second timeouts for AI calls only.
- R3: a plain `HttpClient`; turn errors into `ProviderFailure` so `ProviderExecutor` retries work.
- R6: the source ID comes from link and place (today: link only). Copy used sources into the job.

## Your actions

| Before | Action |
| --- | --- |
| R2 live test | Set an OpenAI monthly budget. The key is already in the local config file. |
| R3 | Create a free Tavily account. Put the key in `config/appsettings.ExternalGateway.local.json` as `WebSearch:ApiKey`. Never paste it in chat. |

## Open points

| Point | Decide before |
| --- | --- |
| Commercial or personal product (Tavily terms mention "internal business purposes") | Public release |
| General travel site (decided 2026-12-12): the romance score stays for now (user decision, 2026-12-13). Replacement for it and for couples wording. Stored places must then be read again. | Public release |

## Verification in each cycle

- Middle tier: build with zero warnings, `dotnet test`, `scripts/compose-smoke.ps1` in mock mode (4 destinations).
- Database tests: a disposable database only, never the Docker database.
- UI, when changed: `npm run typecheck`, `npm run lint`, `npm test`, `npm run build`.
- Live checks only after your approval.
