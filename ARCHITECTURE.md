# CoupleTravel AI Middle-Tier Architecture

Purpose: runtime architecture reference for the .NET 10 middle-tier services. Sections 1 to 7 describe the code that runs now (five services). Section 8 describes the approved research design that is not yet built. For mandatory cross-repository architectural invariants, see [`docs/ARCHITECTURE_SPEC.md`](docs/ARCHITECTURE_SPEC.md).
Style: ASD-STE100 (Simplified Technical English).

## Document Map

| Document | Purpose |
| --- | --- |
| [`README.md`](README.md) | Setup, configuration, API usage, build, and test commands. |
| [`ARCHITECTURE.md`](ARCHITECTURE.md) | Runtime design of the middle-tier services (this file). |
| [`VALIDATION.md`](VALIDATION.md) | Verification results and environment limits. |
| [`docs/ARCHITECTURE_SPEC.md`](docs/ARCHITECTURE_SPEC.md) | Mandatory architectural invariants across the UI and middle tier. |
| [`docs/INTEGRATION_SPEC.md`](docs/INTEGRATION_SPEC.md) | Operations, routes, payloads, and UI-to-middle-tier contract mapping. |
| [`docs/PROJECT_MEMORY.md`](docs/PROJECT_MEMORY.md) | Product context, final decisions, and overall cycle status. |
| [`docs/CYCLE_MEMORY.md`](docs/CYCLE_MEMORY.md) | Completed Cycle 0 record and step-by-step plan for Cycles 1 to 6. |
| [`docs/RESEARCH_PLAN.md`](docs/RESEARCH_PLAN.md) | Approved plan for real research (Cycles R0 to R8). |

---

## 1. Service Boundaries

```mermaid
flowchart LR
    UI["React UI (:5173)"] --> G["Gateway / YARP (:8080)"]
    G --> B["Business Service (:8081)"]
    B --> D["Database Service (:8082)"]
    A["Agent Service (internal)"] --> D
    D --> P[("PostgreSQL")]
    A --> E["External Gateway (:8083)"]
    E --> O["Official OpenAI SDK"]
    E --> S["Mock Search Provider / Future Providers"]
```

This repository contains five independently deployable ASP.NET Core services, two shared class libraries (`CoupleTravel.Contracts` and `CoupleTravel.Common`), and five xUnit test projects. Services communicate over HTTP using shared DTO records. No service references another service's EF Core entities or internal classes.

- **Gateway** owns public routing, CORS policy, IP rate limiting, correlation IDs, request size limits, and downstream timeouts. It forwards only allow-listed routes (`/api/v1/research/{**catch-all}`, `/api/v1/countries`, `/api/v1/openapi.json`) and exposes `/health`. It contains no domain logic, database clients, or provider credentials.
- **Business Service** owns public controllers, operation handlers (`IOperationHandler<TInput, TOutput>`), request checks, and country rules. It talks only to Database Service. It gives work to Agent Service through jobs.
- **Agent Service** is internal. It owns background worker loops, content collection, research and ranking agents, `AgentToolHarness`, and deterministic score arithmetic. It claims jobs from Database Service and calls External Gateway. It has no Gateway route and no published host port.
- **Database Service** exclusively owns PostgreSQL, EF Core (`TravelDbContext`), migrations, transactional state changes, row locks, leases, fencing tokens, evidence, candidates, rankings, stored content, collection runs, and the monthly search count. Each HTTP request uses its own scoped `DbContext`.
- **External Gateway** exclusively owns provider secrets, the official OpenAI SDK adapter, web search adapters, provider timeouts, centralized retries, and outbound concurrency semaphores. Upstream SDK types stay private inside External Gateway.

---

## 2. Operation-Based Dispatch (Hybrid Design)

Business Service implements a hybrid operation architecture:
1. Each public action has one dedicated `IOperationHandler<TInput, TOutput>` in `src/CoupleTravel.BusinessService/Operations/Operations.cs`:
   - `StartResearchHandler` (checks `request.Country` against `Countries:Collectable` and creates the job)
   - `GetJobStatusHandler`
   - `GetResultsHandler`
   - `CancelResearchHandler`
   - `ListCountriesHandler`
