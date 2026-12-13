# CoupleTravel AI — Workspace Agent Rules

Style: ASD-STE100 (Simplified Technical English).

## Mandatory Startup Steps

1. Activate the workspace skill [`.agents/skills/coupletravel-development/SKILL.md`](.agents/skills/coupletravel-development/SKILL.md) before you plan, edit code, run builds or tests, or write documentation.
2. Read these project memory and specification files before changing contracts, routes, or architecture:
   - [`docs/PROJECT_MEMORY.md`](docs/PROJECT_MEMORY.md) — decisions, glossary, and current cycle status.
   - [`docs/CYCLE_MEMORY.md`](docs/CYCLE_MEMORY.md) — Cycle 0 record and Cycles 1 to 6 plan.
   - [`docs/ARCHITECTURE_SPEC.md`](docs/ARCHITECTURE_SPEC.md) — architectural boundaries and invariants.
   - [`docs/INTEGRATION_SPEC.md`](docs/INTEGRATION_SPEC.md) — operations, routes, and UI payload contract.
   - [`docs/LOW_LEVEL_DESIGN.md`](docs/LOW_LEVEL_DESIGN.md) — code-level design and data flows.

## Research Work (Real Search, Agents, Ranking)

Follow [`docs/RESEARCH_PLAN.md`](docs/RESEARCH_PLAN.md). When the user names that file and a cycle (R0 to R8), implement that cycle only, then validate and report. Ask before a paid API call or a commit. R1 added the fifth service (Agent Service). [`docs/ARCHITECTURE_SPEC.md`](docs/ARCHITECTURE_SPEC.md) states the cycle that starts each new rule.

## Core Rules

1. **Do not deviate from `docs/ARCHITECTURE_SPEC.md`.** Keep the middle-tier services isolated (five since R1). Keep controllers thin over `IOperationHandler<TInput, TOutput>`.
2. **Work one cycle at a time.** Implement one cycle, run validation, update `docs/openapi.json` (if contracts changed) and `docs/CYCLE_MEMORY.md` / `docs/PROJECT_MEMORY.md`, and wait for user approval before starting the next cycle.
3. **Write all documentation in ASD-STE100.** Use short active sentences, tables, and consistent terms.
4. **Protect data and secrets.** Never commit or log API keys or `.env` files. Never point destructive PostgreSQL tests (`COUPLETRAVEL_TEST_POSTGRES`, `COUPLETRAVEL_SMOKE_POSTGRES`) at a shared database.
