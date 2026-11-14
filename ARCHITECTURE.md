# CoupleTravel AI architecture

## Service boundaries

```mermaid
flowchart LR
    UI[Separate React repository] --> G[Gateway / YARP :8080]
    G --> B[Business Service]
    B --> D[Database Service]
    D --> P[(PostgreSQL)]
    B --> E[External Gateway]
    E --> O[Official OpenAI SDK]
    E --> S[Mock search provider / future permitted providers]
```

One backend repository contains four executables, stable DTO contracts, cross-cutting defaults, and four test projects. Every service is independently buildable/deployable. REST calls use Docker DNS; no service relies on another service's EF entities or internal classes.

Gateway owns routing, origin policy, rate limiting, correlation IDs and downstream timeouts. Configuration forwards only versioned research routes and the public Business OpenAPI document. Controllers perform typed request validation downstream; Gateway contains no research logic, credentials, EF references, or LLM SDK calls.

Business Service owns API/application coordination, research agents, the harness and deterministic ranking. Its infrastructure adapters are typed HTTP clients. Database and external-provider operations never bypass the corresponding service.

Database Service exclusively owns PostgreSQL, EF Core, migrations, transactional state changes, evidence, candidates, and rankings. A request gets its own scoped DbContext. External Gateway exclusively owns SDK/provider configuration, provider adapters and outbound provider budgets. The LLM API and search API return normalized DTOs; SDK request/response objects remain private.

## Durable execution and consistency

1. Creation validates the input and persists a Queued job before returning 202. A unique idempotency key handles duplicate/uncertain requests; reuse with a different payload is rejected.
2. Business Service hosts a fixed number of asynchronous worker loops. Each loop claims one job through Database Service before executing.
3. Claiming uses a PostgreSQL transaction with `FOR UPDATE SKIP LOCKED`. Queued jobs or expired active leases are eligible. Claim increments the attempt and issues a new random fencing token.
4. Every progress/evidence/result mutation locks the job row and validates its current status, fencing token and lease deadline. Renewal extends only the current live lease.
5. Cancellation locks the same row, enters Cancelled and revokes the lease. A worker detects revocation at its next renewal; writes are rejected immediately. Completed, Failed, and Cancelled cannot transition to another status.
6. Results, normalized ranking rows, and Completed status commit in a single transaction. Source evidence must match the actual persisted evidence, including citation details. Incomplete jobs cannot return final results.
7. A process crash leaves persisted state and a lease. After expiry, another worker claims the job and restarts at PreparingResearch. Earlier attempt stages remain in history. Evidence is replaced idempotently when the new attempt reaches evaluation. Old owners cannot commit after recovery.
8. Three abandoned attempts end in Failed. A job execution timeout persists Failed only when the worker still owns a valid lease. Host shutdown leaves recovery to the lease mechanism.

No in-memory queue determines correctness. At-least-once execution can repeat research/provider operations after a crash; stored final results are transactionally protected. A future provider with side effects must support its own idempotency keys. Fencing protects persisted state, even if a partitioned old process is briefly still doing external work. Database Service is the timestamp authority; synchronize clocks if deploying multiple Database Service replicas.

Legal normal progression:

```mermaid
stateDiagram-v2
    [*] --> Queued
    Queued --> PreparingResearch: atomic claim
    PreparingResearch --> DiscoveringDestinations
    DiscoveringDestinations --> CollectingSources
    CollectingSources --> EvaluatingSources
    EvaluatingSources --> RankingDestinations
    RankingDestinations --> Completed: results transaction
    Queued --> Cancelled
    CollectingSources --> Cancelled
    CollectingSources --> Failed
```

Failed and Cancelled are reachable from any nonterminal state. Lease recovery is the explicit exception that restarts an abandoned attempt at PreparingResearch. There are no direct controller-to-workflow calls.

## Agents, tools, and ranking

`ITravelAgentOrchestrator` sequences dependent stages; `IResearchAgent` discovers candidates and collects independent destination branches; `IRankingAgent` handles separate source and destination ranking passes. `IDestinationRankingService` performs final C# arithmetic. All are DI substitutions.

