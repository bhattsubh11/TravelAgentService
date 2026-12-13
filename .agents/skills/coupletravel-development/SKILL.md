---
name: coupletravel-development
description: >-
  Workflow, architecture guardrails, ASD-STE100 documentation rules, and build/test lessons
  for CoupleTravel AI (the .NET 10 middle tier and the React MVVM UI integration). Activate
  this skill before planning, editing contracts or services, running builds/tests, exporting
  OpenAPI, preparing UI cycle prompts, or writing documentation.
---

# CoupleTravel AI Development Skill

Follow this skill in every session so the project never deviates from the agreed architecture, contract, cycle order, or ASD-STE100 documentation standard.

## 1. Read the Memory and Specifications First

Before you plan or edit files, read these documents in order:

1. [docs/PROJECT_MEMORY.md](../../../docs/PROJECT_MEMORY.md) — product context, final decisions, and current cycle status.
2. [docs/CYCLE_MEMORY.md](../../../docs/CYCLE_MEMORY.md) — completed work per cycle and the ordered plan for Cycles 1 to 6.
3. [docs/ARCHITECTURE_SPEC.md](../../../docs/ARCHITECTURE_SPEC.md) — mandatory architectural invariants for both repositories.
4. [docs/INTEGRATION_SPEC.md](../../../docs/INTEGRATION_SPEC.md) — operations, routes, headers, and UI-to-middle-tier field mappings.
5. [docs/RESEARCH_PLAN.md](../../../docs/RESEARCH_PLAN.md) — for real search, agents, and ranking (Cycles R0 to R8).

If the task prepares or modifies UI code in `C:\ProjectsETF\TravelAgent\TravelAgent`, also read [references/ui-handoff-guide.md](./references/ui-handoff-guide.md).

---

## 2. Cycle Execution Protocol

1. **Work one cycle at a time.** Do not combine two cycles into one change.
2. **Respect the source of truth.** `libraries/CoupleTravel.Contracts/Research.cs` and `docs/openapi.json` define the contract. The UI adapts to the middle tier.
3. **Validate every cycle before stopping:**
   - Middle tier: build with zero warnings/errors, run unit tests, and re-export `docs/openapi.json` whenever a public DTO or route changes.
   - UI: run `npm run typecheck`, `npm run lint`, `npm test`, and `npm run build`.
4. **Update memory files at the end of every cycle:**
   - Record changed files and validation results in `docs/CYCLE_MEMORY.md`.
   - Update the status table and `Last updated` date in `docs/PROJECT_MEMORY.md`.
   - Add any new technical lesson to Section 5 of this `SKILL.md`.
5. **Stop at the validation gate** and wait for user approval before starting the next cycle.
6. **Research cycles:** implement only the named cycle. Update the status column in `RESEARCH_PLAN.md`. Ask before a paid API call or a commit.

---

## 3. Architectural Non-Negotiables

- **Gateway (`src/CoupleTravel.Gateway`)**: YARP routing, CORS, IP rate limiting, correlation IDs. No business logic, EF Core, or provider SDKs. Every new public route MUST be added explicitly to `src/CoupleTravel.Gateway/appsettings.json`.
- **Agent Service (`src/CoupleTravel.AgentService`)**: Internal only. Owns workers, orchestration, the tool harness, agents, collection, and ranking. No public route, host port, EF Core, or provider SDK.
- **Business Service (`src/CoupleTravel.BusinessService`)**:
  - Public actions MUST be implemented as `IOperationHandler<TInput, TOutput>` classes in `Operations/Operations.cs` and registered in `AddOperations()`.
  - Controllers MUST stay thin adapters that parse HTTP headers, invoke one operation handler, and format HTTP status codes (`202`, `200`, `204`, `400 ValidationProblemDetails`).
  - No direct PostgreSQL access (`Npgsql` / `DbContext`) and no direct provider SDKs (`OpenAI`). Use `IDatabaseServiceClient`.
  - It does not run agents or call the External Gateway. It delegates work through jobs.
- **Database Service (`src/CoupleTravel.DatabaseService`)**: Exclusive owner of PostgreSQL, EF Core migrations, row locks (`FOR UPDATE SKIP LOCKED`), leases, and fencing tokens.
- **External Gateway (`src/CoupleTravel.ExternalGateway`)**: Exclusive owner of external SDKs, API keys, provider retries, and outbound semaphores.
- **Ranking (`AgentService/Ranking/DestinationRankingService.cs`)**: Final scores MUST be deterministic C# weighted sums (`SourceWeights` = 5 values summing to `1.0`; `DestinationWeights` = 6 values summing to `1.0`). Mock outputs MUST set `isMock: true`.
- **Gatekeeper (from R2)**: User free text reaches only the gatekeeper. See `ARCHITECTURE_SPEC.md` Section 6A.
- **Paid calls**: Mock is the default mode. Live mode needs an explicit setting. Tests make no paid call.

