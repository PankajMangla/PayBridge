# PayBridge

PayBridge is a small payment-orchestration service I built for the take-home.
A merchant POSTs a payment, it gets fraud-checked over gRPC, sent to a provider
over HTTP, and the lifecycle events flow through Kafka into Postgres. The whole
point of the exercise is observability, so the thing I cared most about is that
you can follow one payment end to end as a single distributed trace across all
of those hops.

Everything runs as separate containers and talks over the network, so the
traces are real and not faked in-process.

## How it fits together

```
 Merchant  ── POST ──►  Payment API ── gRPC ──►  Fraud Service (stub)
                            │
                            │  HTTP (circuit breaker)
                            ▼
                       Provider Stub ── async ──► POST /webhooks/provider
                            │                          │
                            │ publishes event          │ publishes event
                            ▼                          ▼
                     ┌──────────────────────────────────┐
                     │              Redpanda             │
                     └──────────────────────────────────┘
                                       │
                                       ▼
                            Settlement Consumer
                                       │
                                       ▼
                                   Postgres
```

Every service ships traces, metrics, and logs over OTLP to an OpenTelemetry
Collector. The collector forwards traces to Jaeger and exposes metrics for
Prometheus to scrape. Redpanda is the Kafka broker (Kafka API-compatible, just
lighter to run locally).

The Fraud Service and Provider are intentionally stubs — they return random
approve/decline and success/failure after a short delay. The Payment API,
webhook handling, and the settlement consumer have the real logic.

## Running it

You'll need Docker Desktop running. Then:

```
docker compose up --build
```

The first build pulls NuGet packages and builds five images, so give it a few
minutes. After that it's quick.

Once it's up, send a payment (this is cmd/PowerShell-friendly with the `^`
continuations — drop them and use `\` on a shell):

```
curl -X POST http://localhost:5100/api/payments ^
  -H "Content-Type: application/json" ^
  -d "{\"merchantId\":\"merchant_acme\",\"idempotencyKey\":\"key-001\",\"amount\":42.50,\"currency\":\"USD\",\"customerEmail\":\"alice@example.com\",\"method\":\"CreditCard\"}"