2. `ResearchController` and `CountriesController` are thin HTTP doors. They parse headers (`Idempotency-Key`), invoke the matching handler, convert `OperationValidationException` into `400 ValidationProblemDetails`, and return HTTP status codes (`202`, `200`, `204`).
3. Because handlers have zero dependency on `ControllerBase` or `HttpContext`, a single envelope endpoint (`POST /api/v1/operations`) can be added later without changing any handler.

---

## 3. Durable Execution and Lease Consistency

1. **Create:** `StartResearchHandler` validates input and persists a `Queued` job row before Business Service returns `202`. A unique `IdempotencyKey` index handles retries; reusing a key with a different payload returns `409 idempotency_key_reused`.
2. **Worker loops:** `ResearchWorker` runs a fixed number of asynchronous loops (`MaxConcurrentResearchJobs`). Each loop claims one job from Database Service before starting work.
3. **Atomic claim:** Database Service claims a job inside a PostgreSQL transaction with `FOR UPDATE SKIP LOCKED`. Eligible rows are `Queued` jobs or non-terminal jobs with `LeaseExpiresAt <= Now`. Claiming increments `Attempt`, sets `LeaseExpiresAt`, and issues a new random `LeaseToken` (fencing token).
4. **Fenced writes:** Every lease renewal, stage transition, evidence upload, and completion request locks the job row (`FOR UPDATE`) and checks that the status is non-terminal, `LeaseToken` matches, and `LeaseExpiresAt > Now`.
5. **Cancellation:** `CancelResearch` locks the job row, transitions to `Cancelled`, and clears `LeaseToken` and `LeaseExpiresAt`. An active worker detects lease loss on its next write or heartbeat and aborts work. `Completed`, `Failed`, and `Cancelled` are final states.
6. **Atomic completion:** `CompleteAsync` verifies that every cited source matches persisted `SourceEvidence`, writes `DestinationRankings`, stores `ResultsJson`, and sets `Completed` in one transaction. Incomplete jobs return `409 results_not_ready` on `/results`.
7. **Crash recovery:** If a worker process crashes, its lease expires. Another worker claims the job on attempt `N + 1` and restarts from `PreparingResearch`. Prior attempt rows remain in `ResearchJobStages` for auditability. Evidence rows are replaced idempotently at `EvaluatingSources`. Fencing rejects late writes from the old worker.
8. **Attempt limit:** If a job reaches 3 abandoned attempts (`Attempt >= 3` on claim), Database Service marks it `Failed` with `errorCode = "attempt_limit"`.

Normal stage progression:

```mermaid
stateDiagram-v2
    [*] --> Queued
    Queued --> PreparingResearch: atomic claim
    PreparingResearch --> DiscoveringDestinations
    PreparingResearch --> WaitingForCollection: no recent content
    WaitingForCollection --> DiscoveringDestinations
    DiscoveringDestinations --> CollectingSources
    CollectingSources --> EvaluatingSources
    EvaluatingSources --> RankingDestinations
    RankingDestinations --> Completed: atomic results transaction
    Queued --> Cancelled
    CollectingSources --> Cancelled
    CollectingSources --> Failed
```

`Failed` and `Cancelled` can be reached from any non-terminal state. Lease expiry recovery is the sole rule that moves an active non-terminal state back to `PreparingResearch`.

---

## 4. Agents, Tool Harness, and Deterministic Ranking

### 4.1 Ports and Agents

- `ITravelAgentOrchestrator` runs the sequential workflow stages.
- `IGatekeeperAgent` checks the request before research starts (Section 4.2A).
- `IResearchAgent` discovers places and collects source evidence in bounded parallel branches (`MaxParallelDestinationsPerJob`). Each `Place` has a display `Name` and a `SearchName`.
- `IRankingAgent` ranks sources and builds ranked destination results.
- `IDestinationRankingService` calculates deterministic weighted scores in C#.

### 4.2 Mock Research and Season Fixture

- When `request.Destination` is omitted, `MockResearchAgent` discovers whole-country fixture destinations for `ID`, `TH`, `VN`, `JP`, and `SG`. When `Destination` contains `"bali"`, it returns `Ubud`, `Uluwatu`, `Nusa Dua`, and `Sidemen`; otherwise it generates three regional fixtures.
- `MockResearchAgent` calls `web.search` through `AgentToolHarness`, keeps valid `http`/`https` URLs, strips URL fragments, deduplicates sources by SHA-256 GUID, and computes a season score via `SeasonTable.Score(request.Country, request.DepartureDate)` (`0.9` best month, `0.6` adjacent month, `0.3` off-season, `0.5` neutral when `DepartureDate` is null).
- A search query holds the `SearchName` and fixed topic words from `TravelTopics`. It never holds user free text. For an unknown `Destination`, the `SearchName` uses the country code.
- If all branches fail or produce zero candidates, the job fails with `no_supported_destinations`.

