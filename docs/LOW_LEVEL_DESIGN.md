# Low-Level Design

Purpose: this file shows how the code works, from the browser to the providers. It gives the classes, routes, tables, data flows, and limits.
Status: describes the code after research cycle R7 (2026-12-13).
Style: ASD-STE100 (Simplified Technical English).
Related files: [`ARCHITECTURE_SPEC.md`](ARCHITECTURE_SPEC.md) (rules), [`INTEGRATION_SPEC.md`](INTEGRATION_SPEC.md) (public contract), [`RESEARCH_PLAN.md`](RESEARCH_PLAN.md), [`PROJECT_MEMORY.md`](PROJECT_MEMORY.md), [`openapi.json`](openapi.json).

If this file and the code differ, the code is correct. If this file and `ARCHITECTURE_SPEC.md` differ on a rule, the specification is correct.

## Terms

- **Job**: one research request and its state.
- **Collection run**: one pass that searches, stores, and reads content for one or more countries.
- **On-demand run**: a collection run that a job causes.
- **Item**: one stored search result (title, link, short text, dates).
- **Note**: the facts that the AI reads from one item about one place.
- **Lease**: a time-limited ownership of a job or a run, with a random token.
- **Gatekeeper**: the agent that blocks input that is not travel research.

## 1. System view

```mermaid
flowchart LR
    Browser["Browser<br/>React UI :5173"]
    subgraph Compose["Docker Compose network"]
        GW["Gateway :8080<br/>YARP, CORS, rate limit"]
        BS["Business Service<br/>operations"]
        AS["Agent Service<br/>workers, agents, ranking"]
        DS["Database Service<br/>EF Core, leases"]
        EG["External Gateway<br/>keys, retries"]
        PG[("PostgreSQL")]
    end
    OAI["OpenAI"]
    TAV["Tavily"]
    Browser -->|public REST| GW
    GW --> BS
    BS -->|create, read, cancel job| DS
    AS -->|claim job, store content| DS
    AS -->|search, generate| EG
    DS --> PG
    EG --> OAI
    EG --> TAV
```

Only the Gateway publishes a host port. The Business Service and the Agent Service do not call each other. The job row in PostgreSQL connects them.

## 2. Repositories and projects

| Path | Contents |
| --- | --- |
| `libraries/CoupleTravel.Contracts` | DTOs: `Research.cs` (public), `Collection.cs`, `Content.cs`, `External.cs` (internal), `TravelTopics.cs` |
| `libraries/CoupleTravel.Common` | `ServiceDefaults`, `ServiceClient`, `ApiException`, `Telemetry`, `SafeRetry` |
| `src/CoupleTravel.Gateway` | `Program.cs`, routes in `appsettings.json` |
| `src/CoupleTravel.BusinessService` | `Controllers/ResearchController.cs`, `Operations/Operations.cs`, `Services/ServiceClients.cs` |
| `src/CoupleTravel.AgentService` | `Workers/`, `Orchestration/`, `Agents/`, `Collection/`, `Ranking/`, `Harness/`, `Clients/` |
| `src/CoupleTravel.DatabaseService` | `Controllers/`, `Repositories/`, `Persistence/TravelDbContext.cs` |
| `src/CoupleTravel.ExternalGateway` | `Controllers/ProvidersController.cs`, `Providers/`, `Services/` |
| `tests/` | One test project for each service |
| `C:\ProjectsETF\TravelAgent\TravelAgent` | The UI (a separate Git repository) |

## 3. UI

### 3.1 Layers

```mermaid
flowchart TB
    subgraph Modules["UIModules"]
        V["Views and Components"] --> VM["ViewModels<br/>TanStack Query"]
        VM --> UC["Services<br/>use cases"]
        VM --> M["Models<br/>pure TypeScript"]
    end
    UC --> C["core/application/contracts.ts<br/>TravelDiscoveryService, ResearchUpdates"]
    I["infrastructure/services<br/>HttpTravelDiscoveryService<br/>HttpResearchUpdates"] -.implements.-> C
    I --> H["infrastructure/api/httpClient.ts<br/>schema.d.ts"]
    W["app/providers/composition.ts"] -->|wires| I
```

