# Cycle Memory (Cycle 0 to Cycle 6)

Purpose: this document records the completed work in Cycle 0 and gives the step-by-step plan and validation rules for Cycle 1 through Cycle 6.
Style: ASD-STE100 (Simplified Technical English).
Last updated: 2026-12-13

## Document Map

| Document | Purpose |
| --- | --- |
| [`docs/PROJECT_MEMORY.md`](PROJECT_MEMORY.md) | Product context, final decisions, and overall cycle status. |
| [`docs/CYCLE_MEMORY.md`](CYCLE_MEMORY.md) | Cycle 0 implementation record and Cycles 1 to 6 plan (this file). |
| [`docs/ARCHITECTURE_SPEC.md`](ARCHITECTURE_SPEC.md) | Mandatory architectural invariants across the UI and middle tier. |
| [`docs/INTEGRATION_SPEC.md`](INTEGRATION_SPEC.md) | Operations, routes, payloads, and UI-to-middle-tier contract mapping. |
| [`docs/openapi.json`](openapi.json) | Exported OpenAPI 3.1 contract for TypeScript code generation. |
| [`.agents/skills/coupletravel-development/SKILL.md`](../.agents/skills/coupletravel-development/SKILL.md) | Workspace skill with lessons learned and Windows build/test runbook. |

## Terms

- **UI**: the React MVVM application in `C:\ProjectsETF\TravelAgent\TravelAgent`.
- **Middle tier**: the four .NET 10 services in `C:\ProjectsETF\TravelAgentService\TravelAgentService`.
- **Gateway**: the public YARP proxy on `http://localhost:8080`.
- **Operation**: one UI action routed to one `IOperationHandler<TInput, TOutput>`.
- **Validation gate**: the checks that must pass before the user approves a cycle and the next cycle starts.

---

## 1. Cycle 0 (Done): Middle-Tier Contract

Status: **Implemented and validated** (2026-12-11).

### 1.1 Changes made

| Area | File | What changed |
| --- | --- | --- |
| Request contract | `libraries/CoupleTravel.Contracts/Research.cs` | Added required `country` (`^[A-Z]{2}$`). Made `destination` optional (`2..120` characters when supplied). Added optional `departureDate` (`DateOnly`, must not be in the past). |
| Score contract | `libraries/CoupleTravel.Contracts/Research.cs` | Added `season` (default `0.5`) to `DestinationScores`. |
| Explanation contract | `libraries/CoupleTravel.Contracts/Research.cs` | Replaced the plain string `Explanation` with `Explanation(Summary, Highlights, Limitations)` and added `ExplanationConverter` so legacy string rows still deserialize. |
| Country contract | `libraries/CoupleTravel.Contracts/Research.cs` | Added `CountryInfo(Code, Name)`. |
| Operation handlers | `src/CoupleTravel.BusinessService/Operations/Operations.cs` | Added `IOperationHandler<TInput, TOutput>` and five handlers: `StartResearchHandler` (checks `country` against the allow-list), `GetJobStatusHandler`, `GetResultsHandler`, `CancelResearchHandler`, and `ListCountriesHandler`. |
| Controllers | `src/CoupleTravel.BusinessService/Controllers/ResearchController.cs` | Made `ResearchController` call the operation handlers only. Added `CountriesController` at `GET /api/v1/countries`. |
| Configuration | `src/CoupleTravel.BusinessService/appsettings.json`, `Program.cs` | Added `Countries:Supported` (`ID`, `TH`, `VN`, `JP`, `SG`) with startup validation. Updated `Ranking:DestinationWeights` to `[0.25, 0.25, 0.2, 0.1, 0.1, 0.1]`. |
| Gateway route | `src/CoupleTravel.Gateway/appsettings.json` | Added `/api/v1/countries` to the Gateway route allow-list. |
| Research & season | `src/CoupleTravel.BusinessService/Agents/Research/SeasonTable.cs`, `MockResearchAgent.cs` | Added `SeasonTable` (`0.9` best month, `0.6` adjacent month, `0.3` off-season, `0.5` neutral when date is omitted). Added whole-country candidate discovery when `destination` is omitted. |
| Ranking | `src/CoupleTravel.BusinessService/Agents/Ranking/DestinationRankingService.cs` | Applied the six destination weights (`budget 25%`, `romance 25%`, `preferences 20%`, `season 10%`, `convenience 10%`, `confidence 10%`) and built structured `Explanation` values. |
| OpenAPI | `libraries/CoupleTravel.Common/ServiceDefaults.cs`, `docs/openapi.json` | Added an OpenAPI schema transformer for `Explanation` and exported the updated `docs/openapi.json`. |
| Tests & scripts | `tests/*`, `scripts/smoke.py`, `scripts/compose-smoke.ps1`, `docs/examples.http` | Added tests for `GET /api/v1/countries`, unsupported country `400`, past `departureDate` `400`, whole-country discovery, season scores, structured explanation serialization, and Gateway `/api/v1/countries` routing. |

### 1.2 Validation completed

- `dotnet build CoupleTravel.sln`: passed (`0` warnings, `0` errors).
- `dotnet test CoupleTravel.sln`: `28` passed, `0` failed (`8` optional Postgres / live-OpenAI tests skipped).
- `docs/openapi.json`: exported and verified (`CountryInfo`, `Explanation`, `ValidationProblemDetails`, `ResearchRequest`, `DestinationScores.season`, and `/api/v1/countries`).

---

## 1A. Cycle 1 (Done): API Base in the UI

Status: **Implemented and validated** (2026-12-12). Approved by the user on 2026-12-12.
Method: the assistant edited the UI repository directly after the user asked to start Cycle 1. The rule in `PROJECT_MEMORY.md` Section 1 (edit only the middle-tier workspace) is not changed yet. The user must confirm this method.

### 1A.1 Changes made (UI repository)

| File | What changed |
| --- | --- |
| `.env.example` | Added `VITE_API_BASE_URL=http://localhost:8080`. The `.gitignore` already ignores `.env*` files. |
| `package.json` | Added dev dependency `openapi-typescript@7` and script `api:generate`. |
| `src/infrastructure/api/schema.d.ts` | Generated from `docs/openapi.json`. Run `npm run api:generate` after each contract change. |
| `src/infrastructure/api/apiError.ts` | Added `ApiError` (`status`, `code`, `fieldErrors`, `correlationId`, `retryAfterMs`) and the response parser. |
| `src/infrastructure/api/httpClient.ts` | Added `createHttpClient` with `request()` and `checkHealth()`. |
| `src/infrastructure/api/httpClient.test.ts` | Added 15 tests with a mocked `fetch`. |
| `src/vite-env.d.ts` | Added the type of `import.meta.env.VITE_API_BASE_URL`. |
| `src/app/providers/composition.ts` | Exports `apiClient`. Cycle 2 injects it into the HTTP service. The mock service stays wired until Cycle 6. |

