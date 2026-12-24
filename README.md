# Project 8 — Payments & Webhooks (Stripe, test mode)

A small shop (.NET backend + Angular frontend) that takes an order, hands the shopper off to Stripe Checkout, and listens for Stripe's webhook to know when the payment actually succeeded. The point of this project isn't the shop itself — it's two things that are easy to get wrong with any payment or webhook integration:

1. **Idempotency** — making sure a retried request (a flaky connection, a double-click, Stripe redelivering a webhook) never charges twice or creates a duplicate order.
2. **Signature verification** — proving that a webhook call genuinely came from Stripe, not from anyone who can guess your webhook URL.

## How the flow works

1. The shopper picks products and clicks **Proceed to checkout**. The frontend sends the cart to `POST /api/checkout` with a unique `Idempotency-Key` header.
2. The backend creates a `Pending` order, asks Stripe to create a **Checkout Session** (a Stripe-hosted payment page), and sends the shopper there.
3. The shopper pays on Stripe's page. Stripe redirects them back to our success page — but we don't trust that redirect alone to mark the order paid (a shopper could close the tab, or fake the redirect URL).
4. Instead, **Stripe calls our backend directly** (`POST /api/webhooks/stripe`) once the payment is confirmed. We check that the call is signed with our webhook secret, then mark the order `Paid`.

