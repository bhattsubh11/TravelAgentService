# Project Architecture Specification

Purpose: this document defines the mandatory architecture rules for CoupleTravel AI across both repositories. Do not deviate from these rules without an approved update to this file and `docs/PROJECT_MEMORY.md`.
Status: **APPROVED (Cycle 0 baseline, updated by research cycles R0, R2, R4, R5, R6, and R7)**
Style: ASD-STE100 (Simplified Technical English).

## Document Map

| Document | Purpose |
| --- | --- |
| [`README.md`](../README.md) | Setup, configuration, API usage, build, and test commands. |
| [`ARCHITECTURE.md`](../ARCHITECTURE.md) | Detailed runtime design of the middle-tier services. |
| [`VALIDATION.md`](../VALIDATION.md) | Record of build, test, and smoke verification results. |
| [`docs/ARCHITECTURE_SPEC.md`](ARCHITECTURE_SPEC.md) | Mandatory architectural invariants across the UI and middle tier (this file). |
| [`docs/INTEGRATION_SPEC.md`](INTEGRATION_SPEC.md) | Operations, routes, payloads, and UI-to-middle-tier contract mapping. |
| [`docs/PROJECT_MEMORY.md`](PROJECT_MEMORY.md) | Product context, final decisions, and overall cycle status. |
| [`docs/CYCLE_MEMORY.md`](CYCLE_MEMORY.md) | Completed Cycle 0 work and step-by-step plan for Cycles 1 to 6. |
| [`docs/RESEARCH_PLAN.md`](RESEARCH_PLAN.md) | Approved plan for real research (Cycles R0 to R8). |
| [`.agents/skills/coupletravel-development/SKILL.md`](../.agents/skills/coupletravel-development/SKILL.md) | Agent workflow, lessons learned, and Windows build/test runbook. |

## Terms

- **UI**: the React, Vite, and TypeScript frontend in `C:\ProjectsETF\TravelAgent\TravelAgent`.
- **Middle tier**: the .NET 10 backend solution in `C:\ProjectsETF\TravelAgentService\TravelAgentService`. It has five services.
- **Gateway**: the YARP reverse proxy (`CoupleTravel.Gateway`) on port `8080`. It is the only public entry point.
- **Business Service**: the public operation, request check, and country rule service (`CoupleTravel.BusinessService`).
- **Agent Service**: the internal worker, orchestration, tool harness, agent, collection, and ranking service (`CoupleTravel.AgentService`).
- **Database Service**: the persistence and lease service (`CoupleTravel.DatabaseService`). It is the only service that talks to PostgreSQL.
- **External Gateway**: the outbound provider service (`CoupleTravel.ExternalGateway`). It is the only service that calls OpenAI or Tavily.
- **Operation**: one named action requested by the UI and executed by one `IOperationHandler<TInput, TOutput>`.
- **Job**: one persisted research request and its execution lifecycle.
- **Lease / Fencing token**: a time-bounded ownership lock (`LeaseExpiresAt`) and random UUID (`LeaseToken`) that prevent stale workers from overwriting job state.
- **Mock**: synthetic fixture data marked with `isMock: true`.
- **Agent**: a part that uses AI to do one job.
- **Collection run**: one pass that searches, stores, and cleans content for one or more countries.
- **Gatekeeper**: the agent that blocks input that is not travel research.
- **Note**: the facts that the AI reads from one content item about one place.
- **Estimate**: a value from AI or a rule of thumb. It is not verified.

---

## Rollout of the research design

This document states the target design. A rule with a cycle number applies from the end of that cycle. The current code is not a deviation before that cycle.

| Cycle | Rule that starts to apply |
| --- | --- |
| R1 | Five services. Agent Service owns workers, agents, the tool harness, and ranking. |
| R2 | Gatekeeper rules for user free text. Structured output from the OpenAI adapter. |
| R3 | Tavily adapter in the External Gateway. |
| R4 | Stored content, collection runs, safety-based country list. |
| R5 | Note reader and search planner. Gatekeeper checks of planner questions, page text, and AI notes. |
| R6 | Ranking from stored data. |
| R7 | Research on demand. |
| R8 | Data flags for real sources and estimates. |

---

## 1. End-to-End Topology