```

Now open Jaeger at http://localhost:16686, pick `payment-api` from the service
dropdown and hit Find Traces. You should see one trace that walks through
`payment-api` → `fraud-service` (gRPC) → `provider-stub` (HTTP) → back into
`payment-api` on the webhook callback → `settlement-consumer` (Kafka).

For metrics, Prometheus is at http://localhost:9090 — try querying
`paybridge_payments_total` or `paybridge_payment_duration_milliseconds_bucket`.

Where things live:

- Payment API — http://localhost:5100
- Provider stub — http://localhost:5102
- Jaeger (traces) — http://localhost:16686
- Prometheus (metrics) — http://localhost:9090
- OTel Collector OTLP — localhost:4317 (gRPC) / 4318 (HTTP)
- Redpanda (external listener) — localhost:19092
- Postgres — localhost:5432, user/password `paybridge`/`paybridge`

There are also a couple of operational endpoints:

- `GET /health/live` and `GET /health/ready` (more on these below)
- `POST /admin/processing/disable` / `POST /admin/processing/enable` — the kill
  switch. Once disabled, `POST /api/payments` returns 503 until you re-enable it.

## Tracing across the boundaries

This was the interesting part. Within a single process the OTel instrumentation
handles propagation for you, but the two places that needed thought were Kafka
and the webhook.

For Kafka I inject the W3C trace context into the message headers on publish,
and the consumer extracts it and uses it as the parent of its consume span.
That's what stitches the consumer's spans onto the original payment trace
instead of them showing up as orphans. The inject/extract helpers are in
`src/Shared/Telemetry.cs`.

The webhook is the honest hard case. A real provider's webhook is a brand-new
HTTP request with no `traceparent` from the original flow, so there's nothing to
propagate. In this submission the provider stub runs as its own container but
still originates the call itself, so context happens to flow through the
HttpClient instrumentation. In production it wouldn't, and the right fix is to
stash the originating trace context against the `providerTransactionId` when you
make the outbound call, then attach it as an `ActivityLink` when the webhook
comes back. I didn't build the cached-link version because the stub doesn't need
it, but that's the pattern I'd reach for.

## Metrics

On top of the usual ASP.NET Core and HttpClient instrumentation, the Payment API
emits a few business metrics from a `PayBridge` meter:

- `paybridge.payments.total` — counter, tagged with `status` and `method`. This
  is your throughput plus the success/failure split.
- `paybridge.payment.duration` — histogram in ms, tagged with `outcome`
  (submitted / fraud_rejected / circuit_open). Feeds the latency SLO.
- `paybridge.provider.circuit_open.total` — counter, bumped whenever the provider
  circuit breaker rejects a call. Lets on-call see the breaker tripping.
- `paybridge.processing.enabled` — gauge, 1 or 0, mirrors the kill switch so its
  state shows up on a dashboard.

I deliberately kept the tags low-cardinality. No `merchantId`, no email, no
`paymentId` on anything — those would blow up the metric series count.

## Health checks

The two probes mean different things on purpose. Liveness never touches a
dependency: if Postgres is flaky I don't want the orchestrator killing and
restarting the container straight back into the same problem. Readiness only
fails (503) on the dependency that's actually critical — Postgres — because the
API can't durably accept a payment without it. Kafka and the cache I treat as
degraded-but-still-serving, so they don't pull the instance out of rotation.

## Logging

Logs go through the normal `ILogger` and are exported to the collector as OTel
log records, which means they carry the active trace and span id — so a log line
links straight back to its trace. I keep emails and anything card-related out of
the message templates (see the PII note).

## Resilience

A few things in here:

- **Idempotency** on payment creation. The key is `merchantId + idempotencyKey`,
  cached in memory, with a unique DB index behind it as a backstop. A duplicate
  POST returns the original `paymentId` without re-running fraud or charging the
  provider again.
- **Webhook idempotency** — if the payment is already in a terminal state the
  handler just acks and does nothing, so duplicate callbacks are harmless.
- **Settlement dedup** — the consumer checks for an existing settlement row per
  `paymentId` before inserting.
- **At-least-once delivery** — the consumer commits offsets manually, so a crash
  mid-handle redelivers the message. Combined with the dedup check that's safe.
- **Provider circuit breaker** — the outbound provider HttpClient uses the
  standard resilience handler (timeout + retry + circuit breaker). When the
  breaker is open the payment is marked failed with `provider_unavailable`, the
  caller gets a 503, and the `circuit_open` counter ticks so you can see it.
- **Kill switch** — `POST /admin/processing/disable` flips an in-process gate so
  an operator can stop accepting payments mid-incident without a redeploy.
  Re-enable with the matching endpoint.

## SLOs

1. **Availability** — 99.5% of `POST /api/payments` return 2xx, excluding 4xx
   validation errors. Alert when the 5xx rate goes above 1% over five minutes.
2. **Latency** — p95 of payment acceptance under 800ms, p99 under 1.5s. Alert on
   a burn-rate window over target rather than a single spike.
3. **Settlement lag** — p99 of completed payments persisted to SQL within 30s of
   the provider callback. Alert if p99 stays above 60s for five minutes.

## Runbook: settlement consumer stopped processing

If settlements stop showing up in Postgres:

1. Check the consumer logs first — `docker compose logs settlement-consumer
   --tail=200` — for a repeating exception.
2. Look at consumer-group lag: `docker compose exec redpanda rpk group describe
   settlement-consumer`. Growing lag with the container still up usually means
   either a poison message or the consumer can't reach the DB.
3. Check Postgres health and disk. The consumer fails closed — a DB error leaves
   the offset uncommitted, so messages redeliver once the DB is back.
4. If it's a single poison message, there's no DLQ in this MVP yet, so you'd have
   to inspect it and manually advance the offset. Adding a dead-letter topic is
   the obvious follow-up.
5. To stop the bleeding while you dig in, scale the consumer to 0 replicas. The
   producer side keeps working and events just sit in Redpanda's retention
   window until you bring it back.

## PII and data handling

- Customer email never goes into a trace attribute or a metric tag.
- The only place an email touches a log is the fraud-check line at Info level;
  in a real deployment that should be hashed or dropped.
- No card data ever enters this service — the API only takes a `PaymentMethod`
  enum.
- Amounts aren't customer-identifying on their own, so they're fine in metrics.

## Keeping observability costs sane at 1k payments/min

- Tail-sample at the collector: keep 100% of error traces and something like
  5–10% of the successful ones.
- Watch metric cardinality — no high-cardinality tags like `merchantId` on
  histograms.
- Info level in prod, Debug behind a flag.
- Kafka retention can stay short (a day or three) since settlement is durable in
  SQL anyway, so the queue isn't the system of record.

## Tests

```
dotnet test
```

`tests/PayBridge.Tests` has a handful of fast unit tests over the bits most
likely to break quietly: idempotency lookup and per-merchant scoping, the kill
switch toggle, and the Kafka trace-context round trip (inject into headers,
extract, assert the trace and span ids survive). That last one matters most —
it's the mechanism the whole single-trace story rests on.

I went with unit tests because they pin the fiddly logic in milliseconds with no
infrastructure to spin up. The next test I'd write is one Testcontainers
integration test that drives a payment through to a settlement row in SQL.

## What I didn't do (and why)

A few things are intentionally left out to keep this focused:

- **Real auth.** There's none. In production this wants an API key per merchant
  and mTLS on the internal gRPC hop.
- **Redis.** Idempotency and the kill switch live in process memory, which is
  fine for a single replica but won't survive horizontal scaling — the gate
  would only flip on one instance. Moving both to Redis is the fix.
- **DLQ / outbox.** No dead-letter topic on the consumer and no outbox on the
  producer side. Both are the natural next resilience steps.
- **Dashboards.** Prometheus has the raw metrics but there are no Grafana
  dashboards or alert rules wired up on top.
- **Deeper health checks.** Readiness only probes the critical DB; I'd add a
  Kafka probe reported as degraded rather than failing.

## A note on AI tools

I used Claude to move faster on the boilerplate-heavy parts: the docker-compose
and OTel collector config, the Dockerfiles, the OpenTelemetry registration, and
scaffolding the custom metrics, circuit-breaker wiring, and unit tests. I also
used it to sanity-check the Kafka propagation approach.

The architecture, the scoping calls, the trace-linking explanation, the SLO
targets, the metric and tag-cardinality decisions, and the runbook are mine.