### 1A.2 Client rules

| Rule | Detail |
| --- | --- |
| Error code | The code is the ProblemDetails `title` (for example `results_not_ready`). Status 429 gives `rate_limited`. Field errors give `validation_failed`. A network failure gives status `0` and `network_error`. |
| Correlation ID | The client sends a new `X-Correlation-ID` for each call. The caller can pass one ID for a whole user action. The client reads the ID from the `correlationId` body field first. |
| Field errors | Keys change to camelCase (`Request.DepartureDate` becomes `departureDate`). Index suffixes are removed. |
| Content-Type | The client sends it only with a body. On GET it would add a needless CORS preflight. |
| Abort | An aborted request throws the original `AbortError`, not an `ApiError`. |

### 1A.3 Validation completed

- `npm run typecheck`, `npm run lint`: passed.
- `npm test`: `54` passed (baseline was `39`). One run had 3 timeouts in old UI tests under load. The next run passed all tests.
- `npm run build`: passed.
- Live check: the Gateway ran on port 8080. `GET /health` returned `200 Healthy`. The response carried `Access-Control-Allow-Origin: http://localhost:5173`. The preflight allowed `x-correlation-id`, `idempotency-key`, and `content-type`. This check used HTTP requests, not a real browser.

### 1A.4 Findings for later

| Finding | Effect | Proposed action |
| --- | --- | --- |
| The Gateway CORS policy does not expose response headers. | The browser cannot read `Retry-After` or `X-Correlation-ID`. `retryAfterMs` is always empty in the browser. | Add `WithExposedHeaders("Retry-After", "X-Correlation-ID")` in `src/CoupleTravel.Gateway/Program.cs`. Needs user approval. Do it before Cycle 3. |
| The Gateway rate limiter sends no `Retry-After` header. | Status 429 gives no wait time. | The polling backoff uses its own delay in Cycle 3. Optional: set the header in `OnRejected`. |
| `npm audit` shows `cross-spawn` (critical, from `eslint`) and `minimatch` (low, from `openapi-typescript`). | Dev tools only. Not in the production bundle. | Run `npm audit fix` in a separate task. |

---

## 1B. Cycle 1A (Done): Start Scripts

Status: **Implemented and validated** (2026-12-12). Approved by the user on 2026-12-12.
Scope: tooling only. No contract, route, or UI source file changed.

### 1B.1 Changes made

| Repository | File | What it does |
| --- | --- | --- |
| Middle tier | `start-middle-tier.ps1` | Creates `.env` and the local External Gateway file from the examples if they are missing. Runs `setup.ps1 -Action start`. Waits for `GET /health` on the Gateway (default 180 seconds). `-Stop` runs `setup.ps1 -Action stop`. |
| UI | `start-ui.ps1` | Checks Node 22.12 or newer. Runs `npm ci` if needed. Creates `.env`. Fails if port `5173` is busy. Warns if the Gateway does not answer. Starts `npm run dev -- --port 5173 --strictPort` in a new window. Opens `http://localhost:5173`. `-NoBrowser` and `-Port` are available. |
| Both | `README.md` | Added a "Start with the script" section. |

### 1B.2 Validation completed

- Both scripts parse with `0` errors.
- `start-middle-tier.ps1`: rebuilt and started all five containers. Exit code `0`. A repeat run, `-Stop`, and a restart all worked. `GET /api/v1/countries` returned `ID, JP, SG, TH, VN`.
- `start-ui.ps1`: the dev server answered `200` on `http://localhost:5173`. A second run failed with a clear "port in use" message and exit code `1`.
- The Gateway answered `Access-Control-Allow-Origin: http://localhost:5173`.
- Not tested: a missing Node, a Node older than 22.12, and a Docker Desktop that is off.

### 1B.3 Notes

| Note | Detail |
| --- | --- |
| Old containers | The containers on this machine were 3 weeks old and did not have the Cycle 0 code. The first script run rebuilt them. The `postgres-data` volume was not changed. |
| CORS origin | The Gateway allows `http://localhost:5173` only. `npm run dev` binds to `127.0.0.1`. Open the UI with `localhost`. |

---

## 1C. Cycle 2 (Done): Start Research and Country List

Status: **Implemented and validated** (2026-12-12). Approved by the user on 2026-12-12.

### 1C.1 Changes made (UI repository)

| Area | Files | What changed |
| --- | --- | --- |
| Contract types | `core/model/travel.ts`, `core/model/validation.ts`, `core/application/contracts.ts` | `TravelSearchRequest` now matches `ResearchRequest`. Limits match the middle tier. Added `CountryInfo` and `listCountries()`. `startResearch` returns `{ jobId }`. |
| Errors | `core/application/errors.ts`, `infrastructure/api/apiError.ts` | Added `ServiceError` (base of `ApiError`) and `FeatureUnavailableError`. UI modules read errors without importing infrastructure. |
| Adapter | `infrastructure/services/HttpTravelDiscoveryService.ts` (and test) | Implements `listCountries` and `startResearch`. Keeps one `Idempotency-Key` for retries of the same request. |
| Wiring | `app/providers/composition.ts` | Uses the HTTP service only. The mock is not wired. |
| Form | `UIModules/Discovery/*`, `styles.css` | Countries come from the API. Added optional destination and origin, budget with currency, and free-text preferences. Server field errors show on the field. |
| Research page | `UIModules/Research/*` | Shows "Your research job `<id>` was created. Live progress is coming in the next step." |
| Mock | `MockTravelDiscoveryService.ts`, `sampleRankings.ts` | Adapted to the new request type only, so it compiles and its tests pass. Cycle 6 deletes it. |

### 1C.2 User decision

The user chose this: after a job is created, the research page shows a notice. The user cannot go further until Cycles 3 and 4.

### 1C.3 Validation completed

- `npm run typecheck`, `npm run lint`, `npm run format:check`, `npm run build`: passed.
- `npm test`: `72` passed.
- Live check against the Docker stack, with the real HTTP service: countries `ID, JP, SG, TH, VN`; a job was accepted and read back as stored (`PreparingResearch`); a retry with the same key returned the same job; status `400` gave field errors for `country`, `departureDate`, and `budget`.
- Not tested: a real browser session.

### 1C.4 Known limits

| Limit | Planned fix |
| --- | --- |
| The research page cannot show progress. | Cycle 3. |
| `/research/<any id>` shows the "created" notice, also for an unknown ID. | Cycle 3 reads the real status and handles `404`. |
| Sample rankings and the mock are still in the code. | Cycle 6. |

---

## 1D. Cycle 3 (Done): Job Status and Polling

Status: **Implemented and validated** (2026-12-12). Approved by the user on 2026-12-12.

### 1D.1 Changes made (UI repository)

