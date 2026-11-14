# CoupleTravel AI backend

A .NET 10 backend with four independently deployable ASP.NET Core services. Research runs asynchronously, persists in PostgreSQL, and recovers through database-coordinated leases.

The default workflow uses **mock research, mock source evidence, and mock destination estimates**. Every result is marked `isMock: true`. Example.com links identify synthetic test fixtures, not travel citations. The official OpenAI adapter is implemented separately and can be enabled for the internal generation endpoint. A real web search provider, semantic research agents, pricing providers, and vector indexing are future extensions.

## Start with Docker Compose

Requires .NET 10 SDK for development and Docker Compose v2 for containers. From this repository:

```powershell
Copy-Item .env.example .env
Copy-Item config/appsettings.ExternalGateway.example.json config/appsettings.ExternalGateway.local.json
# Edit .env and replace the PostgreSQL password placeholder.
docker compose config --quiet
docker compose up --build -d
Invoke-RestMethod http://localhost:8080/health
./scripts/compose-smoke.ps1
```

Only Gateway publishes a host port: **http://localhost:8080**. Database Service applies the included EF Core migration at startup, and its health check verifies database connectivity. Compose waits for healthy dependencies. PostgreSQL persists in the `postgres-data` named volume.

```powershell
docker compose logs -f business-service
docker compose down
```

`down` preserves the database volume. Each API has its own Dockerfile, configuration, DI registrations, health endpoint, OpenAPI endpoint, and test project. Build an individual container with `docker build -f docker/business.Dockerfile .`, for example.

## Configure OpenAI with JSON

Edit the ignored **config/appsettings.ExternalGateway.local.json**:

```json
{
  "OpenAI": {
    "Mode": "OpenAI",
    "ApiKey": "YOUR_API_KEY",
    "Model": "YOUR_ENABLED_MODEL"
  }
}
```

Restart External Gateway after configuration changes. Compose mounts this file read-only at `/app/config/appsettings.ExternalGateway.local.json`. The application explicitly loads it, validates credentials/model when `Mode=OpenAI`, and never returns configuration values from its APIs. The key file and `.env` are excluded from Git and Docker build contexts. Leave `Mode=Mock` to make no paid calls.

Configuration precedence, lowest to highest: standard appsettings files, local provider JSON, Docker secret files, environment variables. `ExternalConfigPath` selects another file. For production use `OpenAI__Mode`, `OpenAI__ApiKey`, `OpenAI__Model`, or mount files named `OpenAI__ApiKey` and `OpenAI__Model` under `/run/secrets` (the double underscore maps to a configuration colon). Database Service also supports `ConnectionStrings__Travel` as a mounted secret; remove the Compose environment connection string when replacing it with a secret.

Enabling OpenAI does **not** turn the mock research workflow into live research: that workflow calls the mock web search endpoint. Only internal calls to `POST /internal/v1/llm/generate` use the configured LLM. Internal endpoints have no public Gateway routes.

## Public API and frontend

Set the existing React application's environment to:

```dotenv
VITE_API_BASE_URL=http://localhost:8080
```

All frontend requests go to Gateway. The default CORS origin is `http://localhost:5173`; configure `Cors:AllowedOrigins` in Gateway for other origins. No frontend code is included or modified. No frontend repository was available inside this backend workspace, so compatibility is specified through the contracts and OpenAPI rather than claimed as a verified UI integration.

| Method | Path | Behavior |
| --- | --- | --- |
| POST | /api/v1/research/jobs | Validate input, persist job, return 202 |
| GET | /api/v1/research/jobs/{jobId} | Job, status, attempt, stage history |
| GET | /api/v1/research/jobs/{jobId}/results | Ranked results; 409 until completed |
| POST | /api/v1/research/jobs/{jobId}/cancel | 204; terminal cancellation revokes the lease |
| GET | /api/v1/openapi.json | Business API definition through Gateway |
| GET | /health | Gateway health |

Create a job; budget is the total trip budget for the couple, expressed in the supplied three-letter currency code. Duration is in days.

```http
POST http://localhost:8080/api/v1/research/jobs
Content-Type: application/json
Idempotency-Key: 8f1bc788-95aa-4cf7-a53b-5af3c012e9de
X-Correlation-ID: my-travel-request

{
  "destination": "Bali",
  "budget": 2500,
  "currency": "USD",
  "durationDays": 7,
  "origin": "Kolkata",
  "preferences": ["beaches", "quiet", "food"]
}
```

Example 202 body:

```json
{
  "jobId": "b748ab16-c127-4403-80c9-97bb55966cf7",
  "status": "Queued",
  "statusUrl": "/api/v1/research/jobs/b748ab16-c127-4403-80c9-97bb55966cf7",
  "resultsUrl": "/api/v1/research/jobs/b748ab16-c127-4403-80c9-97bb55966cf7/results"
}
```

Poll the returned status URL at roughly one-second intervals with backoff on 429. Statuses are strings:
`Queued → PreparingResearch → DiscoveringDestinations → CollectingSources → EvaluatingSources → RankingDestinations → Completed`.
`Failed` and `Cancelled` are terminal. Never interpret a 409 results response as completed work.

