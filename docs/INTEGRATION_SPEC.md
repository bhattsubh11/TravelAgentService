# UI and Middle-Tier Integration Specification

Status: **APPROVED (Cycle 0 baseline, updated by research cycles R0, R2, and R7)**.
Style: ASD-STE100 (Simplified Technical English).
Related files: [`docs/PROJECT_MEMORY.md`](PROJECT_MEMORY.md), [`docs/CYCLE_MEMORY.md`](CYCLE_MEMORY.md), [`docs/ARCHITECTURE_SPEC.md`](ARCHITECTURE_SPEC.md), [`docs/RESEARCH_PLAN.md`](RESEARCH_PLAN.md), [`docs/openapi.json`](openapi.json), [`.agents/skills/coupletravel-development/SKILL.md`](../.agents/skills/coupletravel-development/SKILL.md).

Terms used in this document:
- **UI**: the React application in `C:\ProjectsETF\TravelAgent\TravelAgent`.
- **Middle tier**: the .NET services in this repository.
- **Gateway**: the public entry point of the middle tier. It listens on port 8080.
- **Job**: one research request and its state.
- **Mock**: test data. It is not real research.

---

## 1. Rules

1. The middle tier contract is the source of truth. The files are `libraries/CoupleTravel.Contracts` and `docs/openapi.json`.
2. The UI changes to match the middle tier. The middle tier does not change to match the UI, except for the changes in Section 4.
3. The UI sends all requests to the Gateway only. The base URL is `VITE_API_BASE_URL`. The default is `http://localhost:8080`.
4. The UI runs at `http://localhost:5173`. The Gateway already allows this origin (CORS).
5. Work is done in cycles. Each cycle has one feature. Do the work, validate it, and get approval. Then start the next cycle.
6. The UI supports many currencies. Do not use INR as a fixed value.
7. The UI uses the status names and the `isMock` flag from the middle tier.
8. Authentication comes later. See Section 9.

---

## 2. Operations

The system uses operations. An operation is one action that the UI can ask for. Each operation has one input, one output, and one handler in the middle tier.

| Operation | Input from the UI | Output | Handler action |
| --- | --- | --- | --- |
| `StartResearch` | Research request (Section 3) | Job accepted | Validate the request. Save a queued job. |
| `GetJobStatus` | `jobId` | Job view | Read the job and its stage history. |
| `GetResults` | `jobId` | Ranked results | Read the results. Reject if the job is not complete. |
| `CancelResearch` | `jobId` | None | Change the job to Cancelled. |
| `ListCountries` | None | List of countries | Return the allowed countries. |
| `CheckHealth` | None | Health state | Report that the Gateway runs. |

### 2.1 Routing

Each operation has its own route. The route selects the handler. The payload carries data only.

| Operation | Method and path | Success | Errors |
| --- | --- | --- | --- |
| `StartResearch` | POST `/api/v1/research/jobs` | 202 | 400, 409, 429 |
| `GetJobStatus` | GET `/api/v1/research/jobs/{jobId}` | 200 | 404, 429 |
| `GetResults` | GET `/api/v1/research/jobs/{jobId}/results` | 200 | 404, 409 |
| `CancelResearch` | POST `/api/v1/research/jobs/{jobId}/cancel` | 204 | 404, 409 |
| `ListCountries` | GET `/api/v1/countries` (new) | 200 | 429 |
| `CheckHealth` | GET `/health` | 200 | None |

Notes:
- Status 409 on `GetResults` means the job is not complete. It is not a failure. The UI must wait and ask again.
- Status 409 on `StartResearch` means the idempotency key was used with a different payload.
- Status 409 on `CancelResearch` means the job is already Completed or Failed.
- The OpenAPI document is at GET `/api/v1/openapi.json`.

### 2.2 Request headers

| Header | Use |
| --- | --- |
| `Idempotency-Key` | A UUID. Send it with `StartResearch`. Send the same value when you retry. |
| `X-Correlation-ID` | Optional. The UI creates one for each user action. |

### 2.3 Request flow

1. The UI calls a route on the Gateway.
2. The Gateway checks the origin and the rate limit. It adds a correlation ID. It sends the request to the Business Service.
3. The Business Service validates the payload. It selects the handler for the operation.
4. The handler reads or writes state through the Database Service. A handler never connects to PostgreSQL.
5. A handler does not call a provider. It saves a job. A background worker does the provider work through the External Gateway. The worker is in the Agent Service.
6. The response returns in one standard format. Errors use ProblemDetails with an error code.

### 2.4 Internal design (recommended)

- Write one handler class for each operation, for example `IOperationHandler<TRequest, TResponse>`.
- Put all handlers in one registry.
- Make each controller action call its handler and do nothing else.
- With this design, a single envelope endpoint can be added later without a change to the handlers.

---

## 3. Data sent by the UI

### 3.1 Research request (`StartResearch`)

Format: JSON with camelCase names.

