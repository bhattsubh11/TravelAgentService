# Project Architecture Specification

Purpose: this document defines the mandatory architecture rules for CoupleTravel AI across both repositories. Do not deviate from these rules without an approved update to this file and `docs/PROJECT_MEMORY.md`.
Status: **APPROVED (Cycle 0 baseline)**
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
| [`.agents/skills/coupletravel-development/SKILL.md`](../.agents/skills/coupletravel-development/SKILL.md) | Agent workflow, lessons learned, and Windows build/test runbook. |

## Terms

- **UI**: the React, Vite, and TypeScript frontend in `C:\ProjectsETF\TravelAgent\TravelAgent`.
- **Middle tier**: the .NET 10 backend solution in `C:\ProjectsETF\TravelAgentService\TravelAgentService`.
- **Gateway**: the YARP reverse proxy (`CoupleTravel.Gateway`) on port `8080`. It is the only public entry point.
- **Business Service**: the orchestration, operation-handler, agent, tool-harness, and ranking service (`CoupleTravel.BusinessService`).
- **Database Service**: the persistence and lease service (`CoupleTravel.DatabaseService`). It is the only service that talks to PostgreSQL.
- **External Gateway**: the outbound provider service (`CoupleTravel.ExternalGateway`). It is the only service that calls OpenAI or web search providers.
- **Operation**: one named action requested by the UI and executed by one `IOperationHandler<TInput, TOutput>`.
- **Job**: one persisted research request and its execution lifecycle.
- **Lease / Fencing token**: a time-bounded ownership lock (`LeaseExpiresAt`) and random UUID (`LeaseToken`) that prevent stale workers from overwriting job state.
- **Mock**: synthetic fixture data marked with `isMock: true`.

---

## 1. End-to-End Topology

```mermaid
flowchart LR
    UI["UI (React MVVM :5173)"] --> G["Gateway (YARP :8080)"]
    G --> B["Business Service (:8081)"]
    B --> D["Database Service (:8082)"]
    D --> P[("PostgreSQL")]
    B --> E["External Gateway (:8083)"]
    E --> O["OpenAI SDK"]
    E --> S["Web Search Provider"]
```

### Topology Rules

1. The UI MUST talk only to the Gateway (`VITE_API_BASE_URL`, default `http://localhost:8080`).
2. In Docker Compose, only the Gateway MUST publish a host port (`8080`). Internal services communicate over Docker DNS (`business-service`, `database-service`, `external-gateway`, `postgres`).
3. Internal routes (`/internal/v1/...`) MUST NEVER be exposed in the Gateway route configuration.

---

## 2. Middle-Tier Service Ownership and Forbidden Dependencies

Each .NET executable is independently buildable and deployable. Services share only `CoupleTravel.Contracts` (DTOs) and `CoupleTravel.Common` (telemetry, error handling, OpenAPI defaults, correlation headers).

| Component | Owns | Forbidden Dependencies |
| --- | --- | --- |
| `CoupleTravel.Contracts` | Public and internal DTO records, enums, and data-annotation validation. | No EF Core, HTTP clients, ASP.NET controllers, or provider SDKs. |
| `CoupleTravel.Common` | JSON logging, `ProblemDetails` exception handler, correlation middleware, OpenAPI transformers, OpenTelemetry, `SafeRetry`. | No domain logic, EF Core, or provider SDKs. |
| `CoupleTravel.Gateway` | YARP routing allow-list, CORS policy, IP rate limiting (60 req/min), body size limit (64 KB), correlation ID forwarding. | No research logic, EF Core, database connection strings, or provider API keys. |
| `CoupleTravel.BusinessService` | Public controllers, `IOperationHandler` implementations, background `ResearchWorker`, `TravelAgentOrchestrator`, `AgentToolHarness`, research/ranking agents, deterministic `DestinationRankingService`. | No EF Core / `Npgsql` references, no SQL, no OpenAI SDK, and no provider API keys. |
| `CoupleTravel.DatabaseService` | PostgreSQL connection, EF Core `TravelDbContext`, migrations, transactional job state transitions, row locks, leases, fencing tokens, and vector extension interfaces. | No LLM calls, no web search calls, and no public Gateway exposure. |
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

1. **Tool allow-list:** Agents MUST invoke tools only through `AgentToolHarness`. The harness enforces input validation, per-job invocation budgets (`MaxInvocationsPerJob`), per-job concurrency (`MaxParallelAgentsPerJob`), tool timeouts, and structured telemetry. No shell, filesystem, or arbitrary URL crawling tools are permitted.
2. **Deterministic arithmetic:** LLMs or agents may score normalized components in `[0, 1]`, but final scores (`0..100`) MUST be calculated deterministically in C# by `DestinationRankingService`:
   - `SourceWeights` (5 values summing to `1.0`): Preference `0.40`, Quality `0.20`, Credibility `0.20`, Freshness `0.10`, Budget `0.10`.
   - `DestinationWeights` (6 values summing to `1.0`): Budget `0.25`, Romance `0.25`, Preferences `0.20`, Season `0.10`, Convenience `0.10`, Confidence `0.10`.
   - Tie-breaker: ascending ordinal destination `Name` (or `Url` for sources).
3. **Truthful mock disclosure:** Any synthetic candidate, source, cost, or season score MUST set `isMock: true` and include a clear mock limitation notice.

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

1. **Secrets:** Model keys (`OpenAI:ApiKey`) exist only in External Gateway local config, mounted secrets, or environment variables. Connection strings exist only in Database Service. Secrets MUST NEVER be committed, returned in responses, or written to logs.
2. **Sanitized errors:** Public error responses MUST use `ProblemDetails` or `ValidationProblemDetails` with stable error codes and `correlationId`, never raw stack traces or upstream SDK exception messages.
3. **Where future extensions go:**
   - Authentication & rate policies → Gateway + job ownership check in Business Service.
   - Live search, pricing, weather, or image providers → External Gateway adapters.
   - Semantic discovery, ranking, or image agents → Business Service ports (`IResearchAgent`, `IRankingAgent`) calling `IExternalGatewayClient`.
   - `pgvector` embeddings and vector search → Database Service (`IVectorStore`, `IEmbeddingRepository`, `ISemanticSearchService`).
