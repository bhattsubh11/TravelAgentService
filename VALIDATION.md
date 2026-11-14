# Verification record

Executed on 14 November 2026 in this Windows workspace using .NET SDK 10.0.203 and an isolated PostgreSQL 18.4 cluster bound to loopback port 56379. The existing PostgreSQL instance on port 5432 was not used or changed. Temporary API processes and the isolated database cluster were stopped after verification.

| Check | Actual outcome |
| --- | --- |
| Debug solution build | Passed; zero warnings, zero errors |
| Release solution build | Passed; zero warnings, zero errors |
| Gateway tests | 2 passed |
| Business Service tests | 10 passed |
| Database Service tests, including real PostgreSQL integration | 11 passed |
| External Gateway tests | 9 passed; 1 explicitly gated live-provider test skipped |
| Total | **32 passed, 0 failed, 1 skipped** |
| Full HTTP smoke test | Passed with all four real API processes and PostgreSQL |
| NuGet vulnerability audit, including transitive dependencies | No vulnerable packages reported by the configured feeds |
| Docker image builds / Compose startup / container DNS checks | Not run: Docker CLI/engine is unavailable in this environment |
| React frontend integration | Not run: no frontend repository exists inside this backend workspace |
| Paid OpenAI requests | Not made |
| CI workflow | Provided; not executed remotely |

The full smoke test verified four health endpoints, Gateway isolation of internal routes, request validation, creation idempotency, the complete stage sequence, four ranked mock destinations with evidence, Database Service restart persistence, replacement of a killed worker and successful recovery on attempt two, terminal cancellation, and the public OpenAPI export. The exported server URL points to Gateway, not an internal service.

Tests cover deterministic ranking arithmetic, source retention/tie ordering, harness contracts and invocation limits, cancellation propagation, bounded destination/tool parallelism, concurrent worker limits, job execution timeout, lease revocation, legal/terminal transitions, competing claims, duplicate creation, old-owner fencing, repeated crash exhaustion, transactional completion and idempotent completion replay. Provider tests use the official SDK with a mock HTTP transport and cover response normalization, Retry-After, bounded retries, independent provider limits, timeouts, cancellation, JSON configuration loading, missing credentials and invalid concurrency.

The successful full-suite TRX files are under ignored `artifacts/verified-tests/`. HTTP service logs and sample results are under ignored `artifacts/smoke/`. `docs/openapi.json` is the checked-in public specification generated from the running service. Earlier failing development runs are not counted as successful verification.

Reproduce locally with the commands in [README.md](README.md). PostgreSQL tests require a dedicated disposable database and truncate its research tables. `scripts/compose-smoke.ps1` and the supplied CI job perform container health/DNS checks when Docker is available. Container execution remains unverified here; local process checks do not establish Docker networking behavior.
