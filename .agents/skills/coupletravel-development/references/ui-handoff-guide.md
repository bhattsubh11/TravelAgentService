# UI Handoff and MVVM Guardrails (`C:\ProjectsETF\TravelAgent\TravelAgent`)

Purpose: reference rules for Cycles 1 to 6 when writing code or prompts for the React UI repository. Style: ASD-STE100.

## 1. UI Folder and Layer Rules

The UI enforces strict boundaries through ESLint and `src/test/architecture.test.ts`:

1. **Allowed dependency direction:**
   - `Views` → `ViewModels`, feature `Components`, `shared/ui`, `shared/components`
   - `ViewModels` → feature `Services`, `core/application` (interfaces and dependency context), `core/model`
   - Feature `Services` → `core/application` interfaces, `core/model`
   - `infrastructure/*` → `core/application` interfaces, `core/model`
   - `app/providers/composition.ts` → wires concrete `infrastructure/*` adapters into `AppProviders`
2. **Forbidden imports:**
   - `UIModules/*`, `core/*`, and `shared/*` MUST NOT import from `infrastructure/*` or `app/providers/composition.ts`.
   - A module under `UIModules/<A>` MUST NOT deep-import `UIModules/<B>/...`. Each module exports only its `FeatureModule` (`{ id, routes }`) from `UIModules/<Module>/index.ts`.
   - `Models/*.ts` MUST stay pure TypeScript with zero React or UI component imports.
   - File import casing MUST match disk casing exactly (checked for Linux builds).

## 2. Where Integration Files Belong

| Cycle | UI File Path | Purpose |
| --- | --- | --- |
| 1 | `.env.example` | Defines `VITE_API_BASE_URL=http://localhost:8080`. |
| 1 | `src/infrastructure/api/schema.d.ts` | Generated OpenAPI TypeScript types from middle-tier `docs/openapi.json`. |
| 1 | `src/infrastructure/api/httpClient.ts` | Fetch wrapper, `X-Correlation-ID`, `Idempotency-Key`, `ApiError` (`ProblemDetails` + `ValidationProblemDetails`), `checkHealth()`. |
| 2–5 | `src/infrastructure/services/HttpTravelDiscoveryService.ts` | Implements `TravelDiscoveryService` (`listCountries`, `startResearch`, `getResearchStatus`, `getRankedResults`, `cancelResearch`). |
| 3 | `src/infrastructure/services/HttpResearchUpdates.ts` | Implements `ResearchUpdates.subscribe` with `1000 ms` polling, `429`/network exponential backoff, and stop on terminal status or unsubscribe. |
| 4 | `src/shared/lib/utils.ts` | Multi-currency formatter via `Intl.NumberFormat(undefined, { style: 'currency', currency })`. |
| 6 | `src/app/providers/composition.ts` | Wires `HttpTravelDiscoveryService` and `HttpResearchUpdates` and removes mock service and `browserJobStore`. |

## 3. Transport Edge Cases the UI Adapter Must Handle

1. **`409 Conflict` on `GET /api/v1/research/jobs/{jobId}/results`**:
   - Means `results_not_ready` (job is still running, failed, or cancelled). Do not crash; check job status or wait until `Completed`.
2. **`409 Conflict` on `POST /api/v1/research/jobs/{jobId}/cancel`**:
   - Means the job already reached `Completed` or `Failed`. Refresh job status and render that terminal state.
3. **`400 Bad Request` on `POST /api/v1/research/jobs`**:
   - Parse `ValidationProblemDetails.errors` (case-insensitive field keys such as `country`, `Destination`, `DepartureDate`) and map them onto React Hook Form field errors.
4. **`429 Too Many Requests`**:
   - Gateway permits 60 requests per IP per minute with zero queue. Back off exponentially (honoring `Retry-After` if present) instead of tight-loop retrying.
5. **`isMock` disclosure**:
   - Show the simulation/mock warning banner whenever `results.isMock` is `true` or any ranked destination / evidence item has `isMock: true`.
