// k6 load test for the Payments & Webhooks API, run directly against PaymentsWebhooks.Api
// (port 5035 by default - see Properties/launchSettings.json).
//
// NOT RUN YET IN THE ENVIRONMENT THIS WAS WRITTEN IN - the same endpoint-security block that
// has affected installers throughout this whole portfolio also blocks *executing* k6.exe here
// ("Access is denied", confirmed via both a direct invocation and Start-Process - see
// 10-microservices/load-test/README.md for the same finding on that project). Written carefully
// against k6's documented API, but needs to actually run on a machine where k6 works (e.g. at
// home) to get real numbers - don't trust the "expected behavior" comments below until then.
//
// Run the app with ASPNETCORE_ENVIRONMENT=Testing before load testing (see this folder's
// README for why) - that uses an InMemory database and FakeStripeCheckoutClient instead of a
// real Stripe account, since no live Stripe keys are connected to this portfolio project.
//
// Three scenarios, selected with --env SCENARIO=...:
//
//   catalog        - GET /api/products in a loop. Pure read load, no side effects.
//   checkout_new   - POST /api/checkout with a fresh Idempotency-Key per request (the realistic
//                    "many different customers checking out" case).
//   checkout_retry - POST /api/checkout with the SAME Idempotency-Key from every VU at once (the
//                    "network retry / impatient double-click, but many of them concurrently"
//                    case - this is the one that actually exercises CheckoutService's
//                    idempotency-key race under real concurrency; see this folder's README).

import http from 'k6/http';
import { check, sleep } from 'k6';
import { Counter, Trend } from 'k6/metrics';

const BASE_URL = __ENV.BASE_URL || 'http://localhost:5035';
const SCENARIO = __ENV.SCENARIO || 'catalog';

// Fixed across every VU/iteration in the checkout_retry scenario - deliberately not randomised,
// since the whole point is many concurrent requests racing on the exact same key.
const SHARED_RETRY_KEY = 'load-test-shared-idempotency-key';

export const options = {
  scenarios: {
    catalog: {
      executor: 'constant-vus',
      vus: 20,
      duration: '20s',
      exec: 'catalog',
    },
    checkout_new: {
      executor: 'constant-vus',
      vus: 10,
      duration: '20s',
      exec: 'checkoutNew',
    },
    checkout_retry: {
      executor: 'constant-vus',
      vus: 15,
      duration: '10s',
      exec: 'checkoutRetry',
    },
  },
  thresholds: {
    http_req_duration: ['p(95)<1000'],
  },
};

// Only the scenario named by SCENARIO actually runs - k6 scenarios declared above but not
// selected are inert. See README for why this is simpler than k6's own scenario-selection
// flags for a three-scenario script like this one.
if (!['catalog', 'checkout_new', 'checkout_retry'].includes(SCENARIO)) {
  throw new Error(`Unknown SCENARIO '${SCENARIO}' - expected catalog, checkout_new, or checkout_retry`);
}
for (const name of Object.keys(options.scenarios)) {
  if (name !== SCENARIO) {
    options.scenarios[name].vus = 0;
    options.scenarios[name].duration = '1s';
  }
}

const checkoutSuccess = new Counter('checkout_success_responses');
const checkoutBadRequest = new Counter('checkout_bad_request_responses');
const checkoutOtherError = new Counter('checkout_other_error_responses');
const checkoutLatency = new Trend('checkout_latency_ms', true);
// Tracks order IDs returned, but ONLY within this one VU - k6 runs every VU in its own
// isolated JS context with no shared memory, so a module-level Set here cannot see order IDs
// returned to a *different* VU. It's still useful (it catches the race within a single VU's
// own sequential iterations), but it is NOT sufficient to prove idempotency held across all
// VUs - see this folder's README for the actual cross-VU verification step (a database query
// after the run), which is the one that matters for checkout_retry.
const orderIdsSeenByThisVu = new Set();

function checkoutPayload() {
  return JSON.stringify({
    customerName: 'Load Test Customer',
    customerEmail: 'loadtest@example.com',
    items: [{ productId: 1, quantity: 1 }], // "Handloom Cotton Kurta" - always present in seed data
  });
}

export function catalog() {
  const res = http.get(`${BASE_URL}/api/products`);
  check(res, { 'status is 200': (r) => r.status === 200 });
  sleep(0.1);
}

export function checkoutNew() {
  const res = http.post(`${BASE_URL}/api/checkout`, checkoutPayload(), {
    headers: {
      'Content-Type': 'application/json',
      'Idempotency-Key': `${__VU}-${__ITER}-${Date.now()}`,
    },
  });

  recordCheckoutResult(res);
  sleep(0.1);
}

export function checkoutRetry() {
  const res = http.post(`${BASE_URL}/api/checkout`, checkoutPayload(), {
    headers: {
      'Content-Type': 'application/json',
      'Idempotency-Key': SHARED_RETRY_KEY,
    },
  });

  recordCheckoutResult(res);

  if (res.status === 200) {
    orderIdsSeenByThisVu.add(JSON.parse(res.body).orderId);
  }
}

function recordCheckoutResult(res) {
  check(res, {
    'status is 200 or a handled failure (400), not a raw 5xx crash': (r) => [200, 400].includes(r.status),
  });

  checkoutLatency.add(res.timings.duration);

  if (res.status === 200) {
    checkoutSuccess.add(1);
  } else if (res.status === 400) {
    checkoutBadRequest.add(1);
  } else {
    checkoutOtherError.add(1);
  }
}

export function handleSummary(data) {
  console.log(`\n=== Scenario: ${SCENARIO} ===`);
  if (SCENARIO === 'checkout_retry') {
    console.log(`Distinct order IDs seen by this VU alone: ${orderIdsSeenByThisVu.size} (per-VU only - `
      + 'does not prove idempotency held across other VUs; run the DB query in the README instead.)');
  }
  return {
    stdout: JSON.stringify(data, null, 2),
  };
}
