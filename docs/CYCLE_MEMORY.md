# Cycle Memory (Cycle 0 to Cycle 6)

Purpose: this document records the completed work in Cycle 0 and gives the step-by-step plan and validation rules for Cycle 1 through Cycle 6.
Style: ASD-STE100 (Simplified Technical English).
Last updated: 2026-12-11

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

## 2. Cycles 1 to 6: UI Integration Plan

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