| Area | Files | What changed |
| --- | --- | --- |
| Job model | `core/model/travel.ts` | `ResearchJob` uses the nine middle-tier statuses, `attempt`, `errorCode`, and `stages[]`. |
| Adapter | `HttpTravelDiscoveryService.ts` | `getResearchStatus` reads `GET /api/v1/research/jobs/{jobId}`. A `404` gives `null`. |
| Polling | `HttpResearchUpdates.ts` (and test) | Polls each 1000 ms. No overlap. On `429`, `5xx`, or network errors the delay doubles (maximum 30 s, or `Retry-After` if longer). Stops on a final status, on unsubscribe, on other errors, and after 8 failures in sequence. |
| Research page | `UIModules/Research/*` | Stage list with times, progress, `attempt` notice, Failed, Cancelled, and not-found states. A Completed job opens `/rankings/:jobId`. |
| Rankings page | `UIModules/Rankings/*` | Handles the new statuses. Shows "Rankings are coming in the next step." until Cycle 4. |
| Money | `shared/lib/utils.ts` | Added `formatMoney` so the research page shows the job currency. |
| Mock | `MockTravelDiscoveryService.ts`, `browserJobStore.ts` | Adapted to the new job model only. Not wired. Cycle 6 deletes it. |

### 1D.2 Validation completed

- `npm run typecheck`, `npm run lint`, `npm run format:check`, `npm run build`: passed.
- `npm test`: `87` passed. Fake timers cover progression, `429` backoff, `Retry-After`, give-up, and unsubscribe.
- Live check with the real adapters: a job went from `Queued` to `Completed` with stage history. Unknown IDs gave not-found.
- Not tested: a real browser session.

### 1D.3 Known limits

| Limit | Detail |
| --- | --- |
| Rate limit | Polling each second uses the full Gateway limit of 60 requests per minute. A job that runs more than about one minute will get `429`, and the UI then slows down. |
| Fast mock agent | A job can finish in less than one second. The stage list can be visible only for a moment. |
| Cancel button | The button shows a "coming in a later step" message until Cycle 5. |
| Failed message | The page shows the raw `errorCode`. Cycle 5 adds clear messages. |

---

## 1E. Cycle 4 (Done): Ranked Results and Currency Format

Status: **Implemented and validated** (2026-12-12). Approved by the user on 2026-12-12.

### 1E.1 Changes made (UI repository)

| Area | Files | What changed |
| --- | --- | --- |
| Result model | `core/model/travel.ts`, `core/application/contracts.ts` | `ResearchResults` with `warnings` and `isMock`. Each destination has `estimatedCost` (can be `null`), `currency`, six score parts, explanation, and evidence. `getRankedResults` returns `null` when results are not ready. |
| Adapter | `HttpTravelDiscoveryService.ts` | Reads `GET /api/v1/research/jobs/{jobId}/results`. A `409` gives `null`. |
| Rankings page | `UIModules/Rankings/*` | Shows six score parts, explanation, evidence, warnings, and the mock notice. Sorts by rank or cost. The budget filter leaves out unknown costs. |
| Money | `shared/lib/utils.ts` | `formatMoney` with the job currency. Removed `formatInr`. |
| Images | `useRankingsViewModel.ts` | Local image by country code. A default image is used for other countries. |
| Test fixture | `src/test/results.fixture.json` | A real payload from the middle tier. |
| Mock | `sampleRankings.ts`, `MockTravelDiscoveryService.ts` | Adapted to the new result shape only. Not wired. Cycle 6 deletes it. |

### 1E.2 Notes

| Note | Detail |
| --- | --- |
| `409` code | The Business Service returns the code `job_conflict` for a `409` from the Database Service, not `results_not_ready`. The UI uses the status `409` only. |
| Preference chips | The old "preference match" chips are gone. The middle tier does not send matched preferences. The `preferences` score part replaces them. |

### 1E.3 Validation completed

- `npm run typecheck`, `npm run lint`, `npm run format:check`, `npm run build`: passed.
- `npm test`: `94` passed.
- Live check: an early results request gave "not ready". Completed jobs gave four destinations with costs in `EUR` and `JPY`, six score parts, one warning, and `isMock: true`.
- Not tested: a real browser session.

---

## 1F. Cycle 5 (Done): Cancel and Failure States

Status: **Implemented and validated** (2026-12-12). Approved by the user on 2026-12-12.

### 1F.1 Changes made (UI repository)

| Area | Files | What changed |
| --- | --- | --- |
| Cancel | `HttpTravelDiscoveryService.ts`, `core/application/contracts.ts` | Calls `POST /api/v1/research/jobs/{jobId}/cancel`, then reads the job. A `409` shows the true final state. A `404` shows not-found. |
| Polling | `HttpResearchUpdates.ts`, `contracts.ts` | Reports each planned retry (`delayMs`, `rateLimited`). |
| Research page | `UIModules/Research/*` | Polling stops during a cancel request. Shows "Trying again in N seconds". The Failed screen shows a message for the `errorCode`. |
| Errors | `core/application/errors.ts` | Removed `FeatureUnavailableError`. No feature is unavailable now. |

### 1F.2 Error codes

The middle tier writes `research_failed`, `job_timeout`, and `attempt_limit` to a failed job. The UI also maps `no_supported_destinations`, `downstream_unavailable`, and `operation_timeout`. A failure inside research becomes `research_failed`.

### 1F.3 Validation completed

- `npm run typecheck`, `npm run lint`, `npm run format:check`, `npm run build`: passed.
- `npm test`: `99` passed.
- Live cancel: an active job became `Cancelled` and stayed so after 4 seconds, with no results. A cancel of a completed job showed `Completed`. An unknown job gave not-found.
- Live failure: with `external-gateway` stopped, a job became `Failed` with `research_failed`. The container was started again and was healthy.
- Not tested: a real browser session.

---

## 1G. Cycle 6 (Done): Remove UI Mocks and End-to-End Check

Status: **Implemented and validated** (2026-12-12). Waiting for user sign-off.

### 1G.1 Changes made (UI repository)

| Area | What changed |
| --- | --- |
| Deleted | `MockTravelDiscoveryService.ts` and its test, `sampleRankings.ts`, `browserJobStore.ts`. |
| Unused types | Removed `JobStore`, `Clock`, `Scheduler`, `persistedRequestSchema`, `TravelDestination`, `TravelPreference`, and the sample destination catalog. |
| Copy | Removed fixed "simulation" and "sample" text. Only `isMock` shows the mock notice (rankings page). |
| Layout | Fixed the country box arrow, the narrow budget box on phones, and the form note that touched the input. |
| Documents | Rewrote `README.md` and `ARCHITECTURE.md` in ASD-STE100. |

### 1G.2 Validation completed