```mermaid
flowchart LR
    UI["UI (React MVVM :5173)"] --> G["Gateway (YARP :8080)"]
    G --> B["Business Service (:8081)"]
    B --> D["Database Service (:8082)"]
    A["Agent Service (internal)"] --> D
    D --> P[("PostgreSQL")]
    A --> E["External Gateway (:8083)"]
    E --> O["OpenAI SDK"]
    E --> S["Tavily"]
```

### Topology Rules

1. The UI MUST talk only to the Gateway (`VITE_API_BASE_URL`, default `http://localhost:8080`).
2. In Docker Compose, only the Gateway MUST publish a host port (`8080`). Internal services communicate over Docker DNS (`business-service`, `agent-service`, `database-service`, `external-gateway`, `postgres`).
3. Internal routes (`/internal/v1/...`) MUST NEVER be exposed in the Gateway route configuration.
4. The Business Service and the Agent Service MUST NOT call each other. The Business Service gives work to the Agent Service only through jobs in the Database Service.
5. The Agent Service MUST NOT have a Gateway route or a published host port.

---

## 2. Middle-Tier Service Ownership and Forbidden Dependencies

Each .NET executable is independently buildable and deployable. Services share only `CoupleTravel.Contracts` (DTOs) and `CoupleTravel.Common` (telemetry, error handling, OpenAPI defaults, correlation headers).

| Component | Owns | Forbidden Dependencies |
| --- | --- | --- |
| `CoupleTravel.Contracts` | Public and internal DTO records, enums, and data-annotation validation. | No EF Core, HTTP clients, ASP.NET controllers, or provider SDKs. |
| `CoupleTravel.Common` | JSON logging, `ProblemDetails` exception handler, correlation middleware, OpenAPI transformers, OpenTelemetry, `SafeRetry`. | No domain logic, EF Core, or provider SDKs. |
| `CoupleTravel.Gateway` | YARP routing allow-list, CORS policy, IP rate limiting (60 req/min), body size limit (64 KB), correlation ID forwarding. | No research logic, EF Core, database connection strings, or provider API keys. |
| `CoupleTravel.BusinessService` | Public controllers, `IOperationHandler` implementations, request checks, country rules, job creation and reads. | No EF Core / `Npgsql` references, no SQL, no OpenAI SDK, and no provider API keys. From R1: no workers, no agents, no External Gateway calls. |
| `CoupleTravel.AgentService` | Workers (`ResearchWorker`, `CollectionWorker`), `TravelAgentOrchestrator`, `AgentToolHarness`, agents, collection, trend values, deterministic `DestinationRankingService`. | No public routes, no EF Core / `Npgsql` references, no SQL, no provider SDKs, and no provider API keys. |
| `CoupleTravel.DatabaseService` | PostgreSQL connection, EF Core `TravelDbContext`, migrations, work queue, transactional job state transitions, row locks, leases, fencing tokens, stored content, monthly search count, and vector extension interfaces. | No LLM calls, no web search calls, and no public Gateway exposure. |
| `CoupleTravel.ExternalGateway` | Provider configuration/secrets, official OpenAI SDK adapter, web search adapters, provider timeouts, centralized retries, and outbound concurrency semaphores. | No EF Core, no job state, and no public Gateway exposure. |

---

## 3. Operation-Based Architecture Rules (Hybrid Model)

1. **One handler per operation:** Every UI-facing capability in Business Service MUST be implemented as an `IOperationHandler<TInput, TOutput>` in `src/CoupleTravel.BusinessService/Operations/` and registered through `AddOperations()`.
2. **Thin controllers:** Controllers MUST only:
   - Read HTTP path, body, and headers (`Idempotency-Key`, `X-Correlation-ID`).
   - Call the matching `IOperationHandler<TInput, TOutput>`.
   - Map `OperationValidationException` to `400 ValidationProblemDetails` and return the standard HTTP status code (`202`, `200`, `204`).
3. **Envelope readiness:** Handlers MUST NOT depend on `HttpContext`, `ControllerBase`, or route strings so a future `POST /api/v1/operations` envelope endpoint can invoke the exact same handlers without modification.
4. **Approved operations:**

| Operation | Handler | Public Route | Success Status |
| --- | --- | --- | --- |
| `StartResearch` | `StartResearchHandler` | `POST /api/v1/research/jobs` | `202 Accepted` |
| `GetJobStatus` | `GetJobStatusHandler` | `GET /api/v1/research/jobs/{jobId}` | `200 OK` |
| `GetResults` | `GetResultsHandler` | `GET /api/v1/research/jobs/{jobId}/results` | `200 OK` (`409` while incomplete) |
| `CancelResearch` | `CancelResearchHandler` | `POST /api/v1/research/jobs/{jobId}/cancel` | `204 No Content` |
| `ListCountries` | `ListCountriesHandler` | `GET /api/v1/countries` | `200 OK` |
| `CheckHealth` | ASP.NET HealthChecks | `GET /health` | `200 OK` |