The mock Research Agent plans destination-specific blog/vlog search queries, invokes `WebSearchTool` through the harness, validates HTTP(S) URLs, normalizes URLs, deduplicates sources, collects evidence, and aggregates bounded parallel branches. Failed branches contribute warnings; a job with no supported candidates fails. The current fixture agent models Ubud/Uluwatu/Nusa Dua/Sidemen for Bali and three fixture candidates elsewhere.

The harness registers typed tools with names/descriptions, checks input contracts, enforces an atomic invocation budget and a per-job semaphore, applies tool timeouts and cancellation, classifies failures, rejects empty outputs, and logs/traces invocations. There is no filesystem, shell, arbitrary content-fetching, or autonomous tool access.

Score components are finite values normalized/clamped to [0,1]. Final scores are weighted sums multiplied by 100. NaN/infinite values and invalid policies are rejected. Ties are ordered by destination name for reproducibility.

| Source component | Default weight | Destination component | Default weight |
| --- | ---: | --- | ---: |
| Preference relevance | 40% | Budget fit | 30% |
| Information quality | 20% | Romantic suitability | 30% |
| Credibility | 20% | Activities/preferences | 20% |
| Freshness | 10% | Travel convenience | 10% |
| Budget relevance | 10% | Evidence confidence | 10% |

`Ranking:SourceWeights` and `Ranking:DestinationWeights` must each contain five finite nonnegative weights summing to one, in the order above. Explanations include component scores and actual evidence objects. Fixture outputs visibly identify all scores, costs and links as synthetic; they are not presented as real research.

### Microsoft Agent Framework decision

Reviewed Microsoft's current [Agent Framework overview](https://learn.microsoft.com/en-us/agent-framework/overview/) and [.NET workflow concepts](https://learn.microsoft.com/en-us/agent-framework/concepts/workflows/), plus the [Microsoft.Agents.AI package](https://www.nuget.org/packages/Microsoft.Agents.AI), on 14 November 2026. The published .NET API uses typed executors and `WorkflowBuilder`, with graph edges, events and checkpoint boundaries; NuGet publishes .NET 8-compatible assets that can be consumed from .NET 10.

The initial workflow is ordinary deterministic asynchronous C# with persistent checkpoints/leases owned by Database Service. No Agent Framework runtime package is installed: the mock agents do not need model-driven decisions, and introducing a second checkpoint owner would add complexity without improving this foundation. This is an explicit application of “where appropriate,” not an assertion of a tested runtime integration.

When real semantic discovery/relevance is introduced, implement another `IResearchAgent`/`IRankingAgent`, or a typed Agent Framework executor behind those ports. Route its model requests through `IExternalGatewayClient`; never embed the OpenAI SDK/key into Business Service. Keep Database Service as the durable authority, the harness as the tool allowlist, and deterministic C# as the final arithmetic layer. Verify/pin the then-current Agent Framework version and test its adapter before enabling it.

## Persistence

EF migration creates `ResearchJobs`, `ResearchJobStages`, `SourceEvidence`, `CandidateDestinations`, and `DestinationRankings`. Jobs retain input, timestamps, correlation, attempts, lease metadata and sanitized errors. Related rows have job foreign keys with cascade deletion. Composite keys prevent duplicate source/candidate/rank rows within a job. JSONB stores stable DTO snapshots; no persistence entities cross service boundaries.

A unique idempotency index and a status/expiry/creation index support creation and polling. Transactional row locks serialize mutations without sharing a DbContext. Npgsql connection pooling is enabled; Compose sets a pool maximum above the configured database-operation limit.

`IVectorStore`, `IEmbeddingRepository`, and `ISemanticSearchService` exist only inside Database Service. A future pgvector adapter, migrations, vector generation workflow and internal API can be added there without changing public research contracts. No extension, embeddings or vector indexes are created now.

## Concurrency, cancellation, retries