This two-step confirmation (redirect for the shopper's experience, webhook for the actual source of truth) is the standard way Stripe integrations are built.

## Idempotency, in practice

- **Checkout requests**: every `POST /api/checkout` call must include an `Idempotency-Key` header. The first request with a given key does the real work (creates the order, creates the Stripe session) and saves its response. Any later request with that *same* key just gets the saved response back — no new order, no new Stripe session. The same key is also passed through to Stripe's own API, so even Stripe's side won't create a duplicate session.
- **Webhook events**: Stripe doesn't guarantee exactly-once delivery — it retries if it doesn't get a fast `200 OK`. Every event's id is recorded once it's processed, so a redelivered event is recognised and safely skipped the second time.

## Signature verification, in practice

Every webhook call must carry a `Stripe-Signature` header, which is an HMAC signature computed with a secret only we and Stripe know. The backend rejects anything that doesn't check out with a `400 Bad Request` before touching any order data. This uses Stripe's own `.NET` SDK (`Stripe.net`) for the actual verification — nothing homemade.

## Stripe keys: this project is "ready to connect"

Following the same pattern as the other projects in this portfolio (no real database/infra connections made without asking) — **this project doesn't ship with real Stripe keys**. `appsettings.json` has blank `Stripe:SecretKey` and `Stripe:WebhookSecret` values. To actually click through a real checkout:

1. Create a free Stripe account and switch to **test mode** (no real card or business details needed).
2. Copy your test **Secret key** and put it in `Stripe:SecretKey`.
3. Use the [Stripe CLI](https://stripe.com/docs/stripe-cli) (`stripe listen --forward-to localhost:5035/api/webhooks/stripe`) to get a local webhook signing secret, and put it in `Stripe:WebhookSecret`.

Without real keys, the checkout API call itself will fail once it reaches Stripe (an "invalid API key" error) — that's expected, not a bug.

## How the automated tests work without a Stripe account

- **Creating a Checkout Session** needs a real network call to Stripe, so tests swap it for `FakeStripeCheckoutClient` — a stand-in that returns a realistic-looking fake session instead of calling the internet.
- **Verifying a webhook signature** is pure local cryptography (no network call) — so tests use the **real** Stripe signature-checking code, not a fake. Stripe's SDK ships a helper (`EventUtility.GenerateSignatureHeader`) specifically for building a validly-signed test payload, so the tests prove the real verification logic works, end to end, without ever talking to Stripe's servers.

This split — fake the network call, keep the real crypto — means the tests genuinely catch a broken signature check, while still running in a second with no external dependencies.

## Project layout

```
08-payments-webhooks/
  backend/
    src/PaymentsWebhooks.Api/
      Controllers/              Checkout, Orders, Products, Webhooks - thin, no business logic
      Domain/Entities/          Product, Order, OrderItem, IdempotentRequest, ProcessedWebhookEvent
      Application/
        Abstractions/           IStripeCheckoutClient, IStripeWebhookVerifier
        Checkout/                CheckoutService (+ ProductNotFoundException)
        Webhooks/                WebhookService
        Dtos/                    Request/response records shared by the controllers above
      Infrastructure/
        Persistence/             AppDbContext
        Payments/                StripeCheckoutClient, StripeWebhookVerifier, FakeStripeCheckoutClient,
                                   StripeResiliencePipeline, StripeConfigurationHealthCheck
      HealthChecks/              JsonHealthCheckWriter (HTTP response formatting)
      Middleware/                CorrelationIdMiddleware
      Data/Migrations/           EF Core migrations (stays here by convention; see note below)
    tests/PaymentsWebhooks.Tests/
      Integration/      Checkout idempotency, webhook signature + dedup + concurrency, Stripe resilience
  load-test/            k6 script (checkout flow, catalog, idempotency-under-concurrency)
  frontend/
    src/app/
      catalog/              Product list + cart + "proceed to checkout"
      checkout-success/     Shows order status after returning from Stripe
      checkout-cancelled/   Shown if the shopper backs out of Stripe's page
      services/              Thin HTTP wrappers (products, checkout, orders)
```

The `Domain → Application → Infrastructure` layering is namespace/folder-level within a single
project, not separate assemblies with enforced project-reference boundaries - see "Architecture"
below for why that's a deliberate scope decision, not a shortcut.

## Running it locally

**Backend**
```
cd backend/src/PaymentsWebhooks.Api
dotnet run
```
Uses SQL Server LocalDB by default (connection string in `appsettings.json`) and applies migrations automatically on startup. The product catalog is seeded automatically.

**Frontend**
```
cd frontend
npm install
npm start
```
Opens at `http://localhost:4200`.

**Tests** (no Stripe account or database needed)
```
cd backend/tests/PaymentsWebhooks.Tests
dotnet test
```

## What was added in the production-hardening pass

Everything in this section and the next was added in a dedicated follow-up pass, after the
original checkout/webhook project above was already complete and working. Kept separate from the
rest of this README on purpose, so it's clear what's original project scope and what's the later
"what happens when things go wrong at scale" upgrade (the same pass was also applied to
`10-microservices`, as the portfolio's other "production hardened" project):

- **Resilience** — tool: `Microsoft.Extensions.Http.Resilience` (Polly under the hood). Used to
  wrap the Stripe Checkout Session HTTP call in a retry → circuit breaker → per-attempt timeout
  pipeline, plus explicitly disabling Stripe.net's own hidden internal retry
  (`SystemNetHttpClient`'s `maxNetworkRetries`) so it can't silently compound with the pipeline.
- **Data consistency** — pattern: `try/catch (DbUpdateException)` around the final save, backed
  by the existing unique index (no extra package). Used to fix a real concurrency bug in webhook
  deduplication, where two concurrent Stripe webhook deliveries for the same event could both
  crash instead of one being safely treated as a duplicate; also documents a second, structurally
  similar, deliberately *not* fixed race in checkout idempotency.
- **Observability** — tools: `Serilog.AspNetCore` (structured logging + correlation IDs) and
  `Microsoft.Extensions.Diagnostics.HealthChecks` + `...HealthChecks.EntityFrameworkCore` (real
  health checks). Used because none of this existed before - added from a clean slate so request
  logs can actually be correlated and dependency health is genuinely reported, not assumed.
- **Architecture** — pattern: Domain/Application/Infrastructure layering (plain folders/
  namespaces, no extra package). Used as the complementary pattern to `10-microservices`' CQRS,
  so the portfolio shows two different architectural approaches instead of repeating one.
- **Load testing** — tool: k6. Used to put a real, measured number on a specific,
  already-identified idempotency race under concurrency, not just generic throughput numbers.

See below for the full detail on each, including what's verified live vs. not.

## Production hardening

This project (alongside `10-microservices`) was deliberately upgraded past "demonstrates the
feature" into "what happens when things go wrong at scale" territory - resilience,
observability, data consistency, load testing, and architecture. Everything below is either
**verified live** (actually run and observed) or clearly marked **not live-verified** with the
specific reason why, rather than presented as if it were.

### Resilience (Polly, via `Microsoft.Extensions.Http.Resilience`)

`StripeCheckoutClient` used to call `new SessionService().CreateAsync(...)` directly - zero
retry, zero timeout, zero circuit breaker. A single dropped connection or a transient Stripe
429/5xx failed the whole checkout immediately. Now the Stripe-bound `HttpClient` carries a
composed pipeline (retry → circuit breaker → per-attempt timeout), registered in `Program.cs` and
factored into `StripeResiliencePipeline.Configure` so the exact same configuration can be
exercised directly in a test instead of a hand-copied duplicate:

- **Retry**: 3 attempts, exponential backoff with jitter, only on HTTP 429/5xx, `HttpRequestException`,
  or a pipeline timeout. A permanent 4xx (bad request, invalid key) is correctly never retried.
- **Circuit breaker**: opens once ≥50% of the last 10 seconds' requests fail (minimum 4 requests),
  stays open 15 seconds, then probes again.
- **Per-attempt timeout**: 5 seconds.

**Verified live** (`StripeResilienceTests.RealPipeline_RetriesThenOpensCircuit_...`): a fake
`HttpMessageHandler` that always throws is swapped in via `ConfigurePrimaryHttpMessageHandler`,
while the *real* pipeline registered in `Program.cs` stays wired up unchanged. First call: the
fake handler is invoked 4 times (1 initial + 3 retries) before the circuit opens. Second call,
immediately after: the handler is invoked 0 more times - `Polly.CircuitBreaker.BrokenCircuitException`
fires before the fake handler is ever touched again.

**A real bug this caught before it shipped**: Stripe.net's `SystemNetHttpClient` has its *own*
built-in retry (`maxNetworkRetries`, default 2 retries = 3 attempts), completely independent of
and invisible to the Polly pipeline above. Left at its default, every single Polly-level attempt
would have silently become up to 3 real network calls - multiplying actual Stripe API traffic and
confusing the circuit breaker's failure count, since Polly would only ever see Stripe.net's own
*final* result per attempt, never the intermediate failures it was retrying internally. Confirmed
with a throwaway console probe (a fake failing `HttpMessageHandler` behind `SystemNetHttpClient`):
default settings produced 3 real handler invocations for one logical call; `maxNetworkRetries: 0`
produced exactly 1. Fixed by explicitly passing `maxNetworkRetries: 0` wherever a `StripeClient`
is constructed, making the Polly pipeline the one and only retry authority.

### Data consistency

**Found and fixed: a TOCTOU race in webhook deduplication.** `WebhookService.HandleEventAsync`
checked `ProcessedWebhookEvents.AnyAsync(...)` for "have I seen this event before?", then later
saved a new row recording it - not atomic. Stripe genuinely does deliver the same event
concurrently (not just sequentially retried), so two deliveries could both pass the check before
either had saved, and the loser would crash on the unique-index violation instead of being
treated as the harmless duplicate it actually is. Fixed to match `CheckoutService`'s existing
(and already correct) idempotency-key handling: wrap the final save in `try/catch
(DbUpdateException)` and treat the loser as a no-op.

**Verified live, and in an unusually rigorous way** - the straightforward way to test this
(`WebhookTests`, which runs on EF Core's InMemory provider via `WebApplicationFactory`) turned out
to be a dead end:

- First attempt used `Task.WhenAll` on two in-process async calls. It passed *even with the fix
  reverted* - a false negative. Root cause: `Microsoft.Data.Sqlite`/EF's async calls mostly
  complete synchronously with no real yield point, so the two "concurrent" calls just ran
  back-to-back rather than racing.
- Fixed the timing problem (two genuinely separate connections, driven by `Task.Run` for real
  OS-thread parallelism, against a named shared-cache Sqlite in-memory database) - and hit a
  *second*, more fundamental problem: **EF Core's InMemory provider does not enforce unique
  indexes across separate `SaveChanges` calls at all.** Confirmed with an isolated reproduction
  (two `DbContext`s, same in-memory database name, both inserting the same unique key - both
  inserts succeeded, 2 rows, no exception). This is a real, documented limitation of the InMemory
  provider, not specific to this project - and it means the existing `WebhookTests` suite (which
  all runs on InMemory) could never have caught this race even if it tried, regardless of whether
  the fix was present.
- The actual test (`WebhookServiceConcurrencyTests`, in a dedicated Sqlite-backed suite) uses
  Sqlite instead, specifically because it's a real relational engine that enforces unique
  constraints the way SQL Server (this project's real production database) does. Confirmed the
  test is meaningful, not just passing for the wrong reason: reverted the fix, ran it 5 times
  (reliably failed, "Expected processedCount to be 1, but found 2"), restored the fix, ran it 5
  times again (reliably passed).

**Known, flagged, not fixed**: `CheckoutService.CreateCheckoutAsync` has the same *shape* of race
on its own idempotency key, one step earlier in the flow - two concurrent requests with the same
`Idempotency-Key` can both pass the initial existence check, and both create a full `Order` *and*
a full real Stripe Checkout Session, before either reaches the final unique-index save that
`WebhookService` just got fixed to handle. Only one `IdempotentRequest` row survives, but **both**
orders and both Stripe sessions were genuinely created - the loser is an orphaned, real order with
a real payment link nobody will ever be shown. Deliberately left unfixed in this pass (closing it
properly means reserving the idempotency key *before* any work starts, not just at the end - a
real change to the method's structure, not a one-line catch) and documented here rather than
silently left for someone to discover later. The `checkout_retry` load-test scenario (see below)
exists specifically to put a real, measured number on how often this fires under concurrency.

### Observability

Added from a clean slate (there was no Serilog, no structured logging, no health checks, no
correlation IDs beforehand):

- **Serilog**, with `CorrelationIdMiddleware` (generates or reuses an `X-Correlation-Id` header,
  pushes it plus the current `Activity.TraceId` into every log line via `LogContext.PushProperty`)
  and `UseSerilogRequestLogging()`.
- **Health checks** at `/health` (JSON body via `JsonHealthCheckWriter`, not just the bare
  "Healthy"/"Unhealthy" string ASP.NET Core returns by default): `AddDbContextCheck<AppDbContext>`
  plus a custom `StripeConfigurationHealthCheck`.
- The Stripe health check is a **configuration** check, not a reachability probe - deliberately.
  There's no live Stripe account connected to this project (see "Stripe keys" above), so a real
  network probe against Stripe's API would always report "down" regardless of Stripe's actual
  status, which would be actively misleading. Reporting `Degraded` (not `Unhealthy` - product
  browsing still works fine) specifically when `SecretKey`/`WebhookSecret` are unset is the
  honest version of the same signal an operator actually wants.

**Verified live**: started the API, hit `/health` - got back
`{"status":"Degraded","checks":[{"name":"database","status":"Healthy",...},{"name":"stripe-configuration","status":"Degraded","description":"Checkout and webhook processing are disabled - missing: Stripe:SecretKey, Stripe:WebhookSecret.",...}]}`.
Hit `/api/products` with no header, then again with `X-Correlation-Id: my-test-corr-id` - the
first got back an auto-generated `req-xxxxxxxxxxxx` id, the second echoed the exact id supplied.
Both requests' correlation ids showed up correctly in the Serilog console output, including on
the `/health` endpoint's own internal "Health check stripe-configuration with status Degraded..."
log line.

**A second real bug this caught**: moving the pre-existing bootstrap migration call (previously a
top-level statement running `AppDbContext(...).Database.Migrate()` *before* `builder.Build()`)
surfaced a pre-existing, unrelated footgun - EF Core's CLI design-time tooling builds the app's
own host to discover the `DbContext`, which means it executes every top-level statement that
precedes `builder.Build()` along the way. Confirmed live: running `dotnet ef migrations add` (and
even the read-only `dotnet ef migrations list`) silently applied a real, pending migration to the
actual LocalDB database - not just `dotnet ef database update`. Fixed by moving the migration call
to run *after* `builder.Build()`, against the already-configured DI-registered `AppDbContext`
instead of a separately constructed one - EF's host-factory resolver stops execution as soon as
`Build()` is called, so nothing after that point runs during `dotnet ef` commands, only during a
real `dotnet run`. Re-verified: ran `migrations add`/`migrations list`/`migrations remove` several
times afterward with a dropped local database - it stayed dropped; only a real `dotnet run`
recreated and migrated it.

### Architecture: Domain / Application / Infrastructure layering

Chosen as the complementary pattern to `10-microservices`' CQRS (MediatR), rather than repeating
it, so the two production-hardening projects demonstrate breadth instead of the same pattern
twice. `Domain/Entities` has zero dependencies on anything else; `Application` depends only on
`Domain` and its own abstractions (`IStripeCheckoutClient`, `IStripeWebhookVerifier`);
`Infrastructure` implements those abstractions and is the only layer that knows about EF Core,
Stripe.net, or the resilience pipeline. Controllers depend on `Application`, never directly on
`Infrastructure`.

This is **folder/namespace layering within one project**, not separate assemblies with compiler-
enforced project-reference boundaries - worth being explicit about, since nothing stops a
`Domain` file from adding a `using` for `Infrastructure` and the compiler would not object. For a
single, smallish bounded API like this one, a full multi-project split (`Domain.csproj`,
`Application.csproj`, `Infrastructure.csproj`, each only referencing the one below it) would be
over-engineering relative to its actual size; the folder-level version gets the same *readability
and dependency-direction* benefit for a fraction of the ceremony. A larger system, or one where
several teams own different layers independently, would be the point at which enforcing the
boundary at compile time (not just convention) earns its cost.

**Two real, non-obvious things this move actually broke, both found and fixed before landing**:

1. **Renaming an EF Core entity's namespace is not a no-op.** EF Core's migration snapshot
   (`AppDbContextModelSnapshot.cs`) records every entity by its fully-qualified CLR name as a
   string. Moving `Order`/`Product`/etc. from `Models.Entities` to `Domain.Entities` changes that
   name, and EF would otherwise see it as an entirely different entity type - generating a
   migration that drops and recreates the real tables. Verified this was handled correctly, not
   assumed: manually updated the snapshot's and migration designer's string literals to the new
   namespace (the actual `Up`/`Down` SQL in `20261218115216_InitialCreate.cs` only references
   table/column name *strings*, never C# types, so this was safe), then ran
   `dotnet ef migrations add VerifyNoSchemaChange` as a direct check - it generated a migration
   with completely empty `Up()`/`Down()` methods, confirming EF saw zero model difference. That
   throwaway migration was then removed.
2. **A namespace literally named `Stripe` shadows the `Stripe` NuGet package's own root
   namespace.** `Infrastructure/Stripe/StripeCheckoutClient.cs`, with its own namespace ending in
   `...Infrastructure.Stripe`, failed to compile on `new Stripe.RequestOptions` - `CS0234: the
   type or namespace 'RequestOptions' does not exist in the namespace '...Infrastructure.Stripe'`.
   C#'s qualified-name lookup checks enclosing namespaces before external `using` directives, so
   from within `...Infrastructure.Stripe`, the identifier `Stripe` resolved to *itself* (visible
   as a nested namespace of `...Infrastructure`) instead of the external SDK's `Stripe` namespace.
   Fixed by renaming the folder/namespace to `Infrastructure/Payments` instead - not just a
   one-line workaround (`global::Stripe.RequestOptions`), since the same shadow would silently
   reappear for any future qualified `Stripe.X` reference anywhere in that namespace.

### Load testing

`load-test/checkout-flow.js` - **not run yet** (k6 installs via `winget` here, but *executing*
`k6.exe` is blocked outright, "Access is denied" - confirmed via both a direct invocation and
`Start-Process`, the same block that's affected installers throughout this whole portfolio).
Three scenarios: `catalog` (read load), `checkout_new` (fresh idempotency key per request),
`checkout_retry` (every concurrent request uses the *same* idempotency key - designed specifically
to put a real number on the `CheckoutService` race flagged above). See `load-test/README.md` for
the full design, including why the script's own in-process order-id tracking cannot prove
anything across VUs (k6 runs every VU in an isolated JS context) and what the actual post-run
database verification step is.

## Tools, packages & software

**Software & runtime**

| Item | Version | Why it's used |
|---|---|---|
| .NET SDK / ASP.NET Core | `net11.0` | Builds and runs the checkout, order, and webhook API |
| SQL Server LocalDB | Local dev | Stores products, orders, idempotency keys, and processed webhook event IDs |
| Node.js / npm | Local dev | Installs dependencies and runs the Angular storefront |
| Stripe (test mode) + Stripe CLI | Optional for live testing | Hosts the Checkout payment page and forwards signed webhooks to localhost |
| k6 | Not run in this environment | Load test (`load-test/`) - see "Load testing" above for why |

**Backend packages**

| Package | Version | Why it's used |
|---|---|---|
| `Stripe.net` | `53.3.0` | Official Stripe SDK used to create Checkout Sessions and verify `Stripe-Signature` HMAC headers |
| `Microsoft.EntityFrameworkCore.SqlServer` | `10.0.1` | Connects Entity Framework Core to SQL Server |
| `Microsoft.EntityFrameworkCore.InMemory` | `10.0.1` | Lets the API run without SQL Server in automated tests |
| `Microsoft.EntityFrameworkCore.Design` | `10.0.1` | Lets EF Core CLI generate database migrations from our C# models |
| `Microsoft.AspNetCore.OpenApi` | `11.0.1` | Generates OpenAPI metadata for the API endpoints |
| `Swashbuckle.AspNetCore` | `11.0.1` | Serves Swagger UI to inspect and call endpoints |
| `Microsoft.Extensions.Http.Resilience` | `11.1.0` | Polly-based retry/circuit-breaker/timeout pipeline for the Stripe-bound `HttpClient` |
| `Serilog.AspNetCore` | latest | Structured logging with correlation IDs, replacing the default console logger |
| `Microsoft.Extensions.Diagnostics.HealthChecks.EntityFrameworkCore` | `10.0.1` | `AddDbContextCheck<AppDbContext>()` for `/health` |

**Frontend packages (`frontend/`)**

| Package | Version | Why it's used |
|---|---|---|
| `@angular/*` (`common`, `compiler`, `core`, `forms`, `platform-browser`, `router`) | `^22.3.0` | Builds the catalog, cart, success, and cancelled pages |
| `rxjs` | `~7.8.0` | Handles async HTTP calls to the backend API |
| `tslib` | `^2.3.0` | Shared runtime helper functions generated by TypeScript |
| `@angular/cli`, `@angular/build`, `@angular/compiler-cli` | `^22.3.x` | Dev server, compiler, and production build tooling |
| `typescript` | `~6.0.2` | Type-safe frontend code |
| `vitest`, `jsdom` | `^5.0.0` / `^31.0.0` | Fast unit testing in a simulated browser DOM |
| `prettier` | `^3.8.1` | Keeps frontend formatting consistent |

**Backend testing packages**

| Package | Version | Why it's used |
|---|---|---|
| `xunit` | `2.9.3` | Runs checkout idempotency, signature verification, and webhook deduplication tests |
| `xunit.runner.visualstudio` | `3.1.5` | Lets `dotnet test` and Visual Studio discover and run xUnit tests |
| `FluentAssertions` | `7.2.0` | Makes test assertions read like plain English sentences |
| `Microsoft.NET.Test.Sdk` | `17.14.1` | Core test runner platform used by `dotnet test` |
| `Microsoft.AspNetCore.Mvc.Testing` | `10.0.1` | Boots the real API in memory with `FakeStripeCheckoutClient` and real Stripe crypto |
| `System.Security.Cryptography.Pkcs` | `9.0.23` | Explicit version pin for cryptographic support in the test project |
| `coverlet.collector` | `6.0.4` | Collects code coverage data when running tests |
| `Microsoft.EntityFrameworkCore.Sqlite` | `10.0.1` | A real relational engine (unlike EF Core's InMemory provider) that actually enforces unique constraints - needed to genuinely test the webhook-dedup concurrency fix |
| `SQLitePCLRaw.bundle_e_sqlite3` | `2.1.12` | Explicit override of `Microsoft.EntityFrameworkCore.Sqlite`'s default transitive dependency, which resolves to a version with a published high-severity advisory |

## What this project demonstrates

- A real Stripe Checkout + webhook integration using Stripe's official .NET SDK
- Idempotency keys applied at both our own API boundary and passed through to Stripe
- Real webhook signature verification, tested without needing a live Stripe account
- Safe handling of duplicate webhook deliveries, including under genuine concurrency, not just sequential retries
- Config kept "ready to connect" rather than hard-coding or faking away a real third-party dependency
- A composed Polly resilience pipeline (retry → circuit breaker → timeout) around the one real outbound network call in the project
- Structured logging, correlation IDs, and real health checks (including an honest "configuration," not "reachability," check for a third-party dependency with no real account connected)
- Domain/Application/Infrastructure layering, with the actual tradeoffs of doing it as folders-in-one-project rather than separate assemblies spelled out, not glossed over
- A load test designed around a specific, already-identified race condition, not just generic throughput numbers

See "Production hardening" above for the full detail, including what's verified live vs. not.
