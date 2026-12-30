# Record AI usage per store and enforce a monthly quota

- **Status:** Approved by the owner on 2026-12-30, with every recommendation accepted
- **Tickets:** [ZuhriDeveloper/Materia#32](https://github.com/ZuhriDeveloper/Materia/issues/32), [ZuhriDeveloper/Materia#33](https://github.com/ZuhriDeveloper/Materia/issues/33), [ZuhriDeveloper/Materia#34](https://github.com/ZuhriDeveloper/Materia/issues/34)
- **Affected:** Materia backend, web UI, `deploy/`. No Android code change.
- **Date:** 2026-12-30
- **Code read at:** `main` b4ee0ec

## Context

Materia is one app and one database serving many stores. The platform owner pays the AI bill for all of them, but cannot see which store uses how much, and nothing limits a store's use.

**Already decided:**

- One API key per provider, kept in server configuration.
- The platform owner pays.
- Every AI call is recorded per store.
- SuperAdmin sets a monthly quota per store, in Token Materia.

## Current behaviour

Paths are under `Materia.Backend/` unless noted.

| Feature | Provider call | Where |
|---|---|---|
| Voice: audio to text | Groq `whisper-large-v3-turbo` | `Materia.Infrastructure/Sales/GroqWhisperTranscriptionService.cs:22-57` |
| Voice: text to order lines | DeepSeek `deepseek-v4-flash` | `Materia.Infrastructure/Sales/DeepSeekVoiceOrderParser.cs:46-81` |
| Invoice scan | Claude Sonnet 4.6, max 1024 output tokens | `Materia.Infrastructure/Purchasing/ClaudeInvoiceOcrService.cs:28-76` |

- **Keys:** each service reads `IConfiguration` itself. Groq and DeepSeek reject a blank key. Claude rejects only a null one, and `Materia.WebApi/appsettings.json` ships `""`, so a missing Claude key is still sent to the provider.
- **Usage data is discarded.** Groq is asked for `json`, which returns only text. The DeepSeek and Claude `usage` objects are ignored.
- **Calls per action:** `transcribe` calls Groq then DeepSeek. `match` calls DeepSeek only (`Materia.WebApi/Controllers/Sales/VoiceOrderController.cs:40-104`).
- **Errors:** the voice controller maps `InvalidOperationException` to 503. `scan-invoice` has no error mapping (`Controllers/Purchasing/PurchaseOrdersController.cs:59-73`), so any failure there is a 500.
- **Who can call:** voice needs Admin or Cashier. Scan needs Admin or Gudang.
- **Tenant filter:** global query filters do nothing when no store is in scope (`Materia.Infrastructure/Persistence/AppDbContext.cs:270-292`).
- **Error field names differ by client:** the web voice client reads `error`; the web purchase client reads `message`, then `errors`; Android accepts all three.
- **Production keys:** `deploy/docker-compose.prod.yml:54-73` passes no Groq, DeepSeek or Anthropic key to `webapi`.

## Goals

1. Record every provider call against a store, with its quantity and estimated cost.
2. Let SuperAdmin see all stores' usage and set quotas; let a store Admin see only their own remaining quota.
3. Stop AI features when the quota is used up, without affecting typing, scanning or checkout.
4. Obtain provider keys in one place.

## Out of scope

- Per-store (bring-your-own) keys.
- Charging stores, invoices, top-ups, or carrying quota over between months.
- Changing models, disabling DeepSeek thinking, or changing the Whisper prompt.
- The Renovin endpoints, Voyage and semantic search.
- Quota warning emails or notifications.
- Rate limiting per minute.
- The problems listed under "Found but not fixed here".

## Proposed change

### Domain

- `Store.SetAiQuota(long? monthlyQuotaTokens, string setBy)` raises `StoreAiQuotaSet(StoreId, long? MonthlyQuotaTokens, string SetBy, DateTime OccurredAt)`. A negative value throws `DomainException`; an unchanged value raises nothing.
- **Why an event:** the quota is state of the `Store` aggregate, and CLAUDE.md requires aggregate changes to go through domain events. It also records who changed it.

### Application

- `AiSettings`: a plain record holding the default quota, token rate, price multiplier, USD-to-IDR rate and model prices. It is bound in Infrastructure and registered as a singleton, so Application needs no new package.
- `AiCostCalculator`: pure function from quantities and prices to USD and IDR.
- `AiTokenConverter`: pure function from the month's total `PriceIdr` to Token Materia, rounded up once on the total.
- `AiQuotaPeriod`: turns a UTC time into the UTC start and end of the calendar month in WIB (fixed UTC+7; Indonesia has no daylight saving).
- `AiQuotaGuard.EnsureAvailableAsync(feature, ct)`: throws `AiQuotaExceededException` when this month's used tokens are at or above the store's effective quota. The exception must not derive from `InvalidOperationException`, or the voice controller would return 503.
- `SetStoreAiQuotaCommand` with handler and FluentValidation validator, plus two usage queries.
- Ports: `IAiUsageRecorder`, `IAiUsageQueryRepository`.

### Infrastructure

- **`IAiCredentialProvider.GetApiKey(provider)`**
  - The only place that reads the keys. The existing configuration names stay, so current setups keep working.
  - Throws `InvalidOperationException` for a blank key (all three providers) and when no store is in scope, both before any paid call.
  - A per-store key could be added here later.
- **`AiUsageRecorder`**
  - Inserts one row using its own DI scope and `DbContext`.
  - Uses its own 5-second timeout, not the request's cancellation token, so a cashier closing the page does not lose a billed call.
  - Never throws. On failure it logs an error with every field.
- **Each AI service** records usage as soon as the provider responds, before parsing the content. A reply we cannot parse is therefore still counted.
  - **Once sent, a call is finished even if the user cancels or closes the page**, because the provider bills it anyway. It is limited by a server-side timeout of 100 seconds (for Claude, including the SDK's retries) instead of the request's cancellation token. After the usage is recorded the request stops, so a cancelled transcription does not go on to pay for parsing. A request cancelled before sending makes no call and no row.
  - **Groq:** request `verbose_json`. Take `duration`, else the last segment's `end`, else 10 seconds. Bill at least 10 seconds.
  - **DeepSeek:** read `prompt_cache_hit_tokens`, `prompt_cache_miss_tokens` and `completion_tokens`.
  - **Claude:** read `Usage.InputTokens` and `Usage.OutputTokens`.

**Why usage is a plain append-only table, not events:** a usage row is a metering fact, not aggregate state, and has no business rule to protect. Events on one aggregate would also collide on the unique `(StoreId, AggregateType, AggregateId, Version)` index (`AppDbContext.cs:53`) when cashiers use AI at the same time. `StoreLogo` is an existing table that is deliberately not event-sourced.

### Where the quota is checked

Once per user action, before the first paid call: at the start of `Transcribe` and `Match` (after input validation), and at the start of `ScanPurchaseInvoiceQueryHandler`. The DeepSeek step inside `transcribe` is not checked again, so a spoken order that starts within quota is never cut off halfway by the quota.

### Data model

New table `AiUsageRecords`, insert-only:

| Column | Type | Note |
|---|---|---|
| Id | uuid | PK |
| StoreId | uuid, not null | tenant query filter applied |
| UserId, UserName | text | snapshot |
| Feature | varchar(30) | `VoiceTranscription`, `VoiceParsing`, `InvoiceScan` |
| Provider, Model | varchar | model as requested |
| Outcome | varchar(20) | `Succeeded`, `Failed`, `Unknown` |
| InputTokens, CachedInputTokens, OutputTokens | int, null | |
| AudioSeconds | numeric(10,2), null | |
| CostUsd | numeric(18,8) | fixed at time of call |
| CostIdr | numeric(18,4) | true cost, fixed at time of call |
| PriceIdr | numeric(18,4) | selling price = CostIdr x multiplier, fixed at time of call |
| OccurredAt | timestamptz | UTC |

- Index: `(StoreId, OccurredAt)`.
- `StoreReadModels` gains `AiMonthlyQuotaTokens bigint null`.
- Never store audio, transcripts, images, provider replies or keys.

### Prices

Stored in `appsettings.json` under `Ai`; they are not secret, and environment variables can override them. A price change affects only later calls, because each row keeps its own cost.

| Model | Price (USD) | Source |
|---|---|---|
| whisper-large-v3-turbo | 0.04 per audio hour, 10 s minimum | Groq docs, 2026-12-30 |
| deepseek-v4-flash | input 0.30, cached input 0.006, output 1.20 per 1M tokens | DeepSeek docs, 2026-12-30 (peak rates) |
| claude-sonnet-4-6 | input 3, output 15 per 1M tokens | Anthropic docs, 2026-12-30 |

- **DeepSeek uses the peak rate all the time.** Peak is 08:00-11:00 and 13:00-17:00 WIB on weekdays, which is most of a shop's day. Costs outside those hours are overstated by up to 2x, in exchange for no time-of-day or Chinese-holiday logic.
- A missing model price records cost 0 and logs an error. An exchange rate of zero or below records 0 in rupiah but keeps the USD cost, and logs an error. Neither may stop the app from starting.
- **Selling price:** `PriceIdr = CostIdr x Ai:PriceMultiplier`. The margin is never folded into the exchange rate, so cost and profit stay separate. A missing or invalid multiplier counts as 1 and logs a warning.
- **The multiplier's value is not kept in the repository**, because the repository is public and it reveals the margin. It is set on the server as `Ai__PriceMultiplier`.

### Token Materia

The quota unit shown to stores. It is Materia's own unit, not the provider's token count.

- `tokens used = PriceIdr x Ai:TokensPerRupiah`, summed over the month. It therefore covers audio, which has no provider tokens, and weighs each model by what it is worth.
- It is calculated from `PriceIdr`, so Ticket 1 needs no extra column.
- **The rate's value is not kept in the repository**, like the multiplier. It is set on the server as `Ai__TokensPerRupiah`.
- **Do not change the rate once quotas are in use:** it would re-value past usage and every quota already set. Change prices through the multiplier instead.
- A missing or invalid rate means usage cannot be measured in tokens: the quota is not enforced, the store sees "Kuota belum tersedia", and an error is logged.
- `Failed` and `Unknown` calls have a price of 0, so they use no tokens.

### API

| Endpoint | Role | Behaviour |
|---|---|---|
| `GET /api/platform/ai-usage?month=2026-12` | SuperAdmin | One row per store: quota and used tokens, whether the quota is the default, cost in USD and IDR, selling price, call count per feature, failed and unknown counts |
| `PUT /api/platform/stores/{id}/ai-quota` body `{ "monthlyQuotaTokens": 5000000 }` | SuperAdmin | 204. `null` returns the store to the default. Negative or unknown store: 400 `{ errors: [...] }` |
| `GET /api/store/ai-quota` | Admin | Own store, current month: `{ quotaTokens, remainingTokens, resetsAt }` and nothing else |

- The store response carries no cost, price, multiplier, rate or call counts, so nothing can be read from the browser's network tab. Remaining tokens never go below 0.
- An invalid `month` returns 400; a missing one means the current WIB month.
- The platform query uses `IgnoreQueryFilters()`. The store query filters explicitly on `ICurrentStore.StoreId`. Neither relies on the global filter, which shows everything when no store is in scope.

**Quota used up: HTTP 429**, produced by one small middleware registered beside the `DomainException` one (`Materia.WebApi/Program.cs:49-57`):

```json
{ "code": "ai_quota_exceeded", "message": "...", "error": "..." }
```

`message` and `error` carry the same text, so both web clients and the Android app show it without changes. The provider-outage 503 stays as it is.

- **Voice:** "Kuota AI toko untuk bulan ini sudah habis. Gunakan pindai barcode atau ketik manual."
- **Invoice:** "Kuota AI toko untuk bulan ini sudah habis. Buat order pembelian secara manual atau hubungi pengelola Materia."

### Web UI

- New SuperAdmin page `/platform/ai-usage`, "Pemakaian AI", with a month picker, a table of stores and inline quota editing in tokens, showing the rupiah equivalent beside it. Add a link to the Platform section of `NavMenu.razor`.
- New "Kuota AI" card on `Components/Pages/Store/Settings.razor` for the store Admin: "Sisa kuota AI bulan ini: 3.250.000 dari 5.000.000 Token Materia", with the note "Token Materia adalah satuan kuota AI di Materia, bukan jumlah token dari penyedia AI."
- On the SuperAdmin page, label costs "Perkiraan biaya", because they are estimates.
- No change to `Pos.razor` or `ImportPembelian.razor`; both already show the server's message.

## Edge cases

| Case | Behaviour |
|---|---|
| Several calls at once near the limit | All may pass. Overshoot is limited to the calls already in flight, and is accepted; no locking |
| Quota is 0 | AI is off for that store |
| Quota lowered below current use | Blocked from the next call |
| Provider returns an error status | Row with `Failed`, cost 0 (assumes providers do not bill errors) |
| Timeout or dropped connection | Row with `Unknown`, cost 0. It may have been billed, so the page shows the count |
| User cancels while the provider is working | The call finishes on the server and is recorded with its real cost; later paid steps are not started |
| Success but token usage missing | Row with `Unknown`, cost 0, warning logged |
| Cashier retries | Each provider call is its own row. Retries inside the Anthropic SDK appear as one row |
| Key missing or no store in scope | No provider call, no row |
| Saving the usage row fails | The user still gets the AI result; the error is logged |

## Acceptance criteria

**Ticket 1: record usage**

- [ ] A successful `transcribe` creates two rows (`VoiceTranscription`, `VoiceParsing`) with the caller's StoreId; `match` creates one; `scan-invoice` creates one.
- [ ] If Groq returns an empty transcript, only the `VoiceTranscription` row is created.
- [ ] A 4-second recording is costed as 10 seconds; a 25-second one as 25 seconds.
- [ ] A DeepSeek reply with 100 cached, 300 uncached and 500 output tokens costs USD 0.0006906 at the prices above.
- [ ] A successful reply whose content is not valid JSON still creates a row with its full cost.
- [ ] A provider 500 creates a `Failed` row with cost 0, and the voice endpoint still returns 503.
- [ ] If the recorder's database write throws, the endpoint still returns 200 with the AI result, and an error is logged.
- [ ] Cancelling while a provider is working still creates a row with the full cost; cancelling during transcription makes no DeepSeek call.
- [ ] Changing a configured price does not change existing rows.
- [ ] A blank key for any provider causes no HTTP call to it.
- [ ] No class except the credential provider reads `Groq:ApiKey`, `DeepSeek:ApiKey` or `Anthropic:ApiKey`.

**Ticket 2: usage pages and quota setting**

- [ ] Setting a quota stores a `StoreAiQuotaSet` event with the user's name and updates the read model; reloading the store from its events gives the same quota.
- [ ] A negative quota returns 400; Admin and Cashier get 403 on both platform endpoints.
- [ ] Store A's Admin never sees Store B's usage; a store user with no store in scope gets an error, not every store's data.
- [ ] SuperAdmin sees every store, including those with no usage.
- [ ] The store response contains exactly `quotaTokens`, `remainingTokens` and `resetsAt`; no other field is present.
- [ ] Remaining tokens are quota minus used tokens, and 0 when use exceeds the quota.
- [ ] Fractions are rounded up once on the month's total, not per call.
- [ ] A missing token rate shows "Kuota belum tersedia" and logs an error; it does not fail the page.
- [ ] A call at 2026-12-31 16:59:59 UTC counts in December; one at 17:00:00 UTC counts in January.

**Ticket 3: enforce the quota**

- [ ] With use at or above quota, `transcribe`, `match` and `scan-invoice` return 429 with `code` = `ai_quota_exceeded`, and no provider is called.
- [ ] With use just below quota, `transcribe` completes both provider calls.
- [ ] A store with no quota set uses the configured default; a store with quota 0 is always blocked.
- [ ] With no token rate configured, AI still works and an error is logged.
- [ ] Store A reaching its quota does not affect Store B.
- [ ] With the quota used up, product search, `aliases` and `sales/finalize` still work.
- [ ] The web PoS, the invoice page and the Android app show the Indonesian message above.

## Technical impact

- **Migration:** one, `AddAiUsage`: a new table and a nullable column, both additive. It is applied automatically at API startup (`DatabaseInitializer.cs`). The model snapshot is maintained by hand (`DependencyInjection.cs:28-31`), so check that the generated migration contains only these two changes.
- **API contract:** three new endpoints and a new 429 on three existing ones. Nothing breaks.
- **Event registry:** add `StoreAiQuotaSet` to `EventTypeRegistry.cs`.
- **Configuration:** `Ai:DefaultMonthlyQuotaTokens`, `Ai:UsdToIdr`, `Ai:PriceMultiplier` and `Ai:TokensPerRupiah` (both server only), `Ai:Prices`. Add `Groq__ApiKey`, `DeepSeek__ApiKey` and `Anthropic__ApiKey` to the compose file, with values in the VPS `.env`.
- **Other services:** none.

## Test plan (tests first)

- **Domain:** `Store.SetAiQuota` and rebuilding from events; serialising and reading back the new event.
- **Application:** cost calculator, WIB month boundaries, guard (below, equal, above, default, zero), validator, handlers with fakes.
- **Infrastructure:** each service with a fake `HttpMessageHandler`, covering success, missing usage, error status and timeout. The Anthropic SDK accepts a custom `HttpClient`, so the Claude service needs a small constructor change to be testable.
- **API:** the 429 middleware with `TestServer`, as in `Materia.Tests/Auth/AuthRateLimitingTests.cs`. Assert all three body fields.
- **Tenant isolation:** the project has no database tests. Use Testcontainers for the usage queries only.
- **Manual:**
  - One real call to each provider, compared with the provider's dashboard.
  - Confirm that Groq's `verbose_json` returns `duration`.
  - Quota used up, tried on the web PoS, the invoice page and an Android device.

## Rollout

Merging to `main` builds and pushes `:latest` images, and Watchtower updates the production containers, so each merge is a release.

1. Confirm whether voice and scan work in production today, then add the keys on the VPS. The pipeline updates images only, so the compose file must be updated there by hand.
2. Release Ticket 1 and collect 2-4 weeks of real usage.
3. Release Ticket 2, then set the default and any special quotas from that data.
4. Release Ticket 3.

## Risks and rollback

| Risk | Detection | Response |
|---|---|---|
| Quota too low, AI stops in busy hours | 429 count, store complaints | Raise the store's quota on the page, or `Ai__DefaultMonthlyQuotaTokens` for everyone |
| Estimates drift from the real bill | Compare monthly with provider invoices | Update prices or the exchange rate |
| Rows silently not saved, so the quota never triggers | Recorder error logs | Fix the cause; calls keep working meanwhile |
| A long PDF costs far more than a photo (no page limit today) | Highest-cost rows | Separate ticket for a page limit |
| **Rolling back past Ticket 2:** older code throws on an unknown event type (`EventTypeRegistry.cs:114-117`), so renaming, activating or editing any store with a quota would fail | 500 on store actions | Fix forward, or roll back only to a version that knows the event |

Tickets 1 and 3 can be rolled back by redeploying the earlier image; the added table and column do no harm.

## Tickets

| Order | Ticket | Issue |
|---|---|---|
| 1 | Central key access and usage recording | [ZuhriDeveloper/Materia#32](https://github.com/ZuhriDeveloper/Materia/issues/32) |
| 2 | Quota setting, usage endpoints and pages | [ZuhriDeveloper/Materia#33](https://github.com/ZuhriDeveloper/Materia/issues/33) |
| 3 | Quota enforcement and messages | [ZuhriDeveloper/Materia#34](https://github.com/ZuhriDeveloper/Materia/issues/34) |

## Decisions

Approved on 2026-12-30.

| # | Topic | Decision | Why |
|---|---|---|---|
| D1 | Quota unit | Token Materia, converted from the selling price at a fixed rate | One number for every feature. Raw provider tokens would not cover audio and would treat a cheap model and a costly one as equal |
| D2 | Default quota | 5.000.000 Token Materia per month, provisional, for new and existing stores | Revisit with real data from Ticket 1 |
| D3 | Special values | "Not set" uses the platform default; 0 turns AI off; there is no "unlimited" | Every store always has a limit |
| D4 | What a store Admin sees | Remaining quota in Token Materia only | Cost, selling price, multiplier and conversion rate are visible to SuperAdmin only |
| D5 | Month boundary | The 1st at 00:00 WIB for every store | WITA and WIT stores reset at 01:00 and 02:00 local time |
| D6 | Exchange rate | 18500, fixed in configuration, reviewed monthly by the owner | JISDOR was Rp18.487 on 2026-12-29. No dependency on a rate service |
| D7 | Overshoot | A small overshoot from concurrent calls is accepted | Preventing it would need reservations or locking |
| D8 | Quota used up | HTTP 429 with `code` = `ai_quota_exceeded` | 402 suggests the store must pay; 403 suggests a permission problem |
| D9 | Selling price | Record a selling price on every call, as a configurable multiple of the true cost (`Ai:PriceMultiplier`, value kept on the server only) | The owner intends to resell AI usage and needs to see cost and profit separately |

## Still needed from the owner

- **Values to set on the server** before release: `Ai__PriceMultiplier` (Ticket 1) and `Ai__TokensPerRupiah` (Ticket 2).
- **Billing stores** is not covered by any ticket yet.

## Found but not fixed here

Each deserves its own ticket.

1. **A network failure or timeout to Groq or DeepSeek probably returns 500, not 503.** The voice controller catches only `InvalidOperationException`. The web client then tries to read JSON from the 500 response, and nothing in `VoiceOrderApiClient` or `Pos.razor` appears to catch that failure, which could break the cashier's page mid-sale. Found by reading the code, not reproduced. Fix before Ticket 3.
2. **Invoice scan failures return a plain 500** with no useful message.
3. **Claude Sonnet 4.6 is a legacy model.** Anthropic lists retirement as "not sooner than February 17, 2027".
4. **Production reports probably use UTC days.** The web UI converts dates using the server's time zone, and neither the compose file nor the Dockerfiles set one, so a "day" would start at 07:00 WIB.

## Not checked

- **Production:** `.env` files and the Production/Staging appsettings were not read, so AI keys may be set some other way on the VPS.
- **Groq `duration`:** not documented for `verbose_json`; hence the fallbacks and the manual check.
- **Billing of failed or timed-out calls:** assumed, not confirmed with any provider.
- **Real usage volumes:** all cost-per-action figures are estimates.
