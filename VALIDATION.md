# Verification Record

Purpose: factual record of build, test, OpenAPI, and smoke-test verification for the CoupleTravel AI middle tier.
Style: ASD-STE100 (Simplified Technical English).

## Document Map

| Document | Purpose |
| --- | --- |
| [`README.md`](README.md) | Setup, configuration, API usage, build, and test commands. |
| [`ARCHITECTURE.md`](ARCHITECTURE.md) | Runtime design of the five middle-tier services. |
| [`VALIDATION.md`](VALIDATION.md) | Verification results and environment limits (this file). |
| [`docs/ARCHITECTURE_SPEC.md`](docs/ARCHITECTURE_SPEC.md) | Mandatory architectural invariants across the UI and middle tier. |
| [`docs/PROJECT_MEMORY.md`](docs/PROJECT_MEMORY.md) | Product context, final decisions, and overall cycle status. |
| [`docs/CYCLE_MEMORY.md`](docs/CYCLE_MEMORY.md) | Completed Cycle 0 record and step-by-step plan for Cycles 1 to 6. |

---

## Research Cycle R3 Verification (12 December 2026)

| Check | Result |
| --- | --- |
| Solution build | Passed (`0` warnings, `0` errors) |
| Unit tests | `72` passed, `0` failed, `9` skipped |
| Compose build and `scripts/compose-smoke.ps1` | Passed (mock) |
| Live Tavily search (approved by the user) | Passed: one search returned `5` real links |
| UI checks, database tests, `scripts/smoke.py` | Not run. The UI and the Database Service did not change. |
| Paid OpenAI calls | Not run |

---

## Research Cycle R2 Verification (12 December 2026)

| Check | Result |
| --- | --- |
| Solution build | Passed (`0` warnings, `0` errors) |
| Unit tests | `58` passed, `0` failed, `8` skipped |
| Compose build and `scripts/compose-smoke.ps1` | Passed (mock), including the rejected link request |
| UI type check, lint, tests, build | Passed (`90` tests) |
| Database tests and `scripts/smoke.py` | Not run. The Database Service did not change. |
| Paid API calls | Not run |

---

## Research Cycle R1 Verification (12 December 2026)

Environment: Windows, .NET SDK `10.0.203`, Docker Engine `29.9.3`. Database runs used a temporary `postgres:18` container. It was removed after the run.

| Check | Result |
| --- | --- |
| Solution build | Passed (`0` warnings, `0` errors) |
| Unit tests | `29` passed, `0` failed, `8` skipped |
| Database Service tests with PostgreSQL | `11` passed |
| Five-process smoke (`scripts/smoke.py`) | Passed |
| Compose build and `scripts/compose-smoke.ps1` | Passed |
| Results before and after the service split | Identical for three fixed requests |
| OpenAPI export | Identical to `docs/openapi.json` |
| Paid API calls | Not run |

---

## 1. Cycle 0 Verification (11 December 2026)

Environment: Windows workspace with .NET SDK `10.0.203`. The host PostgreSQL instance on port `5432` was not touched.

| Check | Result |
| --- | --- |
| Solution build (`CoupleTravel.sln`) | Passed (`0` warnings, `0` errors) |
| Gateway tests (`CoupleTravel.Gateway.Tests`) | `2` passed (includes `/api/v1/countries` routing and rate limiting) |
| Business Service tests (`CoupleTravel.BusinessService.Tests`) | `13` passed (includes operation handlers, country allow-list `400`, past `departureDate` `400`, whole-country discovery, `SeasonTable`, 6-component weights, and structured `Explanation` with legacy string compatibility) |
| Database Service unit tests (`CoupleTravel.DatabaseService.Tests`) | `4` passed; `7` PostgreSQL integration tests skipped (no disposable `COUPLETRAVEL_TEST_POSTGRES` configured) |
| External Gateway tests (`CoupleTravel.ExternalGateway.Tests`) | `9` passed; `1` opt-in live OpenAI test skipped |
| Unit test total | **`28` passed, `0` failed, `8` skipped** |
| OpenAPI 3.1 export (`docs/openapi.json`) | Exported from Business Service and verified (`CountryInfo`, `Explanation`, `ValidationProblemDetails`, `DestinationScores.season`, `ResearchRequest`, and `GET /api/v1/countries`) |
| Four-process PostgreSQL HTTP smoke (`scripts/smoke.py`) | Script updated for `country` and `/api/v1/countries`; not run in Cycle 0 to avoid touching host PostgreSQL on port `5432` without a dedicated disposable database |
| React UI end-to-end integration | Scheduled for Cycles 1 to 6 (see [`docs/CYCLE_MEMORY.md`](docs/CYCLE_MEMORY.md)) |

---

## 2. Baseline Verification (14 November 2026)

Environment: Windows workspace with .NET SDK `10.0.203` and an isolated temporary PostgreSQL `18.4` cluster on loopback port `56379`. All temporary processes and the isolated cluster were stopped after the run.

| Check | Result |
| --- | --- |
| Debug and Release solution builds | Passed (`0` warnings, `0` errors) |
| Gateway tests | `2` passed |
| Business Service tests | `10` passed |
| Database Service tests (including live PostgreSQL integration) | `11` passed |
| External Gateway tests | `9` passed; `1` gated live-provider test skipped |
| Baseline total | **`32` passed, `0` failed, `1` skipped** |
| Full four-process HTTP smoke test (`scripts/smoke.py`) | Passed against live PostgreSQL |
| NuGet vulnerability audit (including transitive packages) | Zero vulnerable packages reported |
| Docker image builds and Compose DNS checks | Not run (Docker CLI / engine not installed in this environment) |
| Paid OpenAI API calls | Not run |

---

## 3. What the Automated Suite Covers

- **Contracts and operations:** required `country` allow-list validation, optional `destination` whole-country discovery, `departureDate` validation and `SeasonTable` scoring, `GET /api/v1/countries`, `Idempotency-Key` validation, and structured `Explanation` serialization (plus legacy string deserialization).
- **Ranking and tool harness:** deterministic 5-weight source scoring and 6-weight destination scoring, `[0, 1]` clamping, `NaN` rejection, ordinal tie-breaking, tool input validation, per-job invocation limits, bounded parallelism, tool timeouts, and cancellation propagation.
- **Worker and lease durability:** fixed concurrent worker slots, job execution timeouts, lease heartbeats, revocation on cancel, legal and terminal state transitions, `FOR UPDATE SKIP LOCKED` competing claims, duplicate idempotency keys, stale-owner fencing, 3-attempt failure bound, and atomic result + citation commits.
- **External Gateway and Gateway:** official OpenAI SDK response normalization over a mock transport, `Retry-After` handling, bounded retries, independent provider semaphores, secret/config validation, YARP route allow-listing, internal-route blocking, correlation ID forwarding, and IP rate limiting.

---

## 4. How to Reproduce Locally

Follow the commands in [`README.md`](README.md). Always supply a dedicated disposable database for `COUPLETRAVEL_TEST_POSTGRES` and `COUPLETRAVEL_SMOKE_POSTGRES` because those runs truncate research tables. Use `scripts/compose-smoke.ps1` or `.github/workflows/ci.yml` to verify Docker container builds and container DNS on a machine with Docker installed.