| Field | Type | Rule | Status |
| --- | --- | --- | --- |
| `country` | string | Required. Two capital letters (ISO 3166-1 alpha-2), for example `ID`. The country must be on the allow-list. Otherwise the response is 400 "Country not supported". | New in middle tier |
| `destination` | string | Optional. 2 to 120 characters. A region or place in the country, for example `Bali`. If you omit it, the middle tier researches the whole country. | Optional (changed) |
| `budget` | number | Required. 1 to 100,000,000. This is the total budget for all travellers. | Exists |
| `currency` | string | Required. Three capital letters (ISO 4217), for example `USD`. | Exists |
| `durationDays` | integer | Required. 1 to 90. | Exists |
| `origin` | string | Optional. Up to 120 characters. | Exists. New in UI |
| `departureDate` | string | Optional. Format `YYYY-MM-DD`. The date must not be in the past. | New in middle tier |
| `travellers` | integer | Optional. 1 to 20. The default is 1. | New in R6 |
| `preferences` | string array | Required. 1 to 20 items. Each item is one topic of the fixed list (Section 3.1A). | Changed in R6 |

Example:

```json
{
  "country": "ID",
  "destination": "Bali",
  "budget": 2500,
  "currency": "USD",
  "durationDays": 7,
  "origin": "Kolkata",
  "departureDate": "2027-03-15",
  "travellers": 2,
  "preferences": ["beach", "quiet", "food"]
}
```

### 3.1A Preference topics

`romance`, `beach`, `nature`, `adventure`, `luxury`, `culture`, `food`, `wellness`, `quiet`, `mountains`, `nightlife`, `shopping`, `wildlife`, `budget`.

The middle tier also accepts the simple word forms of a topic, for example `beaches` or `romantic`. Case does not matter.

### 3.2 Changes in the UI form

| UI today | UI after the change |
| --- | --- |
| `country` (5 fixed codes) | `country` from `ListCountries` |
| `destinationId` (catalog value) | `destination` (optional text) |
| `budgetInr` | `budget` and `currency` |
| `departureDate` | `departureDate` (no change) |
| Eight fixed preferences | The fixed list of Section 3.1A. No free typing (R6). |
| No origin | Optional `origin` |
| No traveller count | `travellers` stepper, default 1 (R6) |

### 3.3 Job status values

The UI uses these values without change:

`Queued`, `PreparingResearch`, `WaitingForCollection`, `DiscoveringDestinations`, `CollectingSources`, `EvaluatingSources`, `RankingDestinations`, `Completed`, `Failed`, `Cancelled`.

- The final states are `Completed`, `Failed`, and `Cancelled`.
- The UI shows progress from `status` and from the `stages` history.
- The UI shows the `attempt` number. The UI converts `errorCode` to a clear message.
- The UI does not use `stageIndex` or its own stage names.

### 3.4 Results

| Item | Source in the middle tier |
| --- | --- |
| Rank and name | `rank`, `name` |
| Cost | `estimatedCost` (can be null) and `currency` |
| Score | `score` (0 to 100) |
| Score parts | `components`: budget, romance, preferences, convenience, confidence. Each value is 0 to 1. |
| Explanation | `explanation` with `summary`, `highlights` (list), and `limitations` (Section 4) |
| Sources | `evidence` list: title, url, summary, retrievedAt, isMock, scores |
| Mock notice | `isMock`. The UI shows the notice if any `isMock` value is true. |
| Warnings | `warnings` list. The UI shows them. |
| Images | Not in the middle tier. The UI uses local images chosen by `country`. If no image exists, the UI shows a placeholder. |

### 3.5 Polling

- The UI asks for the job status every 2 seconds (changed in R7).
- On status 429 or a network error, the UI waits longer each time (exponential backoff).
- The UI stops when the job reaches a final state, when the user leaves the page, or when the user cancels.

---

### 3.6 Real research behaviour (planned, R2 to R8)

The public routes do not change in this plan. The Gateway does not change. R6 added `travellers` and the fixed preference list.

| Cycle | UI-visible change |
| --- | --- |
| R1 | None. Done. |
| R2 | Done. A rejected request makes the job `Failed` with `errorCode = "request_rejected"`. The UI shows a clear message. |
| R2 | If the AI check does not answer, the job fails with `errorCode = "downstream_unavailable"`. |
| R6 | Done. With `RESEARCH_MODE=Stored`, results come from stored content. A search with no fitting place fails with `errorCode = "too_little_content"`. |
| R7 | Done. In `Stored` mode, a search for a country with no data, or data older than 30 days, has the status `WaitingForCollection`. The page asks the user to wait. |
| R7 | Done. New error codes: `search_budget`, `new_country_limit`, `collection_failed`. |
| R7 | Done. `ListCountries` returns all countries that can be collected (40). |
| R8 | Real sources are not mock. Estimates are marked. Update `Research.cs`, `docs/openapi.json`, and `schema.d.ts`. |