### 4.2B Stored Research

With `Research:Mode=Stored`, `StoredResearchAgent` replaces `MockResearchAgent`. It reads `GET internal/v1/collection/content/{country}` of the Database Service. It groups the notes by place and scores each place with `PlaceScores`. It makes no search and no AI call. The formulas are in `docs/ARCHITECTURE_SPEC.md` Section 6.

### 4.2C Research on Demand

With `Research:Mode=Stored`, `StoredCountryData` runs after the gatekeeper. It asks the Database Service for the state of the country (`POST internal/v1/collection/country-data`).

| State | Action |
| --- | --- |
| `Fresh` | Rank from stored content. |
| `Start` or `Running` | Set `WaitingForCollection`. Wait for `CountryCollections`. |
| `Recent`, `DailyLimit`, `SearchBudget` | Rank old content with a warning. With no content, fail the job. |

`CountryCollections` holds one task for each country. At most `MaxNewCountryRuns` collections run at the same time. A collection does not stop when its job ends. A waiting job gives its worker slot back.

### 4.2A Gatekeeper

`GatekeeperAgent` runs in the `PreparingResearch` stage. It is the only agent that reads `destination`, `origin`, and `preferences` as text.

| Layer | Work |
| --- | --- |
| 1: code | Length, allowed characters, no links, country code shape. The Business Service checks the country allow-list. |
| 2: AI | Tool `llm.guard`. Structured output `{ allowed, reason }`. The user text is data. The model gets no tools. |

| Result | Job `errorCode` |
| --- | --- |
| A layer rejects the text. | `request_rejected` |
| The AI does not give a usable answer. | `downstream_unavailable` |

If all preferences are fixed topic words, and `destination` and `origin` are empty, there is no AI call. In mock mode the AI layer allows all text, so only layer 1 blocks input.

### 4.3 Tool Harness

`AgentToolHarness` registers typed `IAgentTool` implementations, validates inputs, enforces a per-job atomic budget (`MaxInvocationsPerJob`) and semaphore (`MaxParallelAgentsPerJob`), applies tool timeouts, rejects empty outputs, and records OpenTelemetry spans and metrics. No shell, filesystem, or arbitrary web-crawling tools exist.

### 4.4 Deterministic Ranking Weights and Explanations

All score components are finite numbers clamped to `[0, 1]`. Final scores are weighted sums multiplied by `100` and rounded to 4 decimal places. `NaN`, infinite numbers, or weights that do not sum to `1.0` are rejected. Ties break by ascending ordinal destination `Name` (or `Url` for sources).

| Source Component | Default Weight |
| --- | ---: |
| Preference relevance | `40%` (`0.40`) |
| Information quality | `20%` (`0.20`) |
| Credibility | `20%` (`0.20`) |
| Freshness | `10%` (`0.10`) |
| Budget relevance | `10%` (`0.10`) |

| Destination Component | Default Weight |
| --- | ---: |
| Budget fit (`budget`) | `25%` (`0.25`) |
| Romantic suitability (`romance`) | `25%` (`0.25`) |
| Activities and preferences (`preferences`) | `20%` (`0.20`) |
| Season (`season`) | `10%` (`0.10`) |
| Travel convenience (`convenience`) | `10%` (`0.10`) |
| Evidence confidence (`confidence`) | `10%` (`0.10`) |

Each `RankedDestination` carries a structured `Explanation(Summary, Highlights, Limitations)`. `ExplanationConverter` reads legacy plain-string JSON values so older database rows remain readable. Stored results set `isMock: false` and state that costs and ratings are estimates. Mock results set `isMock: true` and clearly state that costs, scores, season tables, and `example.com` URLs are synthetic.

### 4.5 Microsoft Agent Framework Decision

The current workflow uses deterministic asynchronous C# with durable checkpoints and leases owned by Database Service. `Microsoft.Agents.AI` is not installed for mock execution because model-driven graph decisions are unnecessary today and a second checkpoint store would duplicate Database Service ownership. When live semantic discovery and ranking are added, implement a new `IResearchAgent` / `IRankingAgent` (or Agent Framework executor behind those interfaces) that calls `IExternalGatewayClient`, keeps `AgentToolHarness` as the tool allow-list, and retains `DestinationRankingService` for final arithmetic.

