# CoupleTravel AI Middle Tier

Purpose: setup, configuration, API reference, build, and test guide for the CoupleTravel AI middle tier.
Style: ASD-STE100 (Simplified Technical English).

## Document Map

| Document | Purpose |
| --- | --- |
| [`README.md`](README.md) | Setup, configuration, API usage, build, and test commands (this file). |
| [`ARCHITECTURE.md`](ARCHITECTURE.md) | Runtime design of the five middle-tier services. |
| [`VALIDATION.md`](VALIDATION.md) | Verification results and environment limits. |
| [`docs/ARCHITECTURE_SPEC.md`](docs/ARCHITECTURE_SPEC.md) | Mandatory architectural invariants across the UI and middle tier. |
| [`docs/INTEGRATION_SPEC.md`](docs/INTEGRATION_SPEC.md) | Operations, routes, payloads, and UI-to-middle-tier contract mapping. |
| [`docs/PROJECT_MEMORY.md`](docs/PROJECT_MEMORY.md) | Product context, final decisions, and overall cycle status. |
| [`docs/CYCLE_MEMORY.md`](docs/CYCLE_MEMORY.md) | Completed Cycle 0 record and step-by-step plan for Cycles 1 to 6. |

## Overview

CoupleTravel AI is a .NET 10 middle tier with five independently deployable ASP.NET Core services:
- **Gateway** (`CoupleTravel.Gateway`)
- **Business Service** (`CoupleTravel.BusinessService`)
- **Agent Service** (`CoupleTravel.AgentService`, internal)
- **Database Service** (`CoupleTravel.DatabaseService`)
- **External Gateway** (`CoupleTravel.ExternalGateway`)

Research jobs run asynchronously. PostgreSQL stores all job state, evidence, and rankings. Database leases and fencing tokens recover abandoned jobs after a worker crash.

The default workflow uses **mock research, mock source evidence, mock season scores, and mock cost estimates**. Every mock result sets `isMock: true`. Links to `example.com` are synthetic test fixtures, not verified travel citations. The official OpenAI adapter is implemented in External Gateway for the internal generation route. External Gateway can also call the Tavily web search (Section 2). LLM-driven research agents, live pricing, image agents, and vector search are future extensions.

---

## 1. Start with Docker Compose

Prerequisites: .NET 10 SDK (for local development) and Docker Compose v2 (for containers).

Run these commands from the repository root:

```powershell
Copy-Item .env.example .env
Copy-Item config/appsettings.ExternalGateway.example.json config/appsettings.ExternalGateway.local.json
# Edit .env and replace the PostgreSQL password placeholder.
docker compose config --quiet
docker compose up --build -d
Invoke-RestMethod http://localhost:8080/health
./scripts/compose-smoke.ps1
```

### Start with the script

Run `.\start-middle-tier.ps1` from the repository root. The script uses `setup.ps1` and does these steps:

| Step | Action |
| --- | --- |
| 1 | Create `.env` and `config/appsettings.ExternalGateway.local.json` from the examples if they are missing. The External Gateway starts in `Mock` mode. |
| 2 | Run `setup.ps1 -Action start` (`docker compose up -d --build`). |
| 3 | Wait until `http://localhost:8080/health` answers. The default limit is 180 seconds. Use `-TimeoutSeconds` to change it. |
| 4 | Print the Gateway URL. |

Run `.\start-middle-tier.ps1 -Stop` to stop the services. The `postgres-data` volume stays. Run `.\setup.ps1 -Action check` for the full health check.

To start the UI, run `start-ui.ps1` in the UI folder (`C:\ProjectsETF\TravelAgent\TravelAgent`). Open the UI at `http://localhost:5173`. Do not use `127.0.0.1`: the Gateway CORS allows the origin `http://localhost:5173` only.

Key container behaviors:
- Only the Gateway publishes a host port: **`http://localhost:8080`**.
- Database Service applies the EF Core migration at startup and checks database connectivity in its `/health` endpoint.
- Compose waits until dependencies report healthy.
- PostgreSQL stores data in the `postgres-data` named volume.

To follow logs or stop containers:

```powershell
docker compose logs -f agent-service
docker compose down
```

`docker compose down` keeps the `postgres-data` volume. Each service has its own Dockerfile (`docker/*.Dockerfile`), configuration, dependency injection setup, `/health` route, OpenAPI route, and test project. For example, build one image with `docker build -f docker/business.Dockerfile .`.

---

## 2. Configure OpenAI

Edit the Git-ignored file **`config/appsettings.ExternalGateway.local.json`**:

```json
{
  "OpenAI": {
    "Mode": "OpenAI",
    "ApiKey": "YOUR_API_KEY",
    "Model": "YOUR_ENABLED_MODEL"
  }
}
```

Restart External Gateway after you change configuration. Compose mounts this file read-only at `/app/config/appsettings.ExternalGateway.local.json`. External Gateway validates the API key and model at startup when `Mode=OpenAI`, and never exposes configuration values in logs or HTTP responses. Leave `Mode=Mock` to make zero paid API calls.

Configuration precedence (lowest to highest):
1. Standard `appsettings.json` files
2. Local provider JSON (`ExternalConfigPath`)
3. Mounted Docker secret files under `/run/secrets` (for example `OpenAI__ApiKey`, `OpenAI__Model`, or `ConnectionStrings__Travel` in Database Service)
4. Environment variables (`OpenAI__Mode`, `OpenAI__ApiKey`, `OpenAI__Model`)

Note: with `Mode=OpenAI`, **each search with free text makes one paid call**. The gatekeeper uses it to check the text. The research data stays mock. Section 2.1 describes the web search. Internal routes are never exposed through the Gateway.

---

### 2.1 Configure web search (Tavily)

The default is a mock search. For a live search, add this block to the same file:

```json
{
  "WebSearch": {
    "Mode": "Tavily",
    "ApiKey": "YOUR_TAVILY_KEY"
  }
}
```

| Rule | Detail |
| --- | --- |
| Cost | Each search uses one Tavily credit. The free plan gives 1,000 each month. |
| Current use | Research data is still mock. In Tavily mode, each job makes up to four searches and shows real links with mock costs and scores. |
| Advice | Keep `Mode=Mock` for daily use and for `compose-smoke.ps1`. Research results use stored content only with `RESEARCH_MODE=Stored` (Section 2.3). |
| Excluded sites | `reddit.com`, `linkedin.com`, `youtube.com`, `youtu.be`. |
| Monthly count | The Database Service counts live searches and stops at `1,000` each month. It does not count searches made outside this system. |

### 2.2 Content collection

A collection run searches fixed travel questions and stores title, link, short text, and dates. The AI then reads places from these items and plans more searches. A live model costs money. A run stops its AI calls at `$0.50`.

| Item | Detail |
| --- | --- |
| Countries | Weekly: `IN`, `TH`, `AE`, `MY`, `SG`, `VN`, `MV`, `LK`, `JP`, `ID`, `NP` (`Collection:Countries` of the Agent Service). A manual run can also name a country of `Collection:OtherCountries`. |
| Size | Five searches for each country. One full run makes `55` searches (`55` credits in Tavily mode). |
| Weekly schedule | Off. Set `COLLECTION_ENABLED=true` in `.env` and start the stack again. |
| Old items | Deleted after `180` days without a new find, only after a successful run. |

Start a manual run for all countries of the group:

```powershell
docker compose exec -T agent-service curl --silent -H 'Content-Type: application/json' -d '{}' http://localhost:8080/internal/v1/collection/runs
```

The answer shows the status and the counts. To run one country in Windows PowerShell 5.1, escape the quotes:

```powershell
docker compose exec -T agent-service curl --silent -H 'Content-Type: application/json' -d '{\"countries\":[\"TH\"]}' http://localhost:8080/internal/v1/collection/runs
```

### 2.3 Results from stored content

| `RESEARCH_MODE` in `.env` | Result of a search |
| --- | --- |
| `Mock` (default) | Sample places, costs, and scores. |
| `Stored` | Places that live collection runs saved. Mock content never counts. No search and no AI call for the ranking. |

In `Stored` mode, a search collects its country first when the stored data is missing or older than `30` days. In live mode, this costs Tavily credits and OpenAI calls. After a change of `.env`, start the stack again.

| New country rule | Value |
| --- | --- |
| Job status during the wait | `WaitingForCollection` |
| Searches for one country | At most `10` |
| New countries each day | At most `5`, then `new_country_limit` |
| Attempts for one country | One in `24` hours |
| Monthly search count used up | `search_budget` |
| No usable content | `too_little_content` or `collection_failed` |

---

## 3. Public API and UI Integration

Set the React UI (`C:\ProjectsETF\TravelAgent\TravelAgent`) environment variable to:

```dotenv
VITE_API_BASE_URL=http://localhost:8080
```

Send all UI requests to the Gateway. The default allowed CORS origin is `http://localhost:5173` (configure `Cors:AllowedOrigins` in Gateway to add other origins). See [`docs/INTEGRATION_SPEC.md`](docs/INTEGRATION_SPEC.md) and [`docs/CYCLE_MEMORY.md`](docs/CYCLE_MEMORY.md) for the UI integration cycles.