- UI: `npm run typecheck`, `npm run lint`, `npm run format:check`, `npm run build` passed. `npm test`: `90` passed.
- Middle tier: `dotnet build` with `0` warnings. `dotnet test`: `28` passed, `8` skipped. `compose-smoke.ps1` passed. `smoke.py` was not run, because it truncates tables.
- End to end in headless Microsoft Edge: countries, search, rankings, details, page refresh, field validation, cancel (`204`), not-found, and no horizontal scroll at 390 pixels. No CORS errors.
- Not tested: other browsers, keyboard-only use, and a screen reader.

---

## 1H. Research Cycle R0 (Done): Documents for Real Research

Status: **Implemented** (2026-12-12). The user committed it as `038b0bc`.
Plan: [`RESEARCH_PLAN.md`](RESEARCH_PLAN.md). Cycles R1 to R8 are in that file.

### 1H.1 Changes made

| File | What changed |
| --- | --- |
| `docs/ARCHITECTURE_SPEC.md` | Added the rollout table, the Agent Service, the new topology and ownership rules, score sources, and Section 6A (gatekeeper, collection, cost). |
| `ARCHITECTURE.md` | Kept the current design. Added Section 8 (target design). |
| `docs/INTEGRATION_SPEC.md` | Added Section 3.6 (UI-visible changes). Corrected flow step 5. Updated Section 8. |
| `AGENTS.md` | Removed the temporary priority note. Four services now, five from R1. |
| `.agents/skills/coupletravel-development/SKILL.md` | Added the plan to the reading list, the Agent Service rules, and the research cycle rule. |
| `docs/PROJECT_MEMORY.md`, `docs/RESEARCH_PLAN.md` | Updated the state, the open points, and the R0 status. |

### 1H.2 Validation

- The done condition is "The documents agree". The assistant searched the edited files for old statements.
- No code, contract, or route changed. No build, test, or smoke run was necessary. `docs/openapi.json` did not change.

### 1H.3 Known limits

- `README.md` and `VALIDATION.md` describe the four current services. R1 must update them.
- `docs/DEPLOYMENT_GUIDE.md` was already out of date. R0 did not edit it.
- The specification states rules that the code does not follow yet. Its rollout table names the cycle for each rule.

---

## 1I. Research Cycle R1 (Done): Agent Service

Status: **Implemented and validated** (2026-12-12). Committed on 2026-12-12.

### 1I.1 Changes made

| Area | What changed |
| --- | --- |
| New service | `src/CoupleTravel.AgentService` with `Agents/`, `Harness/`, `Orchestration/`, `Ranking/`, `Workers/`, `Clients/`, `Application/`. |
| Moved | Agents, tool harness, ranking, `ResearchWorker`, worker, tool, concurrency, and ranking options. Only names changed. |
| Business Service | Public operations only. No worker, no agents, no External Gateway client. |
| Database client | Split. Business Service has the four public job calls. Agent Service has the six worker calls. |
| Shared code | `ServiceClient` moved to `libraries/CoupleTravel.Common/ServiceClient.cs`. |
| Configuration | `Concurrency:BusinessService` is now `Concurrency:AgentService`. `Worker`, `Tools`, `Ranking`, and `Services:External` moved to the Agent Service settings. |
| Runtime | `docker/agent.Dockerfile`, `compose.yaml` (`agent-service`, no host port), `setup.ps1`, `start-middle-tier.ps1` text. |
| Scripts | `compose-smoke.ps1` checks the Agent Service. `smoke.py` starts five services and kills the Agent Service in the crash test. |
| Tests | New `tests/CoupleTravel.AgentService.Tests` (harness, ranking, worker, and one new startup test). |
| Documents | `README.md`, `ARCHITECTURE.md`, `VALIDATION.md`, `AGENTS.md`, the specifications, the skill file, and memory files. |

The CI workflow did not change. It builds and tests the whole solution and starts all Compose services.

### 1I.2 Validation completed

| Check | Result |
| --- | --- |
| Build | `0` warnings, `0` errors. |
| `dotnet test` | `29` passed, `8` skipped. |
| Database tests on a disposable database | `11` passed. |
| `smoke.py` on a disposable database | Passed, including Agent Service crash and lease recovery. |
| `compose-smoke.ps1` | Passed (4 destinations, mock). |
| Same results | Three fixed requests gave identical results before and after R1. Job IDs and times were ignored. |
| Public contract | The exported OpenAPI is identical to `docs/openapi.json`. |

### 1I.3 Known limits

| Limit | Detail |
| --- | --- |
| Full check script | Fixed after R1 (2026-12-12). `setup.ps1 -Action check` passes against the running stack (skill file Section 5.15). |
| Deployment guide | `docs/DEPLOYMENT_GUIDE.md` does not include the Agent Service. It was already out of date. |
| Old setting name | A local override of `Concurrency:BusinessService` no longer has an effect. |

---

## 1J. Research Cycle R2 (Done): Gatekeeper and Structured Output

Status: **Implemented and validated** (2026-12-12). Committed by the user as `ce543d5`.

### 1J.1 Changes made

| Area | What changed |
| --- | --- |
| Gatekeeper | New `AgentService/Agents/GatekeeperAgent.cs` (code layer and AI layer) and tool `llm.guard` (`Harness/GuardTool.cs`). The orchestrator calls it before research. |
| Search queries | New `Agents/TravelTopics.cs`. The mock agent no longer copies `destination` or `preferences` into a query. New record `Place(Name, SearchName)`. |
| Contract (internal) | `LlmRequest` has `Instructions` and `Schema`. Public DTOs and `docs/openapi.json` did not change. |
| OpenAI adapter | Strict JSON schema output. A refusal or a cut-off answer is a provider failure. |
| Mock model | Allows all text for the schema `guard_verdict`. |
| Errors | `ResearchWorker` stores `request_rejected` or `downstream_unavailable`. |
| Timeouts | AI only: `ProviderPolicy:OpenAITimeoutSeconds` `60`, `Tools:AiTimeoutSeconds` `70`, Agent Service client `80`. |
| Smoke | `compose-smoke.ps1` also checks that a link is rejected. |
| UI | `Research/Models/research.ts` has a message for `request_rejected`. |

### 1J.2 Validation completed

| Check | Result |
| --- | --- |
| Build | `0` warnings, `0` errors. |
| `dotnet test` | `58` passed, `8` skipped. |
| `compose-smoke.ps1` | Passed (mock): 4 destinations, and the link request failed with `request_rejected`. |
| UI | Type check, lint, `90` tests, and build passed. |
| Paid API calls | Not run. |

### 1J.3 Known limits