---

## 4. Contract and OpenAPI Governance

1. `libraries/CoupleTravel.Contracts/Research.cs` is the single source of truth for request, status, and result payloads.
2. `docs/openapi.json` MUST be re-exported from Business Service whenever any contract or public route changes.
3. If a contract type uses a custom `JsonConverter<T>` (such as `ExplanationConverter`), `ServiceDefaults.AddOpenApi` MUST define its schema explicitly so `docs/openapi.json` never emits `{}`.
4. Backward compatibility for persisted JSONB rows MUST be preserved when evolving stored DTOs (for example, `DestinationScores.Season = 0.5` default and `ExplanationConverter` reading legacy plain strings).

---

## 5. Durable Execution, Lease, and Consistency Invariants

1. **No in-memory queue authority:** `POST /api/v1/research/jobs` MUST persist a `Queued` row in PostgreSQL before returning `202`.
2. **Idempotent creation:** Reusing an `Idempotency-Key` with the identical payload MUST return the existing job. Reusing it with a different payload MUST return `409 idempotency_key_reused`.
3. **Atomic claim:** Workers claim jobs via `FOR UPDATE SKIP LOCKED` on `Queued` jobs or active jobs whose `LeaseExpiresAt` has passed. Each claim increments `Attempt` and issues a fresh `LeaseToken`.
4. **Attempt bound:** A job abandoned 3 times (`Attempt >= 3` on claim) MUST transition to `Failed` with `errorCode = "attempt_limit"`.
5. **Fenced mutations:** Every heartbeat, stage transition, evidence write, and completion write MUST lock the job row and verify a non-terminal status, matching `LeaseToken`, and unexpired `LeaseExpiresAt`. Stale writes MUST fail with `409 lease_lost`.
6. **Terminal immutability:** `Completed`, `Failed`, and `Cancelled` are final. No operation or worker may move a terminal job to another state.
7. **Atomic completion:** Final results, `DestinationRankings` rows, citation verification against stored `SourceEvidence`, and `Completed` status MUST commit in a single database transaction.

---

## 6. Agent, Tool Harness, and Deterministic Ranking Invariants

The Agent Service holds these parts.

1. **Tool allow-list:** Agents MUST invoke tools only through `AgentToolHarness`. The harness enforces input validation, per-job invocation budgets (`MaxInvocationsPerJob`), per-job concurrency (`MaxParallelAgentsPerJob`), tool timeouts, and structured telemetry. No shell, filesystem, or arbitrary URL crawling tools are permitted.
   - The approved tools are `web.search`, `llm.guard`, `llm.plan`, and `llm.extract`. All four exist from R5.
   - The approved agents are `GatekeeperAgent`, `SearchPlannerAgent`, and `NoteExtractorAgent`.
2. **Deterministic arithmetic:** LLMs or agents may extract facts and score normalized components in `[0, 1]`, but final scores (`0..100`) MUST be calculated deterministically in C# by `DestinationRankingService`:
   - `SourceWeights` (5 values summing to `1.0`): Preference `0.40`, Quality `0.20`, Credibility `0.20`, Freshness `0.10`, Budget `0.10`.
   - `DestinationWeights` (6 values summing to `1.0`): Budget `0.25`, Romance `0.25`, Preferences `0.20`, Season `0.10`, Convenience `0.10`, Confidence `0.10`.
   - Tie-breaker: ascending ordinal destination `Name` (or `Url` for sources).
3. **Truthful mock disclosure:** Any synthetic candidate, source, cost, or season score MUST set `isMock: true` and include a clear mock limitation notice.
4. **Truthful estimate disclosure (from R8):** A real source MUST NOT be marked as mock. An estimate MUST be marked as an estimate.
5. **Source of each destination score part (from R6):**

| Part | Weight | Source |
| --- | --- | --- |
| Budget | 25% | AI daily estimate x days, with a fixed currency rate table. It is an estimate. |
| Romance | 25% | Average AI rating. Newer items count more. |
| Preferences | 20% | Match with stored tags, in code. |
| Season | 10% | Months in the notes, else `SeasonTable.cs`, else neutral. |
| Convenience | 10% | Neutral in the first version. |
| Confidence | 10% | Number of different websites that mention the place. |