### 3.1 Public Operations and Routes

| Operation | Method | Path | Behavior |
| --- | --- | --- | --- |
| `ListCountries` | `GET` | `/api/v1/countries` | Return supported countries (`[{ code, name }]`). |
| `StartResearch` | `POST` | `/api/v1/research/jobs` | Validate input, save a `Queued` job, and return `202`. |
| `GetJobStatus` | `GET` | `/api/v1/research/jobs/{jobId}` | Return job status, request, attempt count, and stage history. |
| `GetResults` | `GET` | `/api/v1/research/jobs/{jobId}/results` | Return ranked results (`200`), or `409` until completed. |
| `CancelResearch` | `POST` | `/api/v1/research/jobs/{jobId}/cancel` | Return `204`; revoke any active worker lease. |
| OpenAPI | `GET` | `/api/v1/openapi.json` | Return the public Business Service OpenAPI 3.1 document. |
| `CheckHealth` | `GET` | `/health` | Return Gateway health. |

### 3.2 Create a Research Job

- `country`: required two-letter uppercase code (`ID`, `TH`, `VN`, `JP`, `SG` by default). Unsupported codes return `400` (`"Country not supported."`).
- `destination`: optional place or region (`2..120` characters). Omit it to research the whole country.
- `budget`: total trip budget for all travellers in the three-letter ISO 4217 `currency`.
- `durationDays`: trip length in days (`1..90`).
- `departureDate`: optional date (`YYYY-MM-DD`, must not be in the past). Used for the `season` ranking component.
- `origin`: optional departure city (`<= 120` characters).
- `travellers`: optional (`1..20`, default `1`).
- `preferences`: `1..20` topics of the fixed list: `romance`, `beach`, `nature`, `adventure`, `luxury`, `culture`, `food`, `wellness`, `quiet`, `mountains`, `nightlife`, `shopping`, `wildlife`, `budget`.

```http
POST http://localhost:8080/api/v1/research/jobs
Content-Type: application/json
Idempotency-Key: 8f1bc788-95aa-4cf7-a53b-5af3c012e9de
X-Correlation-ID: my-travel-request

{
  "country": "ID",
  "destination": "Bali",
  "budget": 2500,
  "currency": "USD",
  "durationDays": 7,
  "departureDate": "2027-03-15",
  "origin": "Kolkata",
  "travellers": 2,
  "preferences": ["beach", "quiet", "food"]
}
```

Example `202 Accepted` response:

```json
{
  "jobId": "b748ab16-c127-4403-80c9-97bb55966cf7",
  "status": "Queued",
  "statusUrl": "/api/v1/research/jobs/b748ab16-c127-4403-80c9-97bb55966cf7",
  "resultsUrl": "/api/v1/research/jobs/b748ab16-c127-4403-80c9-97bb55966cf7/results"
}
```

### 3.3 Poll Status, Read Results, and Handle Errors

- Poll `statusUrl` every `2` seconds. Use exponential backoff on `429` or network errors.
- Normal status order:
  `Queued → PreparingResearch → DiscoveringDestinations → CollectingSources → EvaluatingSources → RankingDestinations → Completed`.
- A job that waits for a new collection also shows `WaitingForCollection` after `PreparingResearch`.
- Final states are `Completed`, `Failed`, and `Cancelled`.
- A `409` on `resultsUrl` means the job is not complete yet. Do not treat `409` on `resultsUrl` as a completed job or fatal crash.
- Results return `jobId`, `destinations`, `warnings`, and `isMock`. Each ranked destination contains `rank`, `name`, `estimatedCost`, `currency`, `score` (`0..100`), six normalized `components` (`budget`, `romance`, `preferences`, `season`, `convenience`, `confidence`), structured `explanation` (`summary`, `highlights`, `limitations`), `evidence`, and `isMock`. See [`docs/examples.http`](docs/examples.http) and [`docs/openapi.json`](docs/openapi.json).
- Send the same UUID `Idempotency-Key` when retrying creation: identical payloads return the existing job; a different payload with the same key returns `409`.
- Missing jobs return `404 ProblemDetails`. Validation errors return `400 ValidationProblemDetails`. Cancelling an active or queued job (or repeating cancellation) returns `204`. Cancelling an already `Completed` or `Failed` job returns `409`.

### 3.4 Generate TypeScript Types

Generate UI TypeScript types from the checked-in or live OpenAPI file:

```shell
npx openapi-typescript http://localhost:8080/api/v1/openapi.json -o src/infrastructure/api/schema.d.ts
```

`PublicApiBaseUrl` in Business Service sets the OpenAPI server URL (default `http://localhost:8080`).