| Limit | Detail |
| --- | --- |
| AI layer not tried live | Tests use a stub for the AI answer. They prove the flow, not the judgement of the model. |
| Mock mode | Attack text in plain words passes. Only the code layer blocks input. Mock mode sends no text to a model. |
| Strict characters | A preference with `:` or `@` is rejected. |
| Later checks | Checks of planner questions, page text, and AI notes start in R5. |
| AI cost limit | Each job makes at most one check for each attempt, with at most 1,000 output tokens. No cost counter exists yet. R4 or R5 must add one for collection runs. |
| Source IDs | Mock source links changed, because the query changed. Scores and order did not change. |

---

## 1K. Research Cycle R3 (Done): Tavily Web Search

Status: **Implemented and validated** (2026-12-12). Committed by the user as `ce543d5`.

### 1K.1 Changes made

| Area | What changed |
| --- | --- |
| Adapter | New `ExternalGateway/Providers/WebSearch/TavilySearchProvider.cs`. A plain `HttpClient`, no redirects. |
| Request | One basic search (one credit). Automatic parameters off. No answer, no full page text. Published date asked. |
| Excluded sites | `reddit.com`, `linkedin.com`, `youtube.com`, `youtu.be`. The request names them, and the adapter removes them again. |
| Response | Only `http` and `https` links. Title at most `300` characters, short text at most `1000`. `IsMock` is `false`. |
| Errors | An error status becomes `ProviderFailure` with `Retry-After`. A network error gives `502`. An unreadable answer is not retried. The provider body is never logged or returned. |
| Configuration | `WebSearch:Mode` is `Mock` (default) or `Tavily`. `Tavily` mode needs `WebSearch:ApiKey`, else the service does not start. The example file has the block. |
| Mock warning | `MockResearchAgent` now states that only `example.com` links are synthetic. It adds a warning when a link is real. |
| Contract | `docs/openapi.json` and the public DTOs did not change. |

### 1K.2 Validation completed

| Check | Result |
| --- | --- |
| Build | `0` warnings, `0` errors. |
| `dotnet test` | `72` passed, `9` skipped (7 database tests, 2 live tests). |
| `compose-smoke.ps1` | Passed (mock) on rebuilt containers. |
| Live search | Passed. One Tavily search for `Ubud travel guide` through a local External Gateway returned `5` real links. The user approved it. |
| UI and database tests | Not run. The UI and the Database Service did not change. |

### 1K.3 Known limits

| Limit | Detail |
| --- | --- |
| No monthly count | The stop at `1,000` searches needs storage in the Database Service (R4). Tavily itself refuses calls over the plan. That gives `provider_error`. |
| Repeats | The live search returned two copies of one article and a comment feed page. R4 must remove repeats. |
| Dates | Most live results had no published date. R4 must use the date of collection for the 180 day rule. |
| Mixed data | In `Tavily` mode, a job shows real links with mock costs and scores. The results stay marked as mock. |

---

## 1L. Research Cycle R4 (Done): Storage and Weekly Collector

Status: **Implemented and validated** (2026-12-13). Committed by the user as `adfa3c1`.

### 1L.1 Decisions by the user (2026-12-13)

| Topic | Decision |
| --- | --- |
| Safety list | Leave out `AF`, `IL`, `IQ`, `IR`, `KP`, `LB`, `MM`, `PK`, `PS`, `SY`, `YE`. The assistant proposed the list from its own knowledge, not from a live advisory. |
| Website list | Keep 5 countries until R7. Save the full list now. |

### 1L.2 Changes made

| Area | What changed |
| --- | --- |
| Contract (internal) | New `Contracts/Collection.cs`. Public DTOs and `docs/openapi.json` did not change. |
| Database Service | Migration `StoredContent` (`ContentItems`, `CollectionRuns`, `SearchUsage`), `CollectionRepository`, and `internal/v1/collection` routes. |
| Collector | `AgentService/Collection/` (fixed questions, repeat removal, run steps) and `Workers/CollectionWorker.cs`. |
| Manual run | `POST internal/v1/collection/runs` on the Agent Service. The Gateway has no route to it. |
| Monthly count | Each web search reserves one unit first, also in research jobs. A mock search gives it back. |
| Country lists | Business Service: `Countries:Collectable` (40) and `Countries:Excluded` (11), checked at startup. Agent Service: weekly group (11). |
| Season table | Added `IN`, `AE`, `MY`, `MV`, `LK`, `NP`. These months are rules of thumb. |
| Settings | `COLLECTION_ENABLED` in `.env.example` and `compose.yaml`. Default `false`. |
| Smoke | Both smoke scripts run a collection. `smoke.py` now forces the mock search. |

### 1L.3 Rules that the plan did not state

| Rule | Reason |
| --- | --- |
| The 180 days count from the last find, not from the published date. | Most results have no published date. |
| A run with mock data only deletes mock items only. | A mock run must not remove real data. |
| A failed weekly run also waits 7 days. | An automatic retry could use the monthly searches. |
| A country without content makes the run fail. | A failed run deletes nothing. |
| Two results are a repeat when the link matches, or the site and a long title match. | R3 found two copies of one article. |

### 1L.4 Validation completed

| Check | Result |
| --- | --- |
| Build | `0` warnings, `0` errors. |
| `dotnet test` with a disposable database | `94` passed, `2` skipped (live provider tests). |
| `smoke.py` on a disposable database | Passed. One country: `5` searches, `15` items. |
| `compose-smoke.ps1` | Passed (mock). Full run: `55` searches, `165` mock items, `11` countries. |
| Public surface | `GET /api/v1/countries` still returns 5. The Gateway returns `404` for the collection route. |
| Paid calls | Not run. |
| UI | Not changed. UI checks not run. |

### 1L.5 Known limits

| Limit | Detail |
| --- | --- |
| No live run | The collector has not stored real Tavily results. Repeat removal is tested with examples only. |
| Excluded sites | The Tavily adapter removes them. The collector does not check again. |
| Weekly schedule | Not tested with the worker over time. The due rule is tested in the database tests. |
| Provider retries | The External Gateway can retry a search. The count records one unit. |
| Page text | No gatekeeper check yet. No AI reads stored text before R5. |
| AI cost limit | R4 makes no AI call. R5 must add the `$0.50` limit for a run. |
| Manual run | It takes the weekly group only. |

---

## 1M. Research Cycle R5 (Done): Note Reader and Search Planner

Status: **Implemented and validated** (2026-12-13). Committed by the user as `21d964e`.

### 1M.1 Decision by the user (2026-12-13)

| Topic | Decision |
| --- | --- |
| Romance score | Keep it for now. The note reader rates romance. |

### 1M.2 Changes made