---

## 5. Persistence Schema

EF Core migrations `InitialCreate` and `StoredContent` create these PostgreSQL tables:
- `ResearchJobs` (id, unique `IdempotencyKey`, `RequestJson`, `Status`, `Attempt`, `WorkerId`, `LeaseToken`, `LeaseExpiresAt`, `ErrorCode`, `ResultsJson`, `CorrelationId`, timestamps)
- `ResearchJobStages` (stage history per attempt, FK cascade delete)
- `SourceEvidence` (composite key `(JobId, SourceId)`, JSONB snapshot)
- `CandidateDestinations` (composite key `(JobId, Name)`, JSONB snapshot)
- `DestinationRankings` (composite key `(JobId, Rank)`, JSONB snapshot)
- `ContentItems` (country, link, title, short text, question, dates, `IsMock`; unique `(Country, UrlKey)`)
- `CollectionRuns` (trigger, status, lease token, counts, error code)
- `SearchUsage` (one search count for each month)

Indexes cover unique `IdempotencyKey` and `(Status, LeaseExpiresAt, CreatedAt)` for claim polling. `IVectorStore`, `IEmbeddingRepository`, and `ISemanticSearchService` live inside Database Service as extension ports for future `pgvector` support without changing public contracts.

---

## 6. Concurrency, Cancellation, and Retries

| Configuration Section | Setting | Default |
| --- | --- | ---: |
| `Concurrency:AgentService` | `MaxConcurrentResearchJobs` | `4` |
| `Concurrency:AgentService` | `MaxParallelAgentsPerJob` | `3` |
| `Concurrency:AgentService` | `MaxParallelDestinationsPerJob` | `4` |
| `Concurrency:DatabaseService` | `MaxConcurrentOperations` | `20` |
| `Concurrency:ExternalGateway` | `MaxConcurrentOpenAIRequests` | `3` |
| `Concurrency:ExternalGateway` | `MaxConcurrentWebSearchRequests` | `5` |
| `Worker` | `LeaseSeconds` / `RenewSeconds` | `60` / `15` |
| `Worker` | `JobTimeoutSeconds` / `PollMilliseconds` | `300` / `1000` |
| `Worker` | `CollectionWaitSeconds` | `900` |
| `Tools` | `TimeoutSeconds` / `MaxInvocationsPerJob` | `30` / `100` |
| `Tools` | `AiTimeoutSeconds` | `70` |
| `ProviderPolicy` | `TimeoutSeconds` / `MaxRetries` / `MaxRetryDelaySeconds` | `25` / `2` / `10` |
| `ProviderPolicy` | `OpenAITimeoutSeconds` | `60` |
| `Collection` (Agent Service) | `Enabled` / `CheckMinutes` | `false` / `60` |
| `Collection` (Agent Service) | `MaxSearchesPerRun` / `ResultsPerSearch` | `100` / `10` |
| `Collection` (Database Service) | `RetentionDays` / `WeeklyIntervalDays` | `180` / `7` |
| `Collection` (Database Service) | `RunLeaseSeconds` / `MonthlySearchLimit` | `300` / `1000` |
| `Collection` (Agent Service) | `MaxSearchesPerNewCountry` / `MaxNewCountryRuns` | `10` / `2` |
| `Collection` (Database Service) | `FreshDays` / `DailyNewCountryLimit` / `OnDemandRetryHours` | `30` / `5` / `24` |

- Startup validation requires `RenewSeconds * 2 < LeaseSeconds`, valid ranking weight arrays, and unique two-letter uppercase codes in `Countries:Collectable`.
- Internal HTTP reads and idempotent writes use `SafeRetry` (up to 2 retries with exponential backoff and jitter on connection failures or `502`/`503`/`504`). Job claims are never retried automatically.
- External Gateway disables the OpenAI SDK's built-in retries and centralizes retry policy: OpenAI retries only explicit `429` responses (honoring `Retry-After` up to `MaxRetryDelaySeconds`), never ambiguous `5xx` generation responses.
- Concurrency limits are **per container instance**, not fleet-wide quotas.

---

## 7. Security, Observability, and Extension Points