---

## 4. ASD-STE100 Documentation Rules

All Markdown documents in this project MUST use Simplified Technical English (ASD-STE100):

1. Start each document with a short header (`Purpose`, `Status`, `Related files`) and a **Terms** list when domain terms appear.
2. Write short sentences (aim for 20 words or fewer). Use active voice and imperative verbs for instructions ("Run the build", not "The build should be executed").
3. Use one term for one concept everywhere:
   - **Middle tier** (the five .NET services), **UI** (the React app), **Gateway** (port 8080 entry point), **Job** (one research request and its state), **Operation** (one UI-callable action and its handler), **Mock** (synthetic test data).
4. Use Markdown tables for rules, routes, weights, settings, and decisions instead of long prose paragraphs.
5. State facts accurately. Distinguish verified local checks from unverified container or paid-provider checks.

---

## 5. Lessons Learned & Windows Runbook

Keep this section updated whenever you solve a build, test, OpenAPI, or tooling issue.

### 5.1 MSBuild in the Windows Sandbox
- Multi-node MSBuild (`dotnet build`) inside the sandbox can fail with `Build FAILED. 0 Warning(s) 0 Error(s)` when spawning worker nodes or attempting implicit NuGet restore without network access.
- **Fix:**
  1. Build with single-node and no node reuse:
     ```powershell
     dotnet build CoupleTravel.sln --no-restore --nologo -m:1 -nodeReuse:false
     ```
  2. Only when NuGet assets are missing or out of date (`MSB4018` in `ResolvePackageAssets`), run `dotnet restore CoupleTravel.sln --nologo` with `BypassSandbox: true`, then return to sandboxed `--no-restore` builds.

### 5.2 Running `dotnet test` (`vstest` Loopback IPC)
- On Windows, `vstest.console` connects to `testhost` over loopback TCP sockets. Inside a network-isolated sandbox this can hang for 90 seconds and abort with `vstest.console process failed to connect to testhost process`.
- **Fix:** Compile in the sandbox first, then run `dotnet test CoupleTravel.sln --no-build --nologo` with `BypassSandbox: true`.

### 5.3 Exporting `docs/openapi.json` Reliably
- Starting a background `dotnet` web server to scrape `/openapi/v1.json` is fragile across sandbox boundaries.
- **Fix:** `ApiTests.CreationReturnsAcceptedValidationAndProblemDetails` supports `EXPORT_OPENAPI_PATH` in-memory via `WebApplicationFactory<Program>`. Run:
  ```powershell
  $env:EXPORT_OPENAPI_PATH='c:\ProjectsETF\TravelAgentService\TravelAgentService\docs\openapi.json'; dotnet test tests\CoupleTravel.BusinessService.Tests --no-build --nologo --filter FullyQualifiedName~ApiTests
  ```
  Then inspect `git diff docs\openapi.json`.

### 5.4 Custom `JsonConverter<T>` Breaks Default OpenAPI Schemas
- Adding `[JsonConverter(typeof(...))]` to a contract type (such as `ExplanationConverter` on `Explanation` for legacy string backward compatibility) causes `System.Text.Json` / `Microsoft.AspNetCore.OpenApi` to emit an empty `{}` schema in `openapi.json`.
- **Fix:** Whenever a public contract type uses a custom `JsonConverter`, register an explicit schema in `ServiceDefaults.AddOpenApi` (`o.AddSchemaTransformer(...)` in `libraries/CoupleTravel.Common/ServiceDefaults.cs`) and verify the exported `docs/openapi.json` contains all required properties.

### 5.5 Never Touch the Host PostgreSQL Instance Without a Dedicated Test Database
- PostgreSQL integration tests (`COUPLETRAVEL_TEST_POSTGRES`) and `scripts/smoke.py` (`COUPLETRAVEL_SMOKE_POSTGRES`) **truncate research tables**.
- Never point them at a shared or default `localhost:5432` database unless the user explicitly provides a disposable test database connection string.

### 5.6 UI Origin Must Be `localhost`, Not `127.0.0.1`
- The Gateway CORS allows `http://localhost:5173` only. The command `npm run dev` binds to `127.0.0.1`. A page opened at `http://127.0.0.1:5173` sends a different origin, and the browser blocks the calls.
- **Fix:** Open `http://localhost:5173`. Start Vite with `--port 5173 --strictPort` so the port never changes. `start-ui.ps1` does both.

### 5.7 Containers Can Be Older Than the Code
- Docker Desktop restarts old containers (`restart: unless-stopped`). They can run code from before the last cycle.
- **Fix:** Run `start-middle-tier.ps1` (it uses `up -d --build`) before a live check. Confirm with `GET /api/v1/countries`.