---

### Stored research (from R6)

| Rule | Value |
| --- | --- |
| Setting | `Research:Mode` of the Agent Service: `Mock` (default) or `Stored`. In Compose, `RESEARCH_MODE`. |
| `Mock` | The fixture agent. No stored content is read. |
| `Stored` | Places come from stored notes. No web search and no AI call for the ranking. Mock items and notes never count. |
| Travellers | `travellers` is `1` to `20`, default `1`. The budget covers all travellers. |
| Preferences | Each value MUST be a fixed topic (`TravelTopics` in Contracts). The create route returns `400` for other text. |
| Cost | Median daily USD cost x days x travellers, then a fixed exchange rate (`CurrencyTable`). No travel from home. No rate or no cost gives a null cost. |
| Budget part | Budget divided by cost, at most 1. Neutral when the cost is null. |
| Romance part | Average AI rating. The weight of an item halves each 90 days, counted back from the newest stored date. |
| Preference part | Share of the requested topics that the notes of the place hold. |
| Season part | Months that at least half as many notes name as the most named month. Else `SeasonTable.cs`. |
| Confidence part | Different websites divided by 5, at most 1. |
| Destination | Keeps a place when its name, or a title or short text of one of its items, names the destination. |
| Size | At most 10 destinations, with at most 5 sources each. |
| Source ID | Hash of the link and the place. |
| No fitting place | The job fails with `too_little_content`. |
| Same data and input | The order and the scores MUST be the same. No clock value takes part. |

## 6A. Gatekeeper, Collection, and Cost Invariants

### Gatekeeper (from R2)

1. User free text MUST reach only the gatekeeper. It MUST NOT reach the planner, the note reader, or a search query.
2. Layer 1 is code. It checks length, characters, links, allowed country, fixed travel topics, and the fixed note shape and tags. A rejection is final.
3. Layer 2 is AI with no tools. It returns `allowed` and a reason code.
4. The gatekeeper checks user free text (each search that has it), planner questions (once for each run), and page text (in batches, before the note reader).
5. Code checks each AI note. The place MUST appear in the source text.
6. If OpenAI does not answer, reject. Searches of stored data with no free text still work.
7. Log each rejection with a reason and a job ID. Never log keys or full user text.
8. A search query uses only code-made place names and fixed travel topic words. It MUST NOT copy user text.
9. A preference that is exactly one fixed topic word is not free text. A request with no other text needs no AI call.

| Result | Job `errorCode` |
| --- | --- |
| Layer 1 or layer 2 rejects the text. | `request_rejected` |
| The AI does not give a usable answer. | `downstream_unavailable` |

Rules 1 to 3, 6, and 7 to 9 apply from R2. Rule 5 and the checks of planner questions and page text apply from R5.

### Notes and planner (from R5)

| Rule | Value |
| --- | --- |
| Note | One stored item, one place, travel topic tags, romance (0 to 1), daily cost in USD for one traveller, months. No free text from the AI. |
| Link to the source | Each note points to a stored item of the same country. Deleting the item deletes its notes. |
| Place check | The place MUST stand, as whole words, in the title or short text of its own item. |
| Read once | The note reader reads an item one time. A blocked item is not sent again. |
| Planner input | Country, checked place names, and past questions. Never user free text. |
| Planner output | A question MUST name the country or a listed place. A past question is not asked again. |
| No answer from AI | The step is skipped. The run fails with `ai_failed`, so nothing is deleted. |
| Mock model | It MUST NOT mark a real item as read. Its questions MUST NOT use live searches. |

### Collection (from R4)

| Rule | Value |
| --- | --- |
| Countries | All Asian countries, India included. Leave out `AF`, `IL`, `IQ`, `IR`, `KP`, `LB`, `MM`, `PK`, `PS`, `SY`, `YE` (safety). |
| Weekly group | `IN`, `TH`, `AE`, `MY`, `SG`, `VN`, `MV`, `LK`, `JP`, `ID`, `NP`. |
| Other countries | Collect when a user asks. |
| Excluded sites | `reddit.com`, `linkedin.com`, `youtube.com`. |
| Stored data | Title, link, short text, dates, our notes. No full articles. No author names. |
| Old data | Delete items not collected for 180 days, only after a successful run. A run with mock data only deletes mock items only. |
| Successful run | All searches succeed, and each country of the run has content. |
| Weekly schedule | At most one weekly run in 7 days. A failed run also counts. The schedule is off by default. |
| One run | Only one collection run is active at a time. A token and a lease fence its writes. |
| Manual run | Internal route of the Agent Service. No public route. |
| Fresh data | A real note on a real item that a search found in the last 30 days. Such data needs no new collection. |