| Module | Route | Main files |
| --- | --- | --- |
| Discovery | `/` | `Components/SearchForm.tsx`, `ViewModels/useDiscoveryViewModel.ts` |
| Research | `research/:jobId` | `Views/ResearchPage.tsx`, `ViewModels/useResearchViewModel.ts`, `Models/research.ts` |
| Rankings | `rankings/:jobId` | `Views/RankingsPage.tsx`, `ViewModels/useRankingsViewModel.ts` |

### 3.2 Behaviour

| Topic | Code |
| --- | --- |
| Idempotency | `HttpTravelDiscoveryService.startResearch` keeps one key for one unchanged request until it succeeds. |
| Polling | `HttpResearchUpdates`: each 2 seconds. On `429`, network error, or `5xx` the delay doubles, to 30 seconds. It stops after 8 failures. |
| State after refresh | The job ID is in the URL. The page reads the job again. The browser stores nothing. |
| `409` on results | `getRankedResults` returns `null`. It is not a failure. |
| Error text | `failureMessage(errorCode)` in `Research/Models/research.ts`. |
| Country name | `shared/lib/useCountryName.ts` reads the `countries` query. |
| API types | `npm run api:generate` builds `schema.d.ts` from `docs/openapi.json`. |

## 4. Public API

| Route | Handler | Success |
| --- | --- | --- |
| `POST /api/v1/research/jobs` | `StartResearchHandler` | `202 JobAccepted` |
| `GET /api/v1/research/jobs/{jobId}` | `GetJobStatusHandler` | `200 JobView` |
| `GET /api/v1/research/jobs/{jobId}/results` | `GetResultsHandler` | `200 ResearchResults` |
| `POST /api/v1/research/jobs/{jobId}/cancel` | `CancelResearchHandler` | `204` |
| `GET /api/v1/countries` | `ListCountriesHandler` | `200 CountryInfo[]` |

| Gateway rule | Value |
| --- | --- |
| Rate limit | 60 requests each minute for each IP |
| Body size | 64 KB |
| CORS origin | `http://localhost:5173` |

`ResearchRequest` fields: `country`, `destination?`, `budget`, `currency`, `durationDays`, `travellers`, `departureDate?`, `origin?`, `preferences[]`. Preferences are fixed topics.

## 5. Data flow: one search

```mermaid
sequenceDiagram
    participant U as UI
    participant B as Business Service
    participant D as Database Service
    participant W as ResearchWorker
    participant O as Orchestrator
    participant C as CountryCollections
    U->>B: POST research jobs
    B->>D: create job (Queued)
    B-->>U: 202 jobId
    W->>D: claim (every 1 s)
    D-->>W: JobLease
    W->>O: ExecuteAsync(lease)
    O->>O: GatekeeperAgent.CheckAsync
    O->>D: country state (peek)
    alt no recent content
        O->>D: status WaitingForCollection
        O->>C: CollectAsync(country)
        Note over W,C: the job gives its worker slot back
        C-->>O: null or error code
    end
    O->>D: status DiscoveringDestinations
    O->>O: research.DiscoverAsync and CollectAsync
    O->>O: ranking.RankSources
    O->>D: save evidence
    O->>O: ranking.RankDestinations
    O->>D: complete (results and status in one transaction)
    U->>B: GET job (every 2 s)
    U->>B: GET results
```

### 5.1 Job states

```mermaid
stateDiagram-v2
    [*] --> Queued
    Queued --> PreparingResearch
    PreparingResearch --> WaitingForCollection
    PreparingResearch --> DiscoveringDestinations
    WaitingForCollection --> DiscoveringDestinations
    DiscoveringDestinations --> CollectingSources
    CollectingSources --> EvaluatingSources
    EvaluatingSources --> RankingDestinations
    RankingDestinations --> Completed
```

Each non-final state can also go to `Failed` or `Cancelled`. Final states never change (`JobTransitions`).

### 5.2 Worker (`Workers/ResearchWorker.cs`)