| Area | What changed |
| --- | --- |
| Contracts (internal) | Note, unread item, and known place records. `LlmRequest.MaxOutputTokens`. `LlmResponse` token counts. Public DTOs and `docs/openapi.json` did not change. |
| Database Service | Migration `PlaceNotes`: tables `PlaceNotes` and `CollectionQuestions`, item `ReadState`, run `NotesAdded` and `AiCostUsd`. Routes for unread items, notes, and knowledge. |
| Agents | `NoteExtractorAgent`, `SearchPlannerAgent`. The gatekeeper also checks page text and planner questions. |
| Harness | `LlmTool` (`llm.guard`, `llm.plan`, `llm.extract`) replaces `GuardTool`. `AiBudget` holds the cost limit. |
| Ranking | `TrendValue`. |
| Collector | Read, plan, search, and read again. |
| External Gateway | Output token limit, token counts, and mock answers for the new schemas. |
| Settings | Agent Service: `Ai`, `Collection:PlannedSearchesPerCountry`, `MaxItemsReadPerCountry`, `MaxToolCallsPerRun`. |
| Smoke | Both scripts report notes. `compose-smoke.ps1` skips the run when OpenAI or search is live. |

### 1M.3 Rules that the plan did not state

| Rule | Reason |
| --- | --- |
| A note has no free text. | Page text cannot pass instructions to a later step or to the screen. |
| The daily cost is in USD for one traveller. | One unit is simpler for the R6 formula. |
| An item is read one time. | A second read costs money and gives the same facts. |
| A failed AI step makes the run fail. | A failed run deletes nothing. |
| A mock model does not mark real items as read. | A live model must read them later. |

### 1M.4 Validation completed

| Check | Result |
| --- | --- |
| Build | `0` warnings, `0` errors. |
| `dotnet test` with a disposable database | `110` passed, `2` skipped (live provider tests). |
| `smoke.py` on a disposable database | Passed. One country: `6` searches, `18` items, `18` notes. |
| `compose-smoke.ps1` | Passed (mock). `66` searches, `33` new items, `198` notes, AI cost `0`. |
| Paid calls | Not run. |
| UI | Not changed. UI checks not run. |

### 1M.5 Known limits

| Limit | Detail |
| --- | --- |
| No live AI run | Tests use stub answers. The quality of the notes, questions, and page checks is not known. |
| Place check | It proves that the words are in the text. It does not prove that the words are a place. |
| Spellings | Two spellings of one place become two places. |
| Mock notes | The local database holds `198` mock notes. When real notes exist for a country, mock notes do not count. |
| Cost count | A failed call counts as its worst case. The count is per run. The OpenAI monthly budget is the outer limit. |
| Run time | A live run makes many AI calls in turn. A manual run can take several minutes. |

---

## 1N. Research Cycle R6 (Done): Ranking from Stored Data

Status: **Implemented and validated** (2026-12-13). Committed by the user as `6dc901d` (middle tier) and `e759e38` (UI).

### 1N.1 Decisions by the user (2026-12-13)

| Topic | Decision |
| --- | --- |
| Travellers | Show the cost for one person by default. The search form has a traveller stepper. The budget covers all travellers. |
| Preferences | A fixed list only. |

### 1N.2 Changes made

| Area | What changed |
| --- | --- |
| Contract (public) | `ResearchRequest.Travellers` (`1..20`, default `1`). Preferences must be fixed topics. `TravelTopics` moved to Contracts. `docs/openapi.json` has `travellers`. |
| Contract (internal) | New `Contracts/Content.cs`. |
| Database Service | Route `GET internal/v1/collection/content/{country}`. No migration. |
| Agent Service | `StoredResearchAgent`, `PlaceScores`, `CurrencyTable`. Setting `Research:Mode`. Error code `too_little_content`. `MockRankingAgent` is now `RankingAgent`. |
| Settings | `RESEARCH_MODE` in `.env.example` and `compose.yaml`. |
| Smoke | `smoke.py` seeds invented real items and checks the `Stored` mode. `compose-smoke.ps1` now sends the link in `destination`. |
| UI | Traveller stepper, 14 preference chips, no own-preference box, group cost and cost per person, message for `too_little_content`. "For two" text is gone from the form, the card, and the result heading. |

### 1N.3 Rules that the plan did not state

| Rule | Reason |
| --- | --- |
| Stored mode is a setting. | The default stays mock. An empty database would break the website. |
| Item age counts back from the newest stored date. | The same data then gives the same result on each day. |
| The daily cost is the median. | One wrong value has little effect. |
| At most 10 places and 5 sources for each. | The result page stays short. |

### 1N.4 Validation completed

| Check | Result |
| --- | --- |
| Build | `0` warnings, `0` errors. |
| `dotnet test` with a disposable database | `120` passed, `2` skipped (live provider tests). |
| `smoke.py` on a disposable database | Passed, with the `Stored` check (same result twice, no mock data). |
| `compose-smoke.ps1` | Passed (mock) on rebuilt containers. |
| UI | Type check, lint, `91` tests, and build passed. Screens checked in Edge at `1280` and `390` pixels. |
| Paid calls | Not run. |

### 1N.5 Known limits

| Limit | Detail |
| --- | --- |
| No live content | `Stored` mode was tested with invented items only. The quality of real rankings is not known. |
| Exchange rates | Fixed and rounded. |
| Destination match | A text that names two places keeps both. |
| Preferences in results | A topic counts when one note has it. Places with many notes match more often. |
| Mock cost | Mock costs follow the budget. They do not change with the traveller count. |
| Couples wording | The page header, footer, pictures, and the romance score stay. |

---

## 1O. Research Cycle R7 (Done): Research on Demand and Wait Screen

Status: **Implemented and validated** (2026-12-13). Committed by the user as `95490b8` (middle tier) and `9b52bf5` (UI).

### 1O.1 Changes made

| Area | What changed |
| --- | --- |
| Contract (public) | New job status `WaitingForCollection`. `ListCountries` returns 40 countries. |
| Contract (internal) | Trigger `OnDemand`. `CountryDataRequest`, `CountryDataPlan`, `CountryDataState`. |
| Database Service | Route `POST internal/v1/collection/country-data`. On-demand runs of different countries can run together. No migration. |
| Agent Service | `CountryCollections`, `StoredCountryData`. A waiting job gives its worker slot back. Setting `Collection:OtherCountries`. |
| Business Service | `Countries:Supported` is removed. `Countries:Collectable` is the public list. |
| Smoke | `smoke.py` checks a new country in `Stored` mode. |
| UI | Wait message and wait step. Poll each 2 seconds. Three new error messages. Country names from the list. The progress page shows the real traveller count (it showed "2 travellers"). |

### 1O.2 Rules that the plan did not state

| Rule | Reason |
| --- | --- |
| One on-demand attempt for each country in 24 hours. | A country with little content would use 10 searches on each request. |
| Old content that cannot be refreshed is ranked with a warning. | An old result helps more than a failure. The user can change this. |
| A waiting job holds no worker slot. | Fast searches are never blocked. |
| The wait has its own time limit of 900 seconds. | A collection with AI calls can take more than 300 seconds. |
| A refresh of old content also counts in the 5 each day. | It costs the same as a new country. |

### 1O.3 Validation completed