### Research on demand (from R7)

| Rule | Value |
| --- | --- |
| Mode | `Stored` only. `Mock` reads no stored content and never waits. |
| Order | The gatekeeper runs first. A rejected request starts no collection. |
| Job status | A job that waits has the status `WaitingForCollection`. |
| Same new country | One collection runs. All jobs that need it wait. |
| One run for each country | A country has at most one active run. On-demand runs of different countries can run at the same time. A weekly or manual run waits for all runs. |
| Workers | A waiting job does not hold a worker slot. At most 2 collections of research jobs run at the same time. |
| Job time | A wait has its own limit of 900 seconds. The job limit of 300 seconds starts again after the wait. |
| User cancel | The collection finishes and is stored. |
| One attempt | One on-demand run for each country in 24 hours, also after a failure. An abandoned run does not count here. |
| Daily limit | At most 5 on-demand runs in one UTC day. |
| Old data, no refresh | The job ranks the old content and adds a warning. |
| Deletion | An on-demand run deletes old items of its own country only. |

| Result with no stored content | Job `errorCode` |
| --- | --- |
| The monthly search count is used up. | `search_budget` |
| The daily limit is used up. | `new_country_limit` |
| The collection finds too little, or the country had its attempt. | `too_little_content` |
| The collection fails for another reason. | `collection_failed` |

### Cost limits (AI from R2, search from R4)

| Item | Limit |
| --- | --- |
| Weekly run | 100 searches in total |
| New country | 10 searches, at most 5 new countries each day |
| Tavily month | Stop at 1,000. The Database Service stores the count. |
| AI | Stop a run at $0.50. The Agent Service counts tokens at the listed prices (`Ai` settings). |

Each web search reserves one unit of the monthly count first. This includes searches of research jobs. A mock search gives the unit back.

The default mode is mock. Live mode needs an explicit setting. Tests MUST NOT make a paid call.

---

## 7. UI MVVM Architecture Invariants (`C:\ProjectsETF\TravelAgent\TravelAgent`)

1. **Feature-module isolation:** Each UI module (`Discovery`, `Research`, `Rankings`, and future modules) under `src/UIModules/<Module>` MUST export only its `FeatureModule` (`{ id, routes }`) from `index.ts`. Cross-module deep imports are forbidden.
2. **MVVM layer direction:**
   - `Views` and `Components` render UI and forward events; they MUST NOT call `fetch` or calculate rankings.
   - `ViewModels` manage presentation/form state, TanStack Query calls, polling subscriptions, and navigation through injected interfaces from `src/core/application/contracts.ts`.
   - `Models` hold pure TypeScript types and rules with zero React imports.
3. **Infrastructure boundary:** Concrete HTTP clients and polling adapters (`HttpTravelDiscoveryService`, `HttpResearchUpdates`) MUST live under `src/infrastructure/` and be wired only in `src/app/providers/composition.ts`.

---

## 8. Security and Extension Boundaries

1. **Secrets:** Model keys (`OpenAI:ApiKey`) and search keys (`WebSearch:ApiKey`) exist only in External Gateway local config, mounted secrets, or environment variables. Connection strings exist only in Database Service. Secrets MUST NEVER be committed, returned in responses, or written to logs.
2. **Sanitized errors:** Public error responses MUST use `ProblemDetails` or `ValidationProblemDetails` with stable error codes and `correlationId`, never raw stack traces or upstream SDK exception messages.
3. **Where future extensions go:**
   - Authentication & rate policies → Gateway + job ownership check in Business Service.
   - Live search, pricing, weather, or image providers → External Gateway adapters.
   - Semantic discovery, ranking, or image agents → Agent Service ports (`IResearchAgent`, `IRankingAgent`) calling `IExternalGatewayClient`.
   - `pgvector` embeddings and vector search → Database Service (`IVectorStore`, `IEmbeddingRepository`, `ISemanticSearchService`).