| Step | Detail |
| --- | --- |
| Slots | `MaxConcurrentResearchJobs` = 4 loops. |
| Claim | `FOR UPDATE SKIP LOCKED`. Takes `Queued` jobs and jobs with an expired lease. `Attempt` + 1. At 3 it fails with `attempt_limit`. |
| Lease | 60 seconds. `Heartbeat` renews each 15 seconds. A lost lease cancels the execution. |
| Job time | 300 seconds (`job_timeout`). |
| Wait | `JobContext.StartWait` frees the slot and allows 900 more seconds. `EndWait` starts the 300 seconds again. |
| Cancel | The next heartbeat gets `409 lease_lost`. The collection continues. |

### 5.3 Error codes of a job

| `errorCode` | Source |
| --- | --- |
| `request_rejected` | Gatekeeper rejected the text. |
| `downstream_unavailable` | The gatekeeper got no usable AI answer. |
| `too_little_content` | No stored place fits, or the collection found too little. |
| `collection_failed` | The collection failed for another reason. |
| `search_budget` | The monthly search count is used up. |
| `new_country_limit` | 5 on-demand runs today. |
| `job_timeout`, `attempt_limit` | Worker and claim limits. |
| `research_failed` | All other errors. |

## 6. Collection

### 6.1 Who starts a run

| Trigger | Start | Countries | Search limit |
| --- | --- | --- | --- |
| `Weekly` | `CollectionWorker`, off by default, once in 7 days | Weekly group (11) | 100 |
| `Manual` | `POST internal/v1/collection/runs` of the Agent Service | Named, else weekly group | 100 |
| `OnDemand` | `CountryCollections` | One | 10 |

### 6.2 Decision for a job (`CollectionRepository.CountryDataAsync`)

The checks run in this order, under the advisory lock `727001`.

```mermaid
flowchart TB
    A{"on-demand run<br/>active for country?"} -->|yes| R["Running"]
    A -->|no| B{"real note on an item<br/>seen in 30 days?"}
    B -->|yes| F["Fresh"]
    B -->|no| C{"other run active<br/>for country?"}
    C -->|yes| R
    C -->|no| D{"on-demand attempt<br/>in 24 hours?"}
    D -->|yes| RC["Recent"]
    D -->|no| E{"5 on-demand runs<br/>today?"}
    E -->|yes| DL["DailyLimit"]
    E -->|no| G{"monthly searches<br/>used up?"}
    G -->|yes| SB["SearchBudget"]
    G -->|no| S["Start"]
```

A run with `ErrorCode = abandoned` does not count as an attempt.

`CountryCollections` holds one task for each country. At most 2 runs of jobs work at the same time. On `Running`, it asks again each 5 seconds.

### 6.3 Steps of one run (`Collection/Collector.cs`)

```mermaid
flowchart TB
    S["Fixed questions<br/>TrendQuestions.For: 5 per country"] --> SE["web.search<br/>10 results each"]
    SE --> IT["SearchHits.ToItems<br/>remove repeats and feed pages"]
    IT --> SV["Save items and question"]
    SV --> RD["Unread items, at most 100<br/>batches of 8 items or 9000 characters"]
    RD --> GK["llm.guard: check page text"]
    GK --> EX["llm.extract: NoteExtractorAgent"]
    EX --> CK["Code checks each note"]
    CK --> SN["Save notes, mark items Read or Blocked"]
    SN --> PL["Choose 5 places by TrendValue<br/>llm.plan: 4 new questions"]
    PL --> QC["llm.guard: check questions"]
    QC --> SE2["Search, save, and read again"]
    SE2 --> FIN["Finish: success or error code<br/>success deletes items older than 180 days"]
```

| Rule | Detail |
| --- | --- |
| Failures | 3 failed searches or AI steps in a row stop that kind of step. |
| Success | All searches succeed, no failed AI step, and each country has content. |
| Note checks | The place stands as whole words in its own item. It is not the country name. It has no link. |
| Note values | Romance 0 to 10 becomes 0 to 1. Daily cost 1 to 10,000 USD. Months 1 to 12. |
| Read once | A read item is not read again. A blocked item is not sent again. |

