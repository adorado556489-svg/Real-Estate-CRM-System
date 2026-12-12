# Customer Loyalty Recalculation Queue — Admin Operational Recovery Runbook

## Overview
All customer loyalty updates (payments, voids/refunds, offer/opportunity changes, lead conversions/archives, and tier threshold edits) enqueue an idempotent, tenant-scoped `LoyaltyRecalculationRequest` row inside the business database transaction (`LoyaltyRecalculationRequests` table inside each tenant database).

Immediate post-commit evaluation attempts to claim and execute the request right after the transaction commits. If an error, transient lock exhaustion, client disconnect, or process crash occurs after business commit, the durable outbox row remains recoverable without losing work.

---

## 1. Queue States & Lease Semantics

| Status | Meaning | Eligible for Retry? |
| --- | --- | --- |
| `Pending` | Newly queued or updated trigger waiting to run. | Yes (immediately). |
| `Processing` (active lease: `IsLeaseExpired == false`) | Currently being processed by a worker holding `ClaimToken` until `LockedUntilUtc` (2 min for Customer/Lead, 5 min for TenantAll; renewed at batch boundaries and roughly every 1 min inside contended batches). At most one `TenantAll` row may be `Processing` at a time (`UX_LoyaltyRecalculationRequests_SingleProcessingTenantAll`). | **No** — wait until completion or lease expiration. |
| `Processing` (expired lease: `IsLeaseExpired == true`) | Prior worker crashed or timed out past `LockedUntilUtc`. Safe to reclaim with a new `ClaimToken`. | **Yes** — automatically reclaimed by `/retry`. |
| `Failed` | Last evaluation attempt threw an exception (`LastError` captures sanitized summary, `AttemptCount` incremented). | Yes. |
| `Superseded` | A `Processing` attempt failed while a newer `Pending`/`Failed` row with the same `DedupKey` already existed (`CompletedAt == NULL`, original `Notes` and `LastError` preserved). Never counted as a successful completion. | No (the newer open row supersedes it). |
| `Completed` | Evaluation committed and verified with fenced `ClaimToken` (`CompletedAt` populated). | No (terminal audit record). |

---

## 2. Inspecting Open, Failed, and Expired Requests (Admin Only)

1. Check summary health:
   - `GET /companies/{companyId}/databases/{companyDatabaseId}/loyalty/summary`
   - Look at `pendingRecalculationsCount` (sum of `Pending`, `Failed`, and expired `Processing` rows).
2. Inspect queue items:
   - `GET /companies/{companyId}/databases/{companyDatabaseId}/loyalty/recalculation-requests?page=1&pageSize=50`
   - Filter explicitly by `status=Pending`, `status=Failed`, `status=Processing`, `status=Completed`, or `status=Superseded`.
   - Response counters distinguish `pendingCount`, `processingCount`, `expiredProcessingCount`, `failedCount`, `completedCount`, `supersededCount`, and `totalOpenCount`.
   - Look for:
     - `processingCount` vs `expiredProcessingCount`: if `expiredProcessingCount > 0`, a worker crashed mid-flight and those rows are safe to retry.
     - `status == "Processing"` and `isLeaseExpired == false`: **actively leased** — wait past `lockedUntilUtc` before concluding it is stuck.
     - `lastError` on `Failed` / `Superseded` entries (never contains SQL credentials, tokens, or emails).

---

## 3. Safe Queue Recovery Procedures (Admin Only)

Agents cannot access queue inspection or retry endpoints (`403 Forbidden`). **Option A recovery rule:** `POST /loyalty/recalculation-requests/retry` is the **only** queue recovery endpoint. Note that `PUT /loyalty/tiers/{tierCode}` executes recalculation inline only when the tenant has `<= 100` customers (bounded by a 30-second post-commit timeout decoupled from HTTP client disconnects); larger tenants keep the `TenantAll` request durably `Pending` for queued processing. When two tier edits occur concurrently, the database-enforced filtered unique index serializes `TenantAll` claims so the second `TenantAll` request remains `Pending` until retried.

1. **Retry All Claimable Queue Items (`Pending`, `Failed`, and expired `Processing`):**
   - `POST /companies/{companyId}/databases/{companyDatabaseId}/loyalty/recalculation-requests/retry`
   - `TenantAll` requests execute first, renewing their lease between batches.
   - `TenantAll` completion does **not** automatically mark individual `Customer` or `Lead` requests `Completed`; each open customer/lead request runs its own idempotent evaluation in turn, eliminating timestamp-based lost-update races.
   - Actively leased `Processing` rows (`isLeaseExpired == false`) are skipped (`skippedActiveLeaseCount`) cleanly without double-execution.

2. **Retry a Specific Request ID:**
   - `POST /companies/{companyId}/databases/{companyDatabaseId}/loyalty/recalculation-requests/retry?requestId={id}`
   - Safe to invoke even if another worker already completed, superseded, or reclaimed the row (fenced by `ClaimToken`).

3. **On-Demand Manual Full Recalculation (Not Queue Recovery):**
   - `POST /companies/{companyId}/databases/{companyDatabaseId}/loyalty/recalculate`
   - Re-evaluates all Buyer customers on demand in 50-customer batches, skips unchanged profiles, and writes a `LoyaltyBulkRecalculated` audit entry.
   - **Important:** `POST /loyalty/recalculate` does **NOT** process, close, or clear `Pending`, `Failed`, or expired `Processing` rows in `LoyaltyRecalculationRequests`. Always use `POST /loyalty/recalculation-requests/retry` to drain or recover the queue.

---

## 4. Escalation When Repeated Retries Fail

If `attemptCount` continues climbing on the same `requestId`:
1. Inspect `lastError` via `GET /loyalty/recalculation-requests?status=Failed` and correlate `LoyaltyRecalculationRequestId` / `CompanyId` / `DatabaseId` in `RealEstate.api` application logs.
2. Verify tenant database connectivity, disk/tempdb health, and SQL Server permissions on `LoyaltyTierConfigs`, `CustomerLoyaltyProfiles`, `CustomerLoyaltyHistories`, and `LoyaltyRecalculationRequests`.
3. Once underlying DB or configuration health is restored, run `POST /loyalty/recalculation-requests/retry` (optionally with `?requestId={id}`), then confirm `totalOpenCount == 0`.