Results contain `jobId`, `destinations`, `warnings`, and `isMock`. Each destination includes rank, name, estimated cost, currency, score from 0–100, normalized score components, explanation, and supporting evidence. A compact result example is in [docs/examples.http](docs/examples.http); the complete schema is [docs/openapi.json](docs/openapi.json).

Send the same optional UUID `Idempotency-Key` when retrying creation: identical payloads return the same job; reusing the key with another payload returns 409. Without this header, every creation is a new job. Missing jobs return 404; malformed requests return 400 ProblemDetails; conflicts return 409 ProblemDetails. Successful cancellations return 204, including repeated cancellations. Cancelling an already completed/failed job returns 409. A valid `X-Correlation-ID` is preserved; invalid IDs are replaced.

Generate TypeScript types using a project-pinned version of `openapi-typescript`:

```shell
npx openapi-typescript http://localhost:8080/api/v1/openapi.json -o src/api/coupletravel.d.ts
```

`PublicApiBaseUrl` in Business Service controls the OpenAPI server URL (default `http://localhost:8080`). The checked-in specification is exported from the running service by the local smoke test.

## Build and test

```powershell
dotnet tool restore
dotnet build
dotnet test
```

Normal tests use mock provider transports and never require a real OpenAI request. PostgreSQL integration tests are explicitly skipped without a dedicated test database. They **truncate research tables in that database**, so use a disposable database:

```powershell
$env:COUPLETRAVEL_TEST_POSTGRES='Host=localhost;Port=5432;Database=coupletravel_tests;Username=coupletravel;Password=YOUR_TEST_PASSWORD'
dotnet test --logger trx --results-directory artifacts/test-results
```

Run a full HTTP smoke test with Python 3 and a different, dedicated database:

```powershell
dotnet build
$env:COUPLETRAVEL_SMOKE_POSTGRES='Host=localhost;Port=5432;Database=coupletravel_smoke;Username=coupletravel;Password=YOUR_TEST_PASSWORD'
python scripts/smoke.py
```

The smoke runner starts the four real service processes on loopback ports 18080–18083, forces mock providers, checks the public API and internal-route isolation, restarts Database Service, kills/replaces Business Service during a job, verifies lease recovery and cancellation, then stops all four processes. Logs and sample results go under ignored `artifacts/smoke/`; the public OpenAPI definition is refreshed under `docs/`.

Optional paid provider smoke test (explicit opt-in only):

```powershell
$env:COUPLETRAVEL_LIVE_PROVIDER='1'
$env:OpenAI__ApiKey='YOUR_API_KEY'
$env:OpenAI__Model='YOUR_ENABLED_MODEL'
dotnet test tests/CoupleTravel.ExternalGateway.Tests --filter Category=LiveProvider
Remove-Item Env:COUPLETRAVEL_LIVE_PROVIDER, Env:OpenAI__ApiKey, Env:OpenAI__Model
```

See [VALIDATION.md](VALIDATION.md) for actual verification outcomes and environment limitations.

## Run without Docker

Supply PostgreSQL separately. Start each API in a separate terminal using `dotnet run --project src/CoupleTravel.SERVICE -- --urls http://localhost:PORT`. Set these environment variables for the corresponding process:

| Service | Port | Overrides |
| --- | --- | --- |
| ExternalGateway | 8083 | Optional `ExternalConfigPath`; defaults to repository JSON |
| DatabaseService | 8082 | `ConnectionStrings__Travel` |
| BusinessService | 8081 | `Services__Database=http://localhost:8082/`, `Services__External=http://localhost:8083/` |
| Gateway | 8080 | `ReverseProxy__Clusters__business__Destinations__primary__Address=http://localhost:8081/` |

For migrations outside application startup:

```powershell
$env:COUPLETRAVEL_MIGRATIONS_CONNECTION='YOUR_DATABASE_CONNECTION_STRING'
dotnet ef database update --project src/CoupleTravel.DatabaseService
```

Disable `Database:ApplyMigrations` when migrations are applied by a deployment step. Other services never receive database credentials or execute EF operations.

## Observability and operating limits

All services emit structured JSON logs, propagate correlation IDs, and instrument ASP.NET Core and outbound HTTP. Workflow, tool, and database mutation spans use the `CoupleTravel` ActivitySource. Job IDs are propagated with internal calls. Set `OTEL_EXPORTER_OTLP_ENDPOINT` to enable OTLP export to your collector; none is required for local startup.

Custom metrics include active jobs, queued jobs, tool duration, and retries. Standard HTTP metrics cover database-service request and external request duration. Queue depth is sampled by idle worker slots; under full saturation the last sample remains until a slot polls again.

The initial limits are per container: four jobs, four destination branches per job, three active tools per job, twenty internal database operations, three OpenAI calls, and five searches. Configuration sections and distributed implications are described in [ARCHITECTURE.md](ARCHITECTURE.md).

Gateway currently allows 60 research/OpenAPI requests per client IP per minute, with no waiting queue. Downstream activity timeout is configured in YARP. Authentication is an extension point: this foundation is intended for local/private deployment; add authentication, job ownership authorization, and ingress protection before public use. CORS alone does not authorize users.

