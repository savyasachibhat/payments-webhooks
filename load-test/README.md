# Load testing — checkout flow

**Status: script written and reviewed carefully, but not actually run anywhere yet.** The same
endpoint-security block that has affected installers throughout this whole portfolio also blocks
*executing* `k6.exe` on this machine ("Access is denied", confirmed via both a direct invocation
and `Start-Process` - see `10-microservices/load-test/README.md` for the identical finding on
that project). This needs to actually run on a machine where k6 works (e.g. at home) before any
of the numbers below can be trusted as real.

## What this tests

`checkout-flow.js` hits `PaymentsWebhooks.Api` directly (`http://localhost:5035` by default - see
`Properties/launchSettings.json`). Three independent scenarios, selected with `--env SCENARIO=`:

```powershell
# Read-only load against the product catalog
k6 run --env SCENARIO=catalog checkout-flow.js

# Checkout with a fresh Idempotency-Key per request (many different customers)
k6 run --env SCENARIO=checkout_new checkout-flow.js

# Checkout with the SAME Idempotency-Key from every concurrent request
k6 run --env SCENARIO=checkout_retry checkout-flow.js
```

## Run the app in the `Testing` ASP.NET Core environment first

```powershell
$env:ASPNETCORE_ENVIRONMENT = "Testing"
dotnet run --project backend/src/PaymentsWebhooks.Api
```

This is deliberate, not a shortcut: no real Stripe account is connected to this portfolio
project (`Stripe:SecretKey`/`Stripe:WebhookSecret` are blank in `appsettings.json` by design).
`Testing` mode swaps in `FakeStripeCheckoutClient` (no real network call, no real key needed) and
an InMemory database, so the checkout flow - idempotency handling, order creation, the database
writes - is genuinely load-tested end to end; only the external call to Stripe itself is faked,
which is the one piece nobody can load-test honestly without a real Stripe account anyway.

## `checkout_retry`: the one that actually matters

`checkout_new` proves throughput for the common case. `checkout_retry` is designed to surface a
**specific, already-identified, not-yet-fixed finding**: `CheckoutService.CreateCheckoutAsync`
checks for an existing `IdempotentRequest` row, and only enforces real uniqueness at the very end
via a try/catch around the final `SaveChangesAsync` (the unique index on `IdempotencyKey`). That
final catch is correct and tested (see `CheckoutTests.CreateCheckout_RetriedWithSameIdempotencyKey_...`)
- but it only catches the race at the *last* step. Between the initial check and that final save,
the method already creates an `Order` row and calls Stripe for a real Checkout Session. If two
requests with the same key both pass the initial check before either has saved anything (exactly
what many concurrent VUs hitting the same key is designed to produce), **both** create a full
order and a full Stripe session - only one of the two `IdempotentRequest` rows survives, but both
orders and both Stripe sessions were still genuinely created. The loser's order is an orphan:
real, paid-for-if-the-customer-completes-it, and never returned to anyone.

This is a known, flagged gap, not something this load test is expected to "pass" - see the main
README's data-consistency section. `checkout_retry` exists to put a real, measurable number on
how often it happens under concurrency, not to prove it doesn't.

### Verifying it after a run (the step the script itself cannot do)

k6 runs every VU in its own isolated JS context with no shared memory between VUs, so there is no
way for the script itself to count "how many distinct orders got created across every VU" - it
can only see its own VU's responses (see the `orderIdsSeenByThisVu` comment in the script). The
real check is a database query after the run:

```sql
-- Testing environment uses an InMemory database, so this can't be queried with SQL directly -
-- easiest is to add a temporary debug endpoint, or point the app at a real SqlServer
-- (Database:Provider=SqlServer) for this specific load test run instead, then:
SELECT COUNT(*) FROM Orders WHERE CustomerEmail = 'loadtest@example.com';
```

If this returns 1, the race did not fire during this run (it's a race, not a guarantee - a clean
run doesn't prove it's fixed, it just didn't happen to trigger this time). If it returns more
than 1, that's the race, reproduced under real load.

## Custom metrics in the script

| Metric | What it means |
|---|---|
| `checkout_success_responses` / `checkout_latency_ms` | 200 OK responses and their latency |
| `checkout_bad_request_responses` | 400s - expected to be ~0 given the fixed, valid payload used |
| `checkout_other_error_responses` | Anything else - should be near-zero; a non-zero count here on `checkout_new` is a genuine bug, not expected noise |

## Running it and recording real numbers

1. `$env:ASPNETCORE_ENVIRONMENT = "Testing"; dotnet run --project backend/src/PaymentsWebhooks.Api`
2. Run `catalog` and `checkout_new` - record success rate and p50/p95 latency from k6's summary.
3. Switch `Database:Provider` to `SqlServer` (so the race's evidence survives and is queryable;
   InMemory would also technically allow duplicate orders here since it doesn't enforce the
   `IdempotencyKey` unique index either - see the main README's data-consistency section for that
   separate finding about the InMemory provider) and re-run the app.
4. Run `checkout_retry`, then run the `SELECT COUNT(*) FROM Orders ...` query above.
5. Record the actual order count next to this README as a real, dated finding - not as an
   "expected" result, since this one hasn't been observed live yet.