---

## 4. Build and Test

```powershell
dotnet tool restore
dotnet restore CoupleTravel.sln
dotnet build CoupleTravel.sln --no-restore
dotnet test CoupleTravel.sln --no-build
```

Standard unit tests use mock provider transports. They make zero paid OpenAI calls and use zero Tavily credits.

PostgreSQL integration tests skip automatically when `COUPLETRAVEL_TEST_POSTGRES` is not set. **Warning:** PostgreSQL integration tests truncate research tables. Always use a dedicated disposable database:

```powershell
$env:COUPLETRAVEL_TEST_POSTGRES='Host=localhost;Port=5432;Database=coupletravel_tests;Username=coupletravel;Password=YOUR_TEST_PASSWORD'
dotnet test --logger trx --results-directory artifacts/test-results
```

Run the five-process HTTP smoke test with Python 3 and a separate disposable database:

```powershell
dotnet build
$env:COUPLETRAVEL_SMOKE_POSTGRES='Host=localhost;Port=5432;Database=coupletravel_smoke;Username=coupletravel;Password=YOUR_TEST_PASSWORD'
python scripts/smoke.py
```

`scripts/smoke.py` starts all five built services on loopback ports `18080..18084`, forces mock providers, tests internal-route isolation, checks `/api/v1/countries`, validates requests and idempotency, runs a job to `Completed`, runs one collection, restarts Database Service, kills and replaces Agent Service mid-job to verify lease recovery on attempt 2, verifies cancellation, and exports `docs/openapi.json`.

Optional paid OpenAI smoke test (opt-in only):

```powershell
$env:COUPLETRAVEL_LIVE_PROVIDER='1'
$env:OpenAI__ApiKey='YOUR_API_KEY'
$env:OpenAI__Model='YOUR_ENABLED_MODEL'
dotnet test tests/CoupleTravel.ExternalGateway.Tests --filter Category=LiveProvider
Remove-Item Env:COUPLETRAVEL_LIVE_PROVIDER, Env:OpenAI__ApiKey, Env:OpenAI__Model
```

Optional live search test (opt-in only, one Tavily credit):

```powershell
$env:COUPLETRAVEL_LIVE_SEARCH='1'
$env:WebSearch__ApiKey='YOUR_TAVILY_KEY'
dotnet test tests/CoupleTravel.ExternalGateway.Tests --filter FullyQualifiedName~TavilyReturnsRealLinks
Remove-Item Env:COUPLETRAVEL_LIVE_SEARCH, Env:WebSearch__ApiKey
```

---

## 5. Run Without Docker

Provide a running PostgreSQL instance. Start each service in its own terminal with `dotnet run --project src/CoupleTravel.<Service> -- --urls http://localhost:<PORT>`:

| Service | Port | Required Environment Overrides |
| --- | ---: | --- |
| `ExternalGateway` | `8083` | Optional `ExternalConfigPath` (defaults to repository local JSON). |
| `DatabaseService` | `8082` | `ConnectionStrings__Travel` |
| `BusinessService` | `8081` | `Services__Database=http://localhost:8082/` |
| `AgentService` | `8084` | `Services__Database=http://localhost:8082/`, `Services__External=http://localhost:8083/` |
| `Gateway` | `8080` | `ReverseProxy__Clusters__business__Destinations__primary__Address=http://localhost:8081/` |

To apply EF Core migrations outside service startup:

```powershell
$env:COUPLETRAVEL_MIGRATIONS_CONNECTION='YOUR_DATABASE_CONNECTION_STRING'
dotnet ef database update --project src/CoupleTravel.DatabaseService
```

Set `Database__ApplyMigrations=false` when a separate deployment step runs migrations.

---

## 6. Observability and Operating Limits

- All services write structured JSON logs, validate and forward `X-Correlation-ID`, and propagate `X-Job-ID` on internal worker requests.
- OpenTelemetry instruments ASP.NET Core, `HttpClient`, and the `CoupleTravel` `ActivitySource` / `Meter` (active jobs, sampled queue depth, tool duration, and internal retries). Set `OTEL_EXPORTER_OTLP_ENDPOINT` to export telemetry.
- Default per-container concurrency limits: `4` active jobs, `4` parallel destination branches per job, `3` concurrent tool calls per job, `20` concurrent Database Service operations, `3` concurrent OpenAI requests, and `5` concurrent web searches.
- Gateway rate limit: `60` public requests per client IP per minute with zero queue.
- Authentication is deferred for local/private deployments and tracked in [`docs/INTEGRATION_SPEC.md`](docs/INTEGRATION_SPEC.md) for Cycle 7.