## 7. Ranking

`Research:Mode` of the Agent Service selects the classes.

| Mode | `IResearchAgent` | `ICountryData` |
| --- | --- | --- |
| `Mock` (default) | `MockResearchAgent`: fixture places, live or mock search | `FixtureCountryData`: never waits |
| `Stored` | `StoredResearchAgent`: notes only, no search, no AI | `StoredCountryData` |

In `Stored` mode, places group by `PlaceKey`. `PlaceKey` is `AiText.Key`: lower case, no Latin accents, one space between words. Two different spellings give two places.

| Part | Weight | Formula (`Ranking/PlaceScores.cs`) | With no data |
| --- | --- | --- | --- |
| Budget | 0.25 | `min(1, budget / cost)`. `cost` = median daily USD x days x travellers x fixed rate | 0.5 |
| Romance | 0.25 | Weighted average. An item weight halves each 90 days. | 0.5 |
| Preferences | 0.20 | Requested topics in the tags / requested topics | 0 when the tags hold none |
| Season | 0.10 | Months from notes, else `SeasonTable`. 0.9 best, 0.6 next to it, 0.3 other | 0.5 |
| Convenience | 0.10 | Always 0.5 | 0.5 |
| Confidence | 0.10 | Different websites / 5, at most 1 | One website gives 0.2 |

`DestinationRankingService` gives `score = 100 x sum(part x weight)`. Ties sort by name. At most 10 places and 5 sources for each place. Source ID = hash of link and place.

## 8. AI and search calls

```mermaid
flowchart LR
    AG["Agent"] --> H["AgentToolHarness<br/>validate, count, limit, time out"]
    H --> T["web.search or llm.*"]
    T --> B["AiBudget or ISearchBudget"]
    B --> CL["ExternalGatewayClient<br/>no retry"]
    CL --> PC["ProvidersController"]
    PC --> PE["ProviderExecutor<br/>semaphore, retry, time out"]
    PE --> P["OpenAiProvider or TavilySearchProvider"]
```

| Tool | User | AI schema | Output limit |
| --- | --- | --- | --- |
| `llm.guard` | `GatekeeperAgent` | `guard_verdict`, `batch_verdict` | 1000, 4000 tokens |
| `llm.extract` | `NoteExtractorAgent` | `place_notes` | 6000 tokens |
| `llm.plan` | `SearchPlannerAgent` | `search_plan` | 2000 tokens |
| `web.search` | `Collector`, `MockResearchAgent` | None | 10 results |

| Limit | Value |
| --- | --- |
| Harness time | Search 30 s, AI 70 s |
| Harness calls | 100 for each job, 600 for each run |
| Harness parallel calls | 3 for each job |
| AI cost | 0.50 USD for each job or run. `AiBudget` reserves the worst case first. |
| Search count | `SearchUsage`, 1,000 each month. A mock search gives the unit back. |
| Provider time | OpenAI 60 s, search 25 s |
| Provider retry | 2 retries. `429` for both. `502`, `503`, `504` for search only. |
| OpenAI SDK | `ChatClient`, strict JSON schema, SDK retries off |
| Tavily | `POST https://api.tavily.com/search`, basic depth, one credit, excluded sites |

An OpenAI account with no credit answers `429 insufficient_quota`. The code reports it as `provider_throttled`. The run then ends as `ai_failed`.

## 9. Data model

```mermaid
erDiagram
    ResearchJobs ||--o{ ResearchJobStages : has
    ResearchJobs ||--o{ SourceEvidence : cites
    ResearchJobs ||--o{ CandidateDestinations : has
    ResearchJobs ||--o{ DestinationRankings : ranks
    ContentItems ||--o{ PlaceNotes : "read into"
    ResearchJobs {
        uuid Id PK
        uuid IdempotencyKey UK
        jsonb RequestJson
        string Status
        uuid LeaseToken
        timestamp LeaseExpiresAt
        int Attempt
        string ErrorCode
        jsonb ResultsJson
    }
    ContentItems {
        uuid Id PK
        string Country
        string UrlKey
        string Title
        string Snippet
        timestamp LastSeenAt
        bool IsMock
        string ReadState
    }
    PlaceNotes {
        uuid Id PK
        uuid ItemId FK
        string Place
        string PlaceKey
        jsonb TagsJson
        double Romance
        decimal DailyCostUsd
        jsonb MonthsJson
        bool IsMock
    }
    CollectionRuns {
        uuid Id PK
        string Trigger
        string Status
        jsonb CountriesJson
        uuid LeaseToken
        int Searches
        decimal AiCostUsd
        string ErrorCode
    }
    SearchUsage {
        string Month PK
        int Count
    }
    CollectionQuestions {
        long Id PK
        string Country
        string Question
        timestamp AskedAt
    }
```