### 5.8 Component Tests Do Not Check Layout
- The UI tests run in `jsdom`. They passed while three layout defects were visible.
- **Fix:** Check the screens in a real browser. Headless Microsoft Edge with `playwright-core` (installed in a temporary folder, not in the repository) works.

### 5.9 Site CSS Overrides Tailwind Utilities
- Rules in `src/styles.css` that are not in a layer win over Tailwind classes. Examples: `mt-5` on a paragraph gave `0px`, and `.field-control` removed `flex`.
- **Fix:** Use the `!` prefix on the class, or write a more specific CSS rule.

### 5.10 `409` on Results Has the Code `job_conflict`
- The Business Service does not forward `results_not_ready` from the Database Service.
- **Fix:** In the UI, use the status `409`, not the code.

### 5.11 UI Architecture Test and `.d.ts` Imports
- `src/test/architecture.test.ts` does not resolve `../api/schema` to `schema.d.ts`.
- **Fix:** Import `../api/schema.d.ts` with the extension.

### 5.12 First UI Test Run Can Time Out Under Load
- One full run had three 5 second timeouts. The next run passed.
- **Fix:** Run the tests again before you change code.

### 5.13 Windows PowerShell 5.1 and Docker Output
- `*>&1` or `2>&1` on `start-middle-tier.ps1` makes Docker progress text a terminating error. The script then reports `FAILED`.
- **Fix:** Run the script without a redirect.

### 5.14 Disposable PostgreSQL for Database Tests and `smoke.py`
- Start a temporary container on a free loopback port. Do not use the Compose database.
  ```powershell
  docker run -d --rm --name ct-throwaway -e POSTGRES_PASSWORD=throwaway -e POSTGRES_DB=ct_tests -p 127.0.0.1:56399:5432 postgres:18
  ```
- Create a second database for `smoke.py`. Stop the container after the run.
- `smoke.py` writes `docs/openapi.json` again. Check the difference.

### 5.15 Windows PowerShell 5.1 Breaks Quoted Native Arguments
- Windows PowerShell 5.1 does not escape double quotes in an argument to a native program. `psql` then got SQL text as many separate words.
- `setup.ps1 -Action check` failed at the database step for this reason.
- **Fix:**
  1. Send the SQL to `psql` on standard input (`Invoke-Query` in `setup.ps1`).
  2. Do not put double quotes in the `sh -c` command.
- The `postgres:18` image does not have `pgvector`. No current feature uses it.
- The check shows a warning for a missing `pgvector` and continues (user decision, 2026-12-12).
- Change the warning to an error when vector search starts to use `pgvector`.

### 5.16 Structured Output with the OpenAI SDK
- With SDK `2.15.0`, use `ChatResponseFormat.CreateJsonSchemaFormat(name, schema, jsonSchemaIsStrict: true)`.
- `MockLlmProvider` must return valid JSON for each schema name. Add an answer for each new schema.

### 5.17 Mixed Line Endings and Long Shell Commands
- Some source files use LF and others use CRLF. A script that edits files must match both.
- The Bash tool refuses a very long command on Windows. Write the file with the Write tool, then run a short command.

### 5.18 Smoke Tests and the Search Mode
- A collection run makes `55` searches. `compose-smoke.ps1` starts it only when the research results come from the mock search.
- `smoke.py` forces the mock search and turns the weekly schedule off.
- `smoke.py` writes `docs/openapi.json` with other character escapes. Restore the file when only escapes changed.

### 5.19 AI Calls in a Collection Run
- A run calls the AI from R5. `compose-smoke.ps1` skips the run when `OpenAI:Mode` or the search mode is live.
- A raw string that interpolates JSON fails with `CS9007` on many closing braces. Use `Replace` on a plain raw string.

### 5.20 Vitest Fails with a Lower-Case Drive Letter
- A run from `c:\...` or `/c/...` failed with `Vitest failed to find the current suite`. No test ran.
- **Fix:** In PowerShell, run `Set-Location C:\ProjectsETF\TravelAgent\TravelAgent` (capital `C`), then `npm test`.

### 5.21 Test Hosts and the Research Mode
- `Program.cs` of the Agent Service reads `Research:Mode` before the host is built. `ConfigureAppConfiguration` of a test host is too late.
- **Fix:** Use `UseSetting("Research:Mode", "Stored")`.

### 5.22 Gateway Rate Limit in `smoke.py`
- A long smoke run gets `429` from the Gateway (60 requests each minute).
- **Fix:** Call the Business Service port directly in the later steps.

### 5.23 Live Research Fails with `ai_failed`
- The log shows `provider_throttled`. This can also mean that the OpenAI account has no credit (`insufficient_quota`).
- **Fix:** Send one very small request to OpenAI and read `error.code`. Ask the user first, because it is a paid call.
- A failed attempt blocks the country for 24 hours. See `docs/LOW_LEVEL_DESIGN.md` Section 12.