| Check | Result |
| --- | --- |
| Build | `0` warnings, `0` errors. |
| `dotnet test` with a disposable database | `132` passed, `2` skipped (live provider tests). |
| `smoke.py` on a disposable database | Passed. A new country showed `WaitingForCollection`. The next search did not wait. |
| `compose-smoke.ps1` | Passed (mock). |
| UI | `typecheck`, `lint`, `94` tests, and `build` passed. |
| Real browser | Not checked. |
| Paid calls | Not run. |

### 1O.4 Known limits

| Limit | Detail |
| --- | --- |
| No live run | The real wait time and the content quality of a new country are not known. |
| Waiting jobs | Their number has no limit. Each one renews its lease each 15 seconds. |
| Service restart | A collection that stops with its service is marked `abandoned` after 300 seconds. Waiting jobs then start it again. |
| Daily limit | The day is the UTC day. |

---

## 1P. Live Test of Real Research (2026-12-13)

Status: **First run done.** The user approved the paid calls. No code changed.

### 1P.1 Setup

| Item | Value |
| --- | --- |
| Providers | OpenAI `gpt-6-luna`, Tavily basic search |
| Research mode | `Stored` |
| Limits | OpenAI budget 3 USD (user). App limit 0.50 USD for each run. |
| Countries | Singapore (chosen test), India (the user also searched it) |

### 1P.2 Runs

| Run | Result |
| --- | --- |
| Singapore, first try | Failed (`ai_failed`, job `collection_failed`). OpenAI answered `insufficient_quota`. 5 searches used, 44 items saved. |
| Singapore, after the credit worked | 4 min 41 s. 9 searches. 48 new items. 201 notes. 0.0152 USD. |
| India | 3 min 11 s. 9 searches. 87 new items. 217 notes. 0.0182 USD. |

Tavily count for 2026-12: 26 of 1,000.
The failed run `c65a7b7b` has `ErrorCode = abandoned` to remove the 24-hour block.

### 1P.3 Quality against the targets

| Target | Result |
| --- | --- |
| Wait under 5 minutes | Pass. |
| Daily cost within about 50% | Fail. Singapore: 0 of 201 notes have a cost, although 21 of 92 items mention money. India: only one of the top 10 had a cost. |
| Romance rating present | Fail. Singapore: 8 of 201 notes. |
| No duplicate places | Fail. Examples: Sentosa / Sentosa Island, three spellings of Universal Studios, Majuli / Majuli Island. |
| Sensible order | Likely fail. A farm cafe from one website ranked first for Singapore. |
| All top 10 real places | Not judged by the user yet. |
| Source links support the place | Not checked. |
| Repeat search immediate with the same order | Not checked in the live test. |

Singapore top 10: Bollywood Veggies, Marina Bay, Haji Lane, Gardens by the Bay, Sentosa Island, Little India, Pulau Ubin, Rainforest Wild Asia, Lower Peirce Reservoir Park, Mandai Boardwalk.

### 1P.4 Proposed fixes (not approved)

| # | Fix | Cost to test |
| --- | --- | --- |
| 1 | Merge spellings of one place. | Free |
| 2 | Require at least two websites, or lower one-website places. | Free |
| 3 | Do not reward a place only because it has data. | Free |
| 4 | Get one daily cost for each city or region. | AI and some searches |
| 5 | Replace the romance score. The user must choose the new part. | AI re-read |
| 6 | Check the AI before a collection spends searches. Report "no credit" clearly. | Free |

Fixes 1 to 3 need no new collection. A second read of items needs `ReadState` set to null and their notes removed.

---

## 2. Cycles 1 to 6: UI Integration Plan

> This is the original plan. All six cycles are implemented. Sections 1A to 1G record what was done. Where they differ, the records are correct.

Target repository: `C:\ProjectsETF\TravelAgent\TravelAgent`.
Rule: finish one cycle, run all checks, and get user approval before starting the next cycle. Keep all HTTP logic inside `src/infrastructure/api` and `src/infrastructure/services` so MVVM boundaries in `UIModules` stay clean.

### Cycle 1: API Base in the UI

**Goal:** Give the UI a typed HTTP foundation that talks to the Gateway at `http://localhost:8080`.

**Tasks:**
1. Add `.env.example` (and local `.env`) with `VITE_API_BASE_URL=http://localhost:8080`.
2. Copy or generate TypeScript types from `docs/openapi.json` into `src/infrastructure/api/schema.d.ts` (for example with `openapi-typescript`).
3. Create `src/infrastructure/api/httpClient.ts`:
   - Read base URL from `VITE_API_BASE_URL` (default `http://localhost:8080`).
   - Attach `Content-Type: application/json` and `X-Correlation-ID` (new UUID per user action) on requests.
   - Support optional `Idempotency-Key` header and `AbortSignal`.
   - Parse `ProblemDetails` and `ValidationProblemDetails` responses into a typed `ApiError` (`status`, `code`, `fieldErrors`, `correlationId`, `retryAfterMs`).
4. Add `checkHealth()` calling `GET /health`.

**Validation gate:**
- `npm run typecheck`, `npm run lint`, and `npm test` pass.
- Unit tests with mocked `fetch` verify `X-Correlation-ID`, `ProblemDetails` parsing, field validation errors, and `429` handling.
- Live check: UI at `http://localhost:5173` calls `GET http://localhost:8080/health` with no CORS error.

---

### Cycle 2: Start Research and Country List

**Goal:** Align the Discovery search form with `ResearchRequest` and create real jobs on the middle tier.

**Tasks:**
1. Update `src/core/model/travel.ts` and `src/core/application/contracts.ts`:
   - Add `CountryInfo` (`code`, `name`).
   - Update `TravelSearchRequest` to match `ResearchRequest`: `country`, optional `destination`, `budget`, `currency` (ISO 4217, multi-currency), `durationDays`, optional `origin`, optional `departureDate` (`YYYY-MM-DD`), and free-text `preferences: string[]` (keep the 8 existing values as UI suggestions).
   - Add `listCountries(): Promise<CountryInfo[]>` to `TravelDiscoveryService`.
2. Implement `listCountries` (`GET /api/v1/countries`) and `startResearch` (`POST /api/v1/research/jobs` with a UUID `Idempotency-Key`) in `src/infrastructure/services/HttpTravelDiscoveryService.ts`.
3. Update `UIModules/Discovery` (`Models`, `ViewModels`, `Components/SearchForm.tsx`, `Views/DiscoveryPage.tsx`):
   - Load countries from `listCountries()`.
   - Make `destination` optional text (whole country when empty).
   - Replace `budgetInr` with `budget` + `currency` selector (for example `USD`, `INR`, `EUR`, `GBP`, `SGD`, `JPY`).
   - Add optional `origin` input, keep optional `departureDate`, and allow free-text preferences alongside the suggestion chips.
   - Display `400 ValidationProblemDetails` field errors on the matching form fields.
   - Navigate to `/research/:jobId` when `202 JobAccepted` returns.

