# Upstream Sync Plan: `kngako/btcpayserver` ← `btcpayserver/btcpayserver`

_Prepared 2026-12-01. Upstream tip at the time: `d4a317749` ("Harden permission and statistics processing (#7882)"), which is `v2.4.7-130`._

---

## 0. What the investigation found

| Item | Finding |
|---|---|
| Remotes | Only `origin` (the fork) existed. An `upstream` remote → `https://github.com/btcpayserver/btcpayserver.git` was added and fetched. |
| `master` vs `upstream/master` | **0 ahead / 488 behind.** `master` (`fbf761f36`, v2.4.2) is an ancestor of upstream, so it can be **fast-forwarded** with no merge and no conflicts. |
| Where the custom work is | On `origin/fork`: 19 commits ahead, but most are merges or reverts, and the top-up commits were already squash-merged upstream. **The net change is just 2 files, +32/−6 lines** (see §0.1). |
| Dry-run merge of `origin/fork` into `upstream/master` | `git merge-tree` reports **no textual conflicts**. It still needs a **semantic** review, because upstream rewrote the code around the fork's change (see §0.2). |
| Size of the upstream delta | 917 files changed, +28,391 / −23,335 lines across 5 releases (v2.4.3 → v2.4.7) plus 130 unreleased commits. |
| Other fork branches | `lightning-topup-invoice` and `descriptionHash` are already merged into `fork`. `latest`, `feature/atomicswap`, `refactor/safe` and `Kukks-patch-1` are upstream leftovers from 2018–2019 with no fork value. |

### 0.1 The fork's net delta (`git diff master...origin/fork`)

1. **`BTCPayServer/Controllers/UIInvoiceController.UI.cs`**: for *unset top-up* invoices, LNURL is no longer hidden when BOLT11 is also available (`!invoice.IsUnsetTopUp() && …`).
2. **`BTCPayServer/Payments/Lightning/LightningLikePaymentHandler.cs`**: a new `produceParams(...)` helper:
   - if `Metadata.ItemCode == "descriptionHash"` and `ItemDesc` is set, it creates the BOLT11 with `DescriptionHashOnly = true` and `ItemDesc` as the description (this is a hack);
   - else if `ItemDesc` is set, it uses `ItemDesc` verbatim as the BOLT11 description, **bypassing the store's `LightningDescriptionTemplate`**;
   - else it uses the store template description.

### 0.2 Upstream changes that touch or affect the fork's behaviour