| Configuration section | Setting | Default |
| --- | --- | ---: |
| Concurrency:BusinessService | MaxConcurrentResearchJobs | 4 |
| Concurrency:BusinessService | MaxParallelAgentsPerJob | 3 |
| Concurrency:BusinessService | MaxParallelDestinationsPerJob | 4 |
| Concurrency:DatabaseService | MaxConcurrentOperations | 20 |
| Concurrency:ExternalGateway | MaxConcurrentOpenAIRequests | 3 |
| Concurrency:ExternalGateway | MaxConcurrentWebSearchRequests | 5 |
| Worker | LeaseSeconds / RenewSeconds | 60 / 15 |
| Worker | JobTimeoutSeconds / PollMilliseconds | 300 / 1000 |
| Tools | TimeoutSeconds / MaxInvocationsPerJob | 30 / 100 |
| ProviderPolicy | TimeoutSeconds / MaxRetries / MaxRetryDelaySeconds | 25 / 2 / 10 |

Options are validated at startup; renewal must be less than half the lease. Fixed worker loops are awaited with `Task.WhenAll`. Independent destination branches use `Parallel.ForEachAsync`; tool calls use `SemaphoreSlim`. Dependent stages execute sequentially. Search and OpenAI have independent singleton semaphores. Queue waits share the provider/tool timeout budget. There is no unbounded `Task.Run`, fire-and-forget workflow, or concurrent use of a DbContext.

Cancellation flows from requests, jobs, lease loss, timeouts, and host shutdown. Queued cancellation is immediate in persistent state. Active cancellation stops tool calls within the next heartbeat interval, and a revoked lease prevents result commits immediately.

Internal HTTP reads/idempotent writes retry transient connectivity/502/503/504 failures up to twice with jitter. Claims are not retried because an uncertain successful claim must expire naturally. Provider retries are centralized: the SDK automatic retry policy is disabled. OpenAI retries only explicit 429 rejections; ambiguous generation 5xx responses are not replayed. Search policy supports safe transient retries for future adapters. Retry-After seconds/dates are honored; excessive delays return throttling instead of retrying earlier. The total operation deadline bounds all retries.

Limits are **per process/container**, not global quotas. Four Business replicas may run sixteen jobs; two External Gateway replicas each permit three OpenAI requests. Leases provide distributed single-job write ownership, not global provider throttling. Introduce centralized provider budgets or partitioned queues before relying on fleet-wide quotas. The initial numbers are configurable defaults, not production capacity claims.

## Security and deployment

Compose creates five containers on `coupletravel-network`. Only Gateway binds host port 8080. Internal Docker DNS names are `business-service`, `database-service`, `external-gateway`, and `postgres`. PostgreSQL uses named persistent storage. API images use multi-stage builds and non-root runtime users; curl is included for health checks.

External Gateway loads local JSON explicitly, then mounted secret files and environment overrides. Model credentials stay there. Configuration is never logged or serialized. Exception responses use sanitized error codes, never raw provider messages. SDK exceptions are normalized before leaving the adapter. Build context ignores all local secrets.

The only implemented search adapter is a mock. Content extraction is deliberately disabled until a provider with explicit content permissions is configured. Adding a provider must preserve site/provider policies, outbound limits and the no-arbitrary-crawling boundary.

This foundation has no user authentication or per-user job authorization yet. Network isolation protects internal routes in the default deployment. For an Internet-facing deployment, add Gateway authentication, enforce job ownership in Business Service, secure service-to-service access, configure TLS at ingress and trusted proxy forwarding, and replace local secrets with deployment secrets. OpenAPI contains DTO schemas, never provider configuration.

## Observability and extension points

JSON logging uses correlation/job scopes. Incoming correlation values are length/character validated; worker calls explicitly attach job/correlation headers. ASP.NET Core/HttpClient instrumentation covers REST request durations, database-service latency, and provider HTTP latency. Custom ActivitySource spans cover workflow, tool and database mutations. OTel-compatible metrics cover active jobs, sampled queue depth, retries and tool duration. IDs are trace/log attributes rather than high-cardinality metric labels.

Use `OTEL_EXPORTER_OTLP_ENDPOINT` for export; a collector is an optional deployment concern. No diagnostics endpoint exposes provider settings.

Future independent worker deployments can host the same worker and ports without changing the durable API. New travel/pricing/search adapters belong in External Gateway. New semantic/ranking agents belong in Business Service. Database and vector features remain in Database Service. New public functions must be explicitly added to the Gateway route allowlist.