## 10. Internal routes

| Service | Route | Use |
| --- | --- | --- |
| Database | `internal/v1/jobs` | Create, read |
| Database | `internal/v1/jobs/claim`, `/queue` | Worker |
| Database | `internal/v1/jobs/{id}/lease`, `/status`, `/cancel`, `/evidence`, `/results` | Job changes |
| Database | `internal/v1/collection/runs`, `/runs/{id}`, `/runs/{id}/items`, `/notes`, `/finish` | Collection run |
| Database | `internal/v1/collection/country-data` | On-demand decision |
| Database | `internal/v1/collection/items/unread`, `/knowledge/{country}`, `/content/{country}` | Reads |
| Database | `internal/v1/collection/searches/reserve`, `/release` | Search count |
| Agent | `internal/v1/collection/runs` | Manual run |
| External | `internal/v1/llm/generate`, `internal/v1/search/web` | Providers |

## 11. Settings that select live behaviour

| Setting | Where | Mock | Live |
| --- | --- | --- | --- |
| `OpenAI:Mode`, `OpenAI:Model` | `config/appsettings.ExternalGateway.local.json` | `Mock` | `OpenAI`, `gpt-6-luna` |
| `WebSearch:Mode` | Same file | `Mock` | `Tavily` |
| `RESEARCH_MODE` | `.env` | `Mock` | `Stored` |
| `COLLECTION_ENABLED` | `.env` | `false` | `true` starts the weekly schedule |

After a change, run `docker compose up -d --force-recreate external-gateway agent-service`. Both files are not in Git. Never print the keys. `compose-smoke.ps1` uses live searches when search is live. `smoke.py` always forces mock.

## 12. Inspect a running system

```powershell
docker compose exec -T postgres psql -U coupletravel -d coupletravel
docker compose logs --since 20m agent-service external-gateway
```

| Question | Query |
| --- | --- |
| Last jobs | `SELECT * FROM "ResearchJobs" ORDER BY "CreatedAt" DESC LIMIT 5;` |
| Last runs | `SELECT * FROM "CollectionRuns" ORDER BY "StartedAt" DESC LIMIT 5;` |
| Notes of a country | `SELECT "Place","DailyCostUsd","Romance" FROM "PlaceNotes" WHERE "Country"='SG' AND NOT "IsMock";` |
| Searches this month | `SELECT * FROM "SearchUsage";` |

To remove the 24-hour block after a fault, set `ErrorCode = 'abandoned'` on the failed run. Do this in a local database only.

## 13. Known weaknesses (live test, 2026-12-13)

| # | Weakness | Place in code |
| --- | --- | --- |
| 1 | Different spellings become different places. | `AiText.Key`, `StoredResearchAgent` |
| 2 | A place from one website can rank first. | `PlaceScores.Confidence`, weight 0.10 |
| 3 | A place with a cost beats places without one (1.0 against 0.5). | `PlaceScores.Budget` |
| 4 | Short page texts rarely give a daily cost for a place. | `NoteExtractorAgent` input |
| 5 | Romance ratings are rare. | Prompt and source texts |
| 6 | A collection spends searches before it learns that the AI does not work. | `Collector.CollectAsync` |
| 7 | "No credit" shows as throttling and `collection_failed`. | `OpenAiProvider`, `ProviderExecutor` |
| 8 | The site has no list of past searches and no sign-in. | UI, Gateway |
