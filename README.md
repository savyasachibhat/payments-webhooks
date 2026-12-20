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
      Controllers/     Checkout, Orders, Products, Webhooks
      Models/Entities/  Product, Order, OrderItem, IdempotentRequest, ProcessedWebhookEvent
      Services/         CheckoutService, WebhookService, Stripe client wrappers
      Data/             AppDbContext + EF Core migrations
    tests/PaymentsWebhooks.Tests/
      Integration/      Checkout idempotency, webhook signature + dedup tests
  frontend/
    src/app/
      catalog/              Product list + cart + "proceed to checkout"
      checkout-success/     Shows order status after returning from Stripe
      checkout-cancelled/   Shown if the shopper backs out of Stripe's page
      services/              Thin HTTP wrappers (products, checkout, orders)
```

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

## Tools, packages & software

**Software & runtime**

| Item | Version | Why it's used |
|---|---|---|
| .NET SDK / ASP.NET Core | `net11.0` | Builds and runs the checkout, order, and webhook API |
| SQL Server LocalDB | Local dev | Stores products, orders, idempotency keys, and processed webhook event IDs |
| Node.js / npm | Local dev | Installs dependencies and runs the Angular storefront |
| Stripe (test mode) + Stripe CLI | Optional for live testing | Hosts the Checkout payment page and forwards signed webhooks to localhost |

**Backend packages**

| Package | Version | Why it's used |
|---|---|---|
| `Stripe.net` | `53.3.0` | Official Stripe SDK used to create Checkout Sessions and verify `Stripe-Signature` HMAC headers |
| `Microsoft.EntityFrameworkCore.SqlServer` | `10.0.1` | Connects Entity Framework Core to SQL Server |
| `Microsoft.EntityFrameworkCore.InMemory` | `10.0.1` | Lets the API run without SQL Server in automated tests |
| `Microsoft.EntityFrameworkCore.Design` | `10.0.1` | Lets EF Core CLI generate database migrations from our C# models |
| `Microsoft.AspNetCore.OpenApi` | `11.0.1` | Generates OpenAPI metadata for the API endpoints |
| `Swashbuckle.AspNetCore` | `11.0.1` | Serves Swagger UI to inspect and call endpoints |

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

## What this project demonstrates

- A real Stripe Checkout + webhook integration using Stripe's official .NET SDK
- Idempotency keys applied at both our own API boundary and passed through to Stripe
- Real webhook signature verification, tested without needing a live Stripe account
- Safe handling of duplicate webhook deliveries
- Config kept "ready to connect" rather than hard-coding or faking away a real third-party dependency