The gatekeeper checks the free text fields (`destination`, `origin`, `preferences`) from R2. The create route still returns `202`. The rejection shows on the job.

| Text rule (R2) | Detail |
| --- | --- |
| Allowed | Letters of any script, numbers, spaces, and `, . ; ' " - & ( ) / + ! ? %` |
| Rejected | Links, domain names, line breaks, and other symbols, for example `: < > { } @ # _`. |

The plan does not define these items yet. The named cycle must define them.

| Item | Define in |
| --- | --- |
| Names of the estimate flags. | R8 |

---

## 4. Changes required in the middle tier

| Change | Detail |
| --- | --- |
| Add `country` | Required. Checked against an allow-list. |
| Make `destination` optional | If it is missing, research the whole country. |
| Add `departureDate` | Optional. Validate the format and that it is not in the past. Store it. Use it in ranking as a season score for the month of travel. The mock agent uses a fixed season table for each country and destination. The result is marked as mock. The season score is a new item in `components`. If the date is missing, the season score is neutral. |
| Change `explanation` | From one string to `{ summary, highlights[], limitations }`. |
| Add `ListCountries` | New route `GET /api/v1/countries`. It returns `[{ code, name }]` from the allow-list. |
| Add the new route to the Gateway | The Gateway allows only listed routes. |
| Update OpenAPI | Export `docs/openapi.json` again. |

---

## 5. Coding cycles

Do the cycles in this order. Do not start a cycle before the previous cycle is approved.

| Cycle | Name | Work | Validation |
| --- | --- | --- | --- |
| 0 | Contract in the middle tier | Make the changes in Section 4. Update tests and OpenAPI. Add this document. | `dotnet build` and `dotnet test` pass. The smoke test passes. The OpenAPI difference is reviewed. |
| 1 | API base in the UI | Add `VITE_API_BASE_URL`, an HTTP client, an error type for ProblemDetails, and the correlation ID. Generate types from OpenAPI. Check health. | Unit tests pass. A real call to `/health` from port 5173 works. |
| 2 | Start research | Change the search form (Section 3.2). Add `ListCountries`. Send `StartResearch` with an idempotency key. Go to the research page. | Tests pass. A job appears in the database. Field errors show for status 400. A retry returns the same job. |
| 3 | Status and polling | Add `GetJobStatus` and polling. Show the nine statuses. Handle status 404. | Tests with fake timers pass. A live job moves from Queued to Completed. |
| 4 | Results | Add `GetResults`. Handle status 409. Show score parts, explanation, sources, warnings, and the mock notice. Show cost in the job currency. | Mapping tests pass. A live completed job shows correctly. |
| 5 | Cancel and failure | Add cancel. Add screens for Failed and Cancelled. Show error messages. Handle status 429. | A live cancel works. A forced failure shows a clear message. |
| 6 | Remove mock code | Delete the mock service, the browser job store, and the sample rankings. Use the HTTP service only. Update the UI text. | A full Docker Compose run works with the UI. Tests pass in both repositories. |
| 7 | Hardening | Authentication, job ownership, deployment settings. Use SSE only if polling is not enough. | To be defined. |

---

## 6. Decisions

| Topic | Decision |
| --- | --- |
| Which side changes | The UI changes. |
| Country | Required `country` with an allow-list. |
| Destination | Optional. |
| Departure date | Keep in the UI. Add to the middle tier. Use it in ranking (seasonality). |
| Explanation | Structured: summary, highlights, limitations. |
| Currency | Many currencies. |
| Preferences | Fixed list (changed in R6). |
| Statuses | Use the middle tier statuses. |
| Mock flag | The UI shows a notice when `isMock` is true. |
| Images | Local in the UI. A backend image agent is a future task. |
| Authentication | Later. |

---

## 7. Open questions

1. **Operation style.** DECIDED. Hybrid: one handler for each operation inside the middle tier, with separate REST routes as thin entry points. A single envelope endpoint can be added later.
2. **Future operations.** DECIDED. None for now.
3. **Domain prefix.** DECIDED. Travel only. Operation names have no prefix.
4. **Country route.** DECIDED. Add `GET /api/v1/countries`. The UI builds the country list from it.
5. **Departure date.** DECIDED. The middle tier validates, stores, and uses `departureDate` in ranking (seasonality). See Section 4.

---

## 8. Not in scope now

- Backend image URLs and an image agent.
- Real flight and hotel prices.
- YouTube and Reddit content, user votes, and sign-in.
- Vector search.

Real search and language-model research are in scope. See [`RESEARCH_PLAN.md`](RESEARCH_PLAN.md).

---

## 9. Authentication (tracked for later)

The system has no authentication now. Before public use, add these items:
- Authentication at the Gateway.
- A job owner check in the Business Service.
- Secure calls between services.
- TLS at the ingress.

Design rule: the UI sends all requests through one API client. Then one change adds the token header.