**Validation gate:**
- `npm run typecheck`, `npm run lint`, and `npm test` pass (including architecture boundary tests).
- Live check: submitting the form returns `202`, saves a job in PostgreSQL, shows field errors on `400`, and returns the same `jobId` when retried with the same `Idempotency-Key`.

---

### Cycle 3: Job Status and Polling

**Goal:** Track a running job using the middle tier's nine statuses and stage history.

**Tasks:**
1. Update `ResearchJob` and `JobStatus` in `src/core/model/travel.ts` to use the exact nine middle-tier statuses:
   `Queued`, `PreparingResearch`, `DiscoveringDestinations`, `CollectingSources`, `EvaluatingSources`, `RankingDestinations`, `Completed`, `Failed`, `Cancelled`, plus `attempt`, `errorCode`, and `stages[]`.
2. Implement `getResearchStatus(jobId)` (`GET /api/v1/research/jobs/{jobId}`, returning `null` on `404`) in `HttpTravelDiscoveryService.ts`.
3. Implement `HttpResearchUpdates` (`ResearchUpdates.subscribe`) using `1000 ms` polling:
   - Exponential backoff on `429` (respect `Retry-After` if present) and transient network errors.
   - Stop polling automatically when status is `Completed`, `Failed`, or `Cancelled`, or when the caller unsubscribes.
4. Update `UIModules/Research` (`StageList.tsx`, `Models/research.ts`, `useResearchViewModel.ts`, `ResearchPage.tsx`) to render the nine statuses, stage timestamps, `attempt` count, and a not-found state on `404`, and navigate to `/rankings/:jobId` when `Completed`.

**Validation gate:**
- Unit tests with fake timers cover normal progression, `404`, `429` backoff, and cleanup on unmount.
- Live check: a created job advances through `Queued` → `Completed` on screen and transitions to `/rankings/:jobId`.

---

### Cycle 4: Ranked Results and Multi-Currency Formatting

**Goal:** Render `ResearchResults` from the middle tier with score components, structured explanation, evidence, warnings, and mock disclosure.

**Tasks:**
1. Align `DestinationRankingResult` and `SourceEvidence` in `src/core/model/travel.ts` with `ResearchResults`:
   - `rank`, `name`, `estimatedCost` (nullable), `currency`, `score` (`0..100`).
   - `components`: `budget`, `romance`, `preferences`, `season`, `convenience`, `confidence` (`0..1`).
   - `explanation`: `{ summary, highlights, limitations }`.
   - `evidence[]`: `id`, `title`, `url`, `summary`, `retrievedAt`, `isMock`, `scores`, `relevanceScore`.
   - Top-level `warnings[]` and `isMock`.
2. Implement `getRankedResults(jobId)` (`GET /api/v1/research/jobs/{jobId}/results`):
   - Treat `409` (`results_not_ready`) as "still running" (redirect or wait for completion), never as a fatal crash.
3. Replace INR-only formatting in `src/shared/lib/utils.ts` with `Intl.NumberFormat(undefined, { style: 'currency', currency })` and handle `null` `estimatedCost`.
4. Resolve destination card images locally by the job's `country` code, falling back to a default bundled image.
5. Update `UIModules/Rankings` components (`DestinationCard`, `ScoreIndicator`, `RankingExplanation`, `SourceEvidence`, `RankingsPage`) to display the 6 score components (including `season`), structured explanation, `warnings[]`, and the simulation/mock banner whenever `isMock` is `true`.

**Validation gate:**
- Mapping and component tests pass using a real Cycle 0 payload fixture.
- Live check: `/rankings/:jobId` renders costs in the chosen currency, shows all 6 score parts, displays warnings and the `isMock` notice, and handles early `409` cleanly.

---

### Cycle 5: Cancellation and Failure States

**Goal:** Support user cancellation and clear failure/rate-limit recovery across Research and Rankings pages.

**Tasks:**
1. Implement `cancelResearch(jobId)` (`POST /api/v1/research/jobs/{jobId}/cancel`) in `HttpTravelDiscoveryService.ts`:
   - `204` means cancelled; `409` (`job_terminal`) refreshes job status so the UI shows the true terminal state (`Completed` or `Failed`).
2. Wire the Cancel button in `UIModules/Research` to `cancelResearch`, stop active polling, and render a dedicated `Cancelled` state with a "Start new search" action.
3. Map middle-tier `errorCode` values (`attempt_limit`, `job_timeout`, `no_supported_destinations`, `downstream_unavailable`, `operation_timeout`, etc.) to clear user messages on the `Failed` screen.
4. Add user-visible retry/backoff feedback when `429 Too Many Requests` occurs.

**Validation gate:**
- Unit tests verify `204` cancel, `409` cancel race when a job just completed, `Failed` error-code messages, and `429` backoff.
- Live check: cancelling an active job moves it to `Cancelled` (`204`) and stops worker commits.

---

### Cycle 6: Remove UI Mocks and End-to-End Verification

**Goal:** Make the HTTP adapter the sole production data path in the UI and verify both repositories together.

**Tasks:**
1. Update `src/app/providers/composition.ts` to wire `HttpTravelDiscoveryService` and `HttpResearchUpdates` only.
2. Delete unused production mock files in the UI:
   - `src/infrastructure/services/MockTravelDiscoveryService.ts` (and its mock-only test, replacing with `HttpTravelDiscoveryService.test.ts` + test doubles in `src/test/fixtures.tsx`)
   - `src/infrastructure/services/sampleRankings.ts`
   - `src/infrastructure/storage/browserJobStore.ts`
3. Update UI copy and UI `README.md` / `ARCHITECTURE.md` (in ASD-STE100) so mock notices are driven strictly by the middle-tier `isMock` flag rather than hard-coded "browser simulation" text.
4. Run full end-to-end validation with Docker Compose (or all four .NET services) + Vite UI.

**Validation gate:**
- UI: `npm run typecheck`, `npm run lint`, `npm test` (including `architecture.test.ts`), and `npm run build` pass with zero mock adapters in `src/infrastructure`.
- Middle tier: `dotnet build`, `dotnet test`, and `smoke.py` / `compose-smoke.ps1` pass.
- End-to-end browser check from `http://localhost:5173` through `http://localhost:8080`: list countries, create job, watch stages, view multi-currency ranked results, and cancel a job.

---

## 3. Cycle 7 (Tracked for Later): Hardening

- Gateway authentication and per-user job ownership in Business Service.
- Service-to-service authentication and TLS at ingress.
- Real web search provider, LLM research/ranking executors, and backend image agent (`imageUrl`).
- Optional SSE/WebSocket adapter behind `ResearchUpdates` if polling is no longer enough.