| Upstream commit | Impact on the fork |
|---|---|
| `cc4adca4e`, `e0bfaa54f`: description is now rendered with `TextTemplate` instead of `string.Replace` | `produceParams` still gets the rendered `description`. It still works, but should be re-checked against the new rendering. |
| `a4f9e3a82` (#7514): new store setting `AllowZeroAmountInvoices`. Non-top-up zero-price invoices now return **HTTP 400** unless it is enabled | Any integration (e.g. Machankura) that creates `price: 0` invoices that are **not** `type: TopUp` will break until this is enabled per store. |
| `produceParams` vs. upstream's `isTopUpInvoice ? LightMoney.Zero : …` | After the merge, the fork's helper **replaces** upstream's explicit top-up branch and always uses `new LightMoney(due)`. Because `due == 0` for top-ups this behaves the same today, but the intent is lost. Restore `isTopUpInvoice` explicitly. |
| `5bf538d44`: invoice `notificationURL` deprecated; `9433c21d6`: legacy invoice email notifications removed | Check whether any integration relies on the BitPay-style `notificationURL` or `notificationEmail`. Move it to webhooks. |
| `94054eef1`, `0c3fec0c9`: public invoice and receipt info is hidden after 1 month (configurable per store) | Old receipt links that customers keep will stop showing details unless the store setting is changed. |
| `89babd71b` (#7848): **TwentyTwenty.Storage removed. Only local file storage remains.** S3, Azure Blob and GCS providers are gone | **Blocker if production uses cloud file storage.** Check before deploying (see Phase 1). |
| `57234d0e5`, `051a35b4b` (#7852): **migrations consolidated through v2.0**. 51 old migration files deleted | The production database must already be fully migrated to ≥ 2.0 before it starts the new build. On 2.4.2 it is, but confirm. |
| 9 new EF migrations (StoreInvitations, hardenapikey, UserAccessRestrictions, TranslationOverrides, InvoiceStoreCreatedIndex, …) | They run automatically at startup. `InvoiceStoreCreatedIndex` may take a while on a large `Invoices` table. |
| `a8af19749`: legacy Lightning connection-string parser removed; `8e96a6565`, `2d1419ee4`, `1a5cb2d44`: stricter Lightning connection validation. Connection strings with a path are treated as unsafe | Re-validate the store's Lightning connection string. An external or custom LN node may need to be re-approved. |
| `36d4d8b20`, `0ea1d8de1`, `1eee51a34`, `20ae3337c`: new permissions (invoice state changes, access-token management) and API-key hardening | Greenfield API keys used by integrations may need new scopes. Legacy tokens behave differently. |
| `fee391e4c` (Boltcard setup flow removed), `02101d551` (SSH settings removed), `1ab0a2069` (checkout language option removed) | Removed features. Check that none of them is used. |
| Dependencies: `BTCPayServer.Lightning.Common` 1.7.1→1.8.1, NBitcoin 10.0.8→10.0.23, NBXplorer.Client 5.0.8→5.0.12, EF Core 10.0.10→10.0.15, HtmlSanitizer 9→11 | Requires NBXplorer ≥ the version the new client expects. Plugins built against older packages may break. |

---

## Phase 1: Preparation and risk checks (no code changes)

**Goal:** find any blocker before touching branches or production.

1. **Freeze and back up**
   - Tag the current state: `git tag pre-sync/master-v2.4.2 master` and `git tag pre-sync/fork origin/fork`, then push the tags to `origin`.
   - Take a **full PostgreSQL dump** of production and of NBXplorer's database, and snapshot the BTCPay data directory (`/datadir`, including uploaded files and plugins).
2. **Check the production configuration** (as an admin, in the server settings or the DB):
   - **File storage provider:** `SELECT "Value" FROM "Settings" WHERE "Id" LIKE '%StorageSettings%';`. If the provider is S3, Azure or GCS, plan a file migration to local storage (Phase 4, step 3) **before** going past `89babd71b`.
   - **Migrations:** `SELECT max("MigrationId") FROM "__EFMigrationsHistory";` should be on or after the latest 2.4.2 migration (`20260112034124_disable_orphan_stores`).
   - **Lightning connection string:** note its type (LND, CLN, LNbits, custom path, onion). Strings with a path will be flagged as unsafe.
   - **Plugins installed:** list them with their versions, and check each plugin's compatibility with ≥ 2.4.7 (`.circleci/check-btcpay-plugin-compat.sh` helps).
3. **Inventory the integrations** that call this BTCPay instance (e.g. Machankura services), and for each one record:
   - Does it create `price: 0` invoices that are not `type: TopUp`? (→ `AllowZeroAmountInvoices`)
   - Does it rely on `notificationURL` or `notificationEmail`? (→ migrate to webhooks)
   - Does it use `metadata.itemCode = "descriptionHash"` or a custom `itemDesc` for BOLT11 descriptions? (→ fork feature, must be kept)
   - Which Greenfield API-key permissions does it use?
4. **Choose the target ref.** Recommendation: **go to `v2.4.7` first (358 commits, released)**, then to the next upstream release tag that contains the remaining 130 commits (migration consolidation, storage removal, translation overrides). Go to `upstream/master` only if a fix there is needed now.

**Exit criteria:** backups verified to restore; storage provider known; integration checklist filled in; target ref agreed.

---

## Phase 2: Sync `master` (pure mirror, zero conflicts)

**Goal:** make `master` an exact mirror of upstream so it never needs real merges again.

```bash
git fetch upstream --tags
git switch master
git merge --ff-only v2.4.7        # or upstream/master
git push origin master --tags
```

- If the GitHub UI is preferred, "Sync fork" on `kngako/btcpayserver` does the same for `upstream/master`.
- **Rule from now on:** no fork-specific commits on `master`. All custom work lives on `fork` (or feature branches cut from it).

**Exit criteria:** `git rev-list --left-right --count master...v2.4.7` prints `0 0`.

---

## Phase 3: Rebuild the `fork` branch on the new base

**Goal:** a clean, reviewable fork branch carrying **only** the fork's intent, without 19 commits of merges and reverts.

Merging `master` into `fork` again would work (no textual conflicts), but it keeps the hacky history and hides the semantic problems listed in §0.2. Instead:

1. **Create a new branch from the target:**
   ```bash
   git switch -c fork-2.4.7 v2.4.7
   ```
2. **Re-apply the delta as 2–3 focused commits** (use `git diff master...pre-sync/fork` as the reference, not cherry-picks):
   - **Commit A: keep LNURL for unset top-up invoices.** Port the `!invoice.IsUnsetTopUp()` guard in `UIInvoiceController.UI.cs` (now around line 836). Port the matching `CheckoutUITests` assertions from `0560709ac` if they are not already upstream.
   - **Commit B: per-invoice BOLT11 description and description-hash.** Re-implement `produceParams` in `LightningLikePaymentHandler.cs` so that:
     - it **keeps** upstream's `isTopUpInvoice ? LightMoney.Zero : new LightMoney(due, …)` amount logic (pass the amount in instead of recomputing it);
     - it uses the `TextTemplate`-rendered `description` as the fallback;
     - it renames the method to PascalCase (`CreateInvoiceParams…`) and removes the "Hacky" comment once the behaviour is intentional.
   - **Commit C (optional, recommended): tests.** Add unit or integration tests for: `ItemCode=descriptionHash` → `DescriptionHashOnly=true`; custom `ItemDesc` → used as the description; top-up → amountless BOLT11 with LNURL still shown.
3. **Consider replacing the `ItemCode == "descriptionHash"` hack** with a dedicated invoice metadata flag (e.g. `metadata.lightningDescriptionHashOnly: true`). Keep the old `ItemCode` path for backward compatibility until the integrations have moved over.
4. **Build and test locally:**
   ```bash
   dotnet build btcpayserver.sln -c Release
   cd BTCPayServer.Tests && docker compose up -d dev   # regtest stack
   dotnet test --filter "Category!=ExternalIntegration&FullyQualifiedName~Lightning"
   dotnet test --filter "FullyQualifiedName~CheckoutUITests|FullyQualifiedName~InvoiceTests"
   ```
5. Push `fork-2.4.7` and open a PR **within the fork** (`fork-2.4.7` → a renamed `fork`, or force-update `fork` after review, since `pre-sync/fork` preserves the old history).

**Exit criteria:** `git diff v2.4.7...fork-2.4.7 --stat` shows only the intended files; tests are green; reviewed.

---

## Phase 4: Staging deployment and data migration

**Goal:** prove the upgrade on a copy of production before going live.

1. **Stand up staging** from the Phase 1 production DB dump plus a datadir copy, running the `fork-2.4.7` image (keep NBXplorer at the version upstream's docker-compose pins for 2.4.7).
2. **Watch the startup migrations**: the 9 new EF migrations, the plugin-DB migrations (`88e637c26`) and `BackfillLanguagePackCodes`. Time `InvoiceStoreCreatedIndex` to plan the maintenance window.
3. **File storage** (only if Phase 1 found cloud storage, and only before moving past v2.4.7): download every stored file to the local storage directory, switch the provider to FileSystem **while still on v2.4.7**, and confirm that logos and app images still resolve.
4. **Functional checks on staging:**
   - Create an invoice → pay the BOLT11 on regtest or signet → it settles.
   - Top-up invoice → amountless BOLT11 **and** LNURL both shown → pay any amount → it settles at the paid amount.
   - `itemCode=descriptionHash` invoice → BOLT11 carries the `h` tag (description hash), not `d`.
   - Custom `itemDesc` → used as the BOLT11 description.
   - Zero-price non-top-up invoice → expect a 400 unless `AllowZeroAmountInvoices` is on. Decide the setting per store.
   - Webhooks fire. Integrations still using `notificationURL` are flagged.
   - Greenfield API keys used by the integrations still have the scopes they need.
   - Lightning connection: re-test and re-approve if it is flagged as unsafe.
   - Plugins load (check *Server Settings → Plugins* and the logs).
5. **Run the integrations against staging** (point Machankura's staging config at it) for an end-to-end smoke test.

**Exit criteria:** every check passes; the maintenance window is known; the rollback was rehearsed once (restore the dump and start the 2.4.2 image).

---

## Phase 5: Production rollout

1. Announce the maintenance window. Stop invoice creation from integrations if possible.
2. Take a final DB dump and datadir snapshot.
3. Deploy the `fork-2.4.7` image. Watch the logs until migrations finish and the server reports ready.
4. Re-run the Phase 4 smoke tests against production with small real-value payments.
5. Apply the store setting changes decided in Phase 4 (`AllowZeroAmountInvoices`, receipt-link expiry, Lightning endpoint approval).
6. **Rollback rule:** if any critical flow fails and can't be fixed within the window, restore the DB dump and redeploy the 2.4.2 image. The new migrations cannot be reversed in place, so roll back from the dump, not with an EF down-migration.

---

## Phase 6: Second hop to the latest upstream (consolidated migrations, storage removal)

Repeat Phases 2–5 for the next upstream **release tag** after v2.4.7, or `upstream/master` if needed now:

- `master`: `git merge --ff-only <next-tag>`.
- `fork`: rebase the 2–3 clean commits from Phase 3 (`git rebase --onto <next-tag> v2.4.7 fork-2.4.7`) into `fork-<next>`. Few or no conflicts are expected, because the commits are small and isolated.
- Pay particular attention to the **consolidated migrations** (the DB must already be on ≥ 2.0, which it will be after Phase 5) and the **local-only file storage**.

---

## Phase 7: Housekeeping and keeping in sync

1. **Delete stale branches** on `origin` once confirmed unused: `latest`, `feature/atomicswap`, `refactor/safe`, `Kukks-patch-1`; also `lightning-topup-invoice` and `descriptionHash` (their content is already in `fork`). Delete the old `v1.0.3.*` tags if they are not used (they point to 2019 commits).
2. **Upstream what you can.** The LNURL-for-top-up guard and a proper per-invoice `DescriptionHashOnly` option are good candidates for upstream PRs. Each accepted PR shrinks the fork delta toward zero.
3. **Keep the cadence:** fast-forward `master` and rebase `fork` onto each upstream release tag within about a week of it shipping. With a 2–3 commit delta, each sync takes minutes instead of a 488-commit catch-up.
4. Optionally add a scheduled GitHub Action that opens an issue when `master` falls behind `upstream/master`.

---

## Quick reference

```bash
# divergence check
git fetch upstream --tags && git rev-list --left-right --count master...upstream/master
# fork's real delta
git diff master...origin/fork --stat
# dry-run merge with conflict detection
git merge-tree --write-tree --name-only origin/fork upstream/master
# upstream changes in the fork's files
git log --oneline master..upstream/master -- BTCPayServer/Controllers/UIInvoiceController.UI.cs BTCPayServer/Payments/Lightning/LightningLikePaymentHandler.cs
```

---

## Progress log

### 2026-12-01

| Phase | Status | Notes |
|---|---|---|
| 1. Preparation | ⚠️ Partly done | Local tags `pre-sync/master-v2.4.2` and `pre-sync/fork` created. **Not pushed.** Production checks (DB dump, storage provider, migration state, LN connection, plugins, integration inventory) still need someone with production access. |
| 2. Sync `master` | ⚠️ Done locally | `master` fast-forwarded to `v2.4.7` (`2868deedd`). `git push origin master` was **refused (HTTP 403)**: the local git credentials belong to a different GitHub account than `kngako`. |
| 3. Rebuild `fork` | ✅ Built and fast tests pass, ⏳ UI test pending | New branch `fork-2.4.7` (from `v2.4.7`) carries the fork's delta as clean commits: (A) keep LNURL for unset top-up invoices, with `CheckoutUITests` updated to expect 3 payment methods; (B) `LightningLikePaymentHandler.BuildLightningInvoiceRequest` handles `itemDesc` and the `itemCode=descriptionHash` hash, keeping upstream's amountless top-up BOLT11. See the 2026-12-01 (later) entry for build and test results. |
| 4. Staging | ⏳ Pending | Needs infrastructure access. |
| 5. Production | ⏳ Pending | Needs infrastructure access. |
| 6. Next hop | ✅ Dry run passed | Local branch `fork-next` = the same commits rebased onto `upstream/master` (`d4a317749`) with **no conflicts**. Hold it until upstream tags the next release and Phase 5 is done. |
| 7. Housekeeping | ⏳ Pending | Deleting stale remote branches and tags needs push access and explicit sign-off. |

### 2026-12-01 (later): build and test on .NET SDK 10.0.404

- `dotnet build btcpayserver.sln` on `fork-2.4.7`: **succeeded**, 0 errors, no warnings in the changed files.
- `LightningInvoiceDescriptionTests`: **5/5 passed**.
- All `Fast=Fast` tests: **298/299 passed**. The one failure, `POSTests.CanParseOldYmlCorrectly`, is an upstream locale problem: it fails under the `en_ZA` region (comma decimal separator) and passes with `LC_ALL=en_US.UTF-8`. None of the fork commits touch POS code.
- `CheckoutUITests.CanConfigureCheckout` (Playwright): **not run yet**, because the Docker test stack is not running.