- **Containers:** Compose runs six containers on `coupletravel-network`. Multi-stage Dockerfiles run APIs as non-root users. Only Gateway binds host port `8080`.
- **Secrets & errors:** Provider keys stay inside External Gateway. Database credentials stay inside Database Service. `ApiExceptionHandler` returns sanitized `ProblemDetails` codes with `correlationId` and never leaks raw exception messages or configuration.
- **Observability:** Structured JSON logs include `CorrelationId` and `JobId`. OpenTelemetry traces and metrics use source/meter `CoupleTravel` and export via `OTEL_EXPORTER_OTLP_ENDPOINT` when configured.
- **Authentication:** Not yet enabled. Before Internet exposure, add Gateway authentication, Business Service job-ownership checks, service-to-service authentication, and ingress TLS (tracked for Cycle 7).

---

## 8. Planned Design: Real Research (not yet built)

This section comes from [`docs/RESEARCH_PLAN.md`](docs/RESEARCH_PLAN.md). The mandatory rules are in [`docs/ARCHITECTURE_SPEC.md`](docs/ARCHITECTURE_SPEC.md).

### 8.1 Services

R1 built the five services. R3 added the Tavily search adapter. The default search stays mock (`WebSearch:Mode`).

```mermaid
flowchart LR
    UI["React UI"] --> G["Gateway"]
    G --> B["Business Service"]
    B -- job --> D["Database Service"]
    A["Agent Service"] -- claim --> D
    D --> P[("PostgreSQL")]
    A --> E["External Gateway"]
    E --> T["Tavily"]
    E --> O["OpenAI"]
```

| Service | Duty |
| --- | --- |
| Gateway | Public entry. No change. |
| Business Service | Public operations, request checks, country rules. Delegates work through jobs. |
| Agent Service (new, internal) | Workers, orchestration, tool harness, agents, collection, ranking. |
| Database Service | Storage and the work queue. |
| External Gateway | The only service that calls Tavily and OpenAI. |

### 8.2 Folders in `src/CoupleTravel.AgentService`

R1 built `Workers/`, `Orchestration/`, `Agents/`, `Ranking/`, and `Harness/`. `Clients/` holds the internal HTTP clients. `Application/` holds ports and options. R4 built `Collection/`, `CollectionWorker`, and the manual run route. R5 built the planner and the note reader.

| Folder | Contents |
| --- | --- |
| `Workers/` | `ResearchWorker` (user jobs), `CollectionWorker` (weekly and manual runs) |
| `Orchestration/` | Order of steps |
| `Agents/` | `GatekeeperAgent`, `SearchPlannerAgent`, `NoteExtractorAgent` |
| `Collection/` | Search, remove repeats, save, delete old |
| `Ranking/` | Trend value and destination score (plain C#) |
| `Harness/` | Tools `web.search`, `llm.guard`, `llm.plan`, `llm.extract`, with limits |

### 8.3 Collection run

A run does these steps:

| Step | Who |
| --- | --- |
| 1. Start a run in the Database Service. It refuses a second active run, and a weekly run that is not due. | Code |
| 2. Ask five fixed questions for each country. Reserve one unit of the monthly count for each search. | Code |
| 3. Remove repeats and feed pages. Save the items and the question. | Code |
| 4. Check the page text of the unread items, in batches of at most 8. | AI (`llm.guard`) |
| 5. Read the places. Drop a place that its item does not name. Save the notes. | AI (`llm.extract`), code |
| 6. Load known places and past questions. Choose at most 5 places by trend value. | Code |
| 7. Write at most 4 questions for each country. | AI (`llm.plan`) |
| 8. Check all questions once. Search them. The run limit is `100` searches. | Code, AI (`llm.guard`) |
| 9. Do steps 4 and 5 for the new items. | AI, code |
| 10. Finish the run with its AI cost. After success, the Database Service deletes old items and their notes. | Code |

Trend value = mentions of the last 30 days + growth against earlier mentions + user searches (at most 5).

An AI call is not made when its worst-case cost passes `$0.50` for the run. Three failed AI steps in a row end the AI steps.

A hand-updated file holds arrivals from India by country and month, with the source link. It only moves searches toward rising countries.

AI calls take more time than mock calls. R2 set longer limits for AI calls only: provider `60`, tool `70`, and Agent Service HTTP client `80` seconds. Search keeps the `25` and `30` second limits.
