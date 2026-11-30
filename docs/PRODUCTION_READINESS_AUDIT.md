# Production readiness audit and patient import plan

**Date:** 2026-11-29 · **Repository state:** `main` = `bef62d3` on GitHub, plus 8 uncommitted files (CI fixes and a demo-seed
guard hardening, listed in §2) · **Status:** pre-production audit only. Nothing was deployed, no production database exists, no real
patient record was read or imported.

> **Status update (2026-11-29, evening).** Done since the audit above:
> - CI fixes (backup drill, test isolation) and the demo-seed guard; base images refreshed — `caddy:2-alpine` (2.11.9) and
>   `postgres:18-alpine` (18.7) by digest, `gosu` removed from the backup image: **Trivy 0 critical on all four images**; the complete
>   compose smoke passes without any local workaround.
> - Images now built for **linux/amd64 and linux/arm64** (build stages on $BUILDPLATFORM; all four verified building and starting on arm64).
> - **Owner decision O44**: patients of the old daily sheet may be imported without an age; the legacy-import endpoint, the import
>   tool (`tools/Clinic.PatientImport`) and `docs/PATIENT_IMPORT.md`. The real workbook was analysed locally and rehearsed into
>   `clinic_import` (counts in the final report; all patient data stays outside the repository).
> - §11 below: the production deployment procedure.

This document adds no business rule. Items marked **OWNER DECISION** need the Owner; nothing here changes the frozen baseline.

---

## 1. Repository and CI

| Item | State |
|---|---|
| Local / remote `main` | Both `bef62d3` (0 ahead, 0 behind) |
| Last push run (`release`, run 46253902440) | **Failed.** Passed: production-like compose, security (gitleaks, NuGet/npm), frontend, CodeQL ×2. Failed: backend tests, backup drill job, web image Trivy gate (other image scans cancelled). Images and staging deploy skipped. |
| Nightly (E2E + compose) | Last scheduled runs were on the previous commit (`909fced`) and failed. The first nightly on `bef62d3` has not run yet. |

### Root causes and fixes (uncommitted)

| Failure | Root cause | Fix | Verified |
|---|---|---|---|
| Backup drill job | `test-backup.sh` required the backup manifest's latest migration to be the literal `Infra_BackupGrants`; 28 newer migrations changed it | Compare with the database's actual latest applied migration; manifest decrypted once (no `\| grep -q` under pipefail) | `test-backup.sh` PASS on a fresh PostgreSQL 18 cluster, including a real restore drill |
| Backend tests | Three tests assumed state other tests do not leave alone (run order differs on Linux): "first" in clinic-wide recent patients; a 500 balance on a top-N dashboard card; a reminder behind >10,000 leftover due notifications | Assert presence among the newest; check the card's ordering and the exact amount on the full outstanding list; move only the test's own reminders to the front of the queue | Linux/UTC replay of the CI job with a fresh PostgreSQL on localhost: **893 tests, 889 passed, 0 failed, 4 skipped** (browser E2E, not required in that job) |
| Web image Trivy gate | `brotli-libs` CVE-2026-111497 (critical, fix available) in the `caddy:2-alpine` base | Dependabot #16 (new `caddy:2-alpine` digest): 0 critical findings | Trivy 0.58.1 locally, CRITICAL + fix available |
| Backup image (not yet reported by CI, cancelled) | Same `brotli-libs` CVE plus Go `stdlib` CVE-2025-68121 (Go 1.24.6, from the `postgres:18-alpine` base) | Refresh the `postgres:18-alpine` digest (no open Dependabot PR does this; #21 is a major upgrade to 19) | Trivy locally |
| Nightly E2E (Caddy) | Caddy publishes SHA-512 checksums; `sha256sum` could not parse them | Pinned SHA-512 (fixed in `bef62d3`) | Step run on Ubuntu 24.04; E2E 4/4 locally |
| Compose smoke (migrator secret) | Compose bind-mounts file secrets as-is; 0600 files owned by the runner user were unreadable to UID 1654 | Per-container read ACLs (fixed in `bef62d3`) | **Passed on GitHub** in the release run |

`release.yml` builds **linux/amd64 only** (no `platforms:`). All pinned base images are multi-arch (incl. `linux/arm64`), so ARM
hosting needs only a build change (`platforms: linux/amd64,linux/arm64`) plus a re-check of the digest/signature steps.

---

## 2. Changes made by this audit (uncommitted)

- `deploy/backup/test-backup.sh` — latest-migration check (above).
- `tests/.../NotificationTimelineTests.cs`, `ExpensesReportsTests.cs`, `SalesRegistrationBookingTests.cs` — test isolation (above).
- `tools/Clinic.DemoSeed/DemoGuard.cs`, `DemoSeeder.cs`, `SeedEntry.cs`, `tests/.../DemoSeedTests.cs` — **every** demo-seed write now
  requires a throwaway database name (`clinic_dev*`, `clinic_demo*`, the tests' `clinic_test_<12 hex>`). Before, only the destructive
  reset checked the name; `seed`/`days`/`today`/`sheets-leads` accepted any local database in Development, so a `clinic_prod` on the
  same VM would have been seeded. Test: all four packs refuse `clinic_prod` on localhost.

---

## 3. Dependabot (20 open PRs, all routine version updates — none carries a security advisory)

| PR | Dependency | Change | Risk | Recommendation |
|---|---|---|---|---|
| #16 | `caddy:2-alpine` (web base) | digest refresh | Low | **Merge after validation — first** (clears the critical Trivy finding) |
| #19 | `dotnet/aspnet:10.0-noble-chiseled` | digest refresh | Low | Merge after validation |
| — | `postgres:18-alpine` (backup base) | digest refresh | Low | **Fix first** (do it by hand or wait for Dependabot; clears 2 critical findings) |
| #7–#11 | EF Core / ASP.NET Core packages | 10.0.13 → 10.0.14 | Low (patch) | Merge after validation, **as one change** (central package management) |
| #13 | actions/setup-dotnet | 6.0.0 → 6.1.0 | Low | Merge after validation |
| #14 | docker/login-action | 4.7.0 → 4.8.0 | Low | Merge after validation |
| #17 + #18 | github/codeql-action init + analyze | 4.39.1 → 4.39.3 | Low | Merge after validation, together |
| #20 | sigstore/cosign-installer | 4.1.2 → 4.1.3 | Low | Merge after validation |
| #4 + #5 | react, react-dom, @types | 19.2 → 19.3 | Low–medium | Merge after validation, together |
| #2 + #6 | vite 7 → 8, @vitejs/plugin-react 5 → 6 | major | Medium–high | Wait (upgrade as one planned change after go-live) |
| #3 | typescript 5.9 → 7.0 | major (new native compiler) | High | Wait |
| #12 | node 24-alpine → 26-alpine (web build stage) | major | Medium | Wait (keep the LTS that CI uses) |
| #15 | dotnet/sdk 10.0 → 11.0 (Docker build stage) | major | High (global.json / CI use .NET 10) | Wait |
| #21 | postgres 18-alpine → 19-alpine | major database version | High (needs pg_upgrade, client tools, tests) | Wait; go live on 18 |

All PRs show a failed CI run, mostly because `main` itself was failing; 18 of 20 are based on `909fced`. Re-run CI on each after
rebasing onto a green `main`.

---

## 4. Environments

The same code and migrations serve every environment; only configuration differs:

| | Development | Demo / staging | Production |
|---|---|---|---|
| Database | `clinic_dev` | `clinic_demo` (synthetic) | `clinic_prod` (real records only) |
| Demo seed | allowed | allowed | **refused** (environment ≠ Development, remote host, or name ≠ throwaway) |
| Secrets | developer env | local throwaway files | `/opt/clinic/secrets`, root-owned directory, per-container read ACLs |
| First Manager | seed | seed | `Clinic.Api create-initial-manager` (password typed, never a demo password) |

Production refuses to start without a Data Protection certificate; OpenAPI is not mapped; HSTS is on. The production images contain
only the API, Worker, Migrator and backup tooling — not the demo seed.

---

## 5. Hosting options (prices read 2026-11-29 from official pages unless noted)

The frozen design (OPS-3/OPS-4) **confirms** managed PostgreSQL, point-in-time recovery and RPO 5 min / RTO 4 h, and names
DigitalOcean Frankfurt (technical choice) with an app server of about 2 vCPU / 4 GB.

| | A. Frozen design: DigitalOcean | B. Oracle Cloud Always Free | C. Hetzner Cloud |
|---|---|---|---|
| App server | Droplet 2 vCPU / 4 GiB: **$24/mo** | Ampere A1, up to 2 OCPU / 12 GB: **$0** (1,500 OCPU-h + 9,000 GB-h/month) | CX23 2 vCPU / 4 GB **€5.99/mo** or CAX11 Arm **€6.49/mo** (both shown "currently unavailable") |
| PostgreSQL | Managed, 1 GiB / 1 vCPU / 10 GiB: **$15.15/mo** (PITR window not stated on the pricing page — verify) | Self-managed on the VM (no managed PostgreSQL in Always Free) | Self-managed on the VM |
| Off-site backups | Backblaze B2 (first 10 GB free, then $6.95/TB/mo) or Spaces $5/mo | Backblaze B2 / Cloudflare R2 (10 GB-month free) — a different provider than the server | Same |
| Domain | ~$10.46/yr .com at cost (third-party price list) | same | same |
| Monitoring | Healthchecks.io free (20 checks) | same | same |
| **Monthly** | **≈ $39–45** | **≈ $1** | **≈ €7–10** |
| **Yearly** | **≈ $480–550** | **≈ $10–15** | **≈ €90–120** |
| Fits the frozen design | Yes | **No** — needs a baseline revision (no managed PostgreSQL / PITR / RPO 5 min) | **No** — same |
| Extra engineering | None | ARM64 images; WAL archiving (e.g. pgBackRest / WAL-G) for PITR; host hardening | WAL archiving (x86 images already built) |
| Other risks | — | Idle Always Free instances **may be reclaimed** (7-day p95 CPU, network and A1 memory all < 20% — a quiet clinic server can look idle); "out of host capacity" in the home region; account/upgrade terms not verified (pages returned 403) | Plans shown as unavailable on 2026-11-29 |

Not verified: DigitalOcean managed PostgreSQL PITR retention and standby price; Oracle account requirements and whether a
Pay-As-You-Go upgrade exempts instances from reclamation; Hetzner backup pricing. Taxes excluded.

Measured resource use (§8): API working set ≈ 150 MB (peak ≈ 300 MB under saturation); database 37 MB with 5,436 patients. A
2 vCPU / 4 GB app server and the smallest managed PostgreSQL leave ample headroom for ~22 staff.

---

## 6. Security review

- Roles (server-side permission keys, `docs/security/ENDPOINT_ROLE_MATRIX.md`): Manager 214 routes, Doctor 53, Sales / Reception 78,
  Moderator 4 (intake only: create Lead, create patient, duplicate check, Sales employee list — no clinical or financial route).
  Shared pages use shared permission keys; patient clinical reads, reassignment and the clinical timeline are Manager-only.
- Passwords: PBKDF2-HMAC-SHA512, per-user salt, ≥ 210,000 iterations. Sessions: 20 min idle, 10 h absolute. Cookies `__Host-`,
  HttpOnly, Secure, SameSite=Strict. Login 10/min/IP; 300 requests/min/user; patient search 60/min/user.
- No CORS except the public feedback website policy; one origin behind Caddy (HSTS, CSP, no-sniff, no-referrer, access logs without
  query strings or headers).
- Dependencies: 25 .NET projects without vulnerable packages (incl. transitive); npm 0 vulnerabilities; gitleaks clean (29 commits).
- Container images: backend and migrator 0 critical; web and backup each carry critical base-image findings (§1).
- Open: production staff accounts must be created with real passwords (never the demo password); OPS-1 key storage.

---

## 7. Backup and disaster recovery

In place: nightly encrypted logical backup (23:00 UTC systemd timer), age encryption to two recipients, integrity checks (ledger
conservation etc.), size-anomaly check, S3-compatible upload when configured, heartbeat, restore-drill script that refuses
non-throwaway targets. Verified today: backup → decrypt with each key → restore into a throwaway database → manifest identical (87
items), 11 integrity checks 0, 40 guard triggers, 245 grants, Data Protection key table recreated empty.

Not yet in place for production: an off-site bucket and lifecycle retention; provider PITR (option A) or WAL archiving (B/C); OPS-1;
a timed drill on production-grade infrastructure.

| Scenario | Recovery |
|---|---|
| Server lost | New server → bootstrap → restore secrets from the encrypted off-host copy → deploy the same image digests → point DNS (database unaffected with option A) |
| Database corruption / accidental deletion | Provider PITR to just before the event into a new instance (A); otherwise restore the last nightly dump (data since then is lost — why PITR is required) |
| Failed migration | Migrations are additive and checked before deploy; restore from the pre-deploy backup if needed; the running app is untouched by a failed migrator |
| Failed deployment | Redeploy the previous image digests (`deploy-production` with the previous SHA) |
| Failed patient import | Restore the backup taken immediately before the import (the import is also idempotent and can be re-run after a fix) |

---

## 8. Performance (measured 2026-11-29, laptop i7-13620H, API Release + PostgreSQL 18 on the same machine)

Data: 5,436 patients (5,000 registered through the real API), 230 appointments, 160 visits, 185 payments, 24,241 audit rows.
Registration through the API: 100 patients/s at 8 concurrent (rate limits raised on that throwaway instance only).

Sequential (30 requests each, p95 ms): patient search 14–36; recent patients 20; Leads month 13 / day counts 14; Sales daily sheet 27;
Sales dashboard 38; lab sheet 21; implant sheet 20; outstanding balances 22; Doctor today 38 / queue 17 / recent 25; Manager daily
sheet 28; Manager dashboard 34; finance summary 21; financial report 19; sales performance 17; doctor performance 50; all Leads 14.

Saturation (24 concurrent clients, no think time, 60 s): 6,181 requests, 103 req/s, 0 errors, p50 163 ms, p95 653 ms, p99 1.5 s.

Not measured: a year of transactions (~6,000 visits); the target server; PostgreSQL memory. Repeat on the chosen server before go-live.

---

## 9. Patient import plan (≈ 5,000 existing patients)

### 9.1 Timing

After the production infrastructure, `clinic_prod`, migrations, access control, encrypted off-site backups and a verified restore are
ready, and **before** staff start using production: dry-run in an isolated database → Owner approves the mapping and the review list
→ fresh production backup → import → reconciliation → acceptance tests → go-live.

### 9.2 Source data

No source file was available to this audit (none was provided through an authorized location). Keep the files outside the repository
and any synced folder (e.g. an encrypted local folder); never in GitHub, CI logs, screenshots or tickets. The first importer stage
produces **aggregate statistics only**: files, sheets, rows, candidate patients, duplicates, missing / invalid names and phones,
missing / inconsistent dates, non-patient rows, rows needing review.

### 9.3 Normalisation (matching only; the original value is kept in the import archive)

- Names: trim, collapse spaces, unify Arabic letter variants for **matching** (أ/إ/آ→ا, ى→ي, ة→ه, remove tatweel and diacritics);
  stored name = the source name, trimmed.
- Phones: never numeric. Convert Arabic-Indic digits; strip spaces, dashes, dots; `+20…` / `0020…` → `0…`; a valid Egyptian mobile
  is `01[0125]` + 8 digits (11 digits); anything else is kept as text and flagged. Today the app compares phones by digits only, so
  `+2010…` and `010…` do not match — the importer must store the canonical form (**OWNER DECISION**).
- Dates: only real dates of birth become `DateOfBirth`; an age becomes `AgeYearsRecorded` with `AgeRecordedOn` = the date of the
  source record (never an invented birth date).

### 9.4 Identity and duplicates

| Class | Rule | Action |
|---|---|---|
| Same person, repeated rows (visits) | Same canonical phone **and** same normalised name (± date of birth) | One patient |
| Confident duplicate | Same canonical phone + same normalised name, or same name + same date of birth + no conflicting phone | Merge into one candidate |
| Ambiguous | Same phone, different names (families share phones); same name, different phones; missing phone with a common name | **Manual review list — not imported** until decided |
| Rejected | No name; not a patient row (totals, headers, notes) | Reported, not imported |

No automatic merge on phone alone or name alone. Every source row keeps its file / sheet / row reference in the archive.

### 9.5 Mapping (only supported fields)

| Source | Target |
|---|---|
| Name | `FullName` |
| Phone / WhatsApp (if a separate column exists) | `Phone`, `Whatsapp` (canonical) |
| Date of birth / age | `DateOfBirth` or `AgeYearsRecorded` + `AgeRecordedOn` |
| Address / e-mail (if present) | `Address`, `Email` |
| Structured medical history (only if the source has it in the system's question form) | Medical History intake — otherwise not imported |
| Source | `PatientSource = WalkIn`, no Original Sales employee (zero commission) — **OWNER DECISION** (only `WalkIn` and `Lead` exist; no new value may be added) |
| Responsible Sales employee | none / Manager-chosen — **OWNER DECISION** |
| Registration date | The API records the import moment; the first-visit date stays in the archive — **OWNER DECISION** (no new field) |

Not imported: appointments, arrivals, visits, procedures, prices, payments, balances, commissions. Historical clinical / financial data
needs its own plan based on the actual source columns and must never be mixed into the finance ledger.

### 9.6 Importer (to build after the source format is known)

A `tools/` command-line importer with two stages:

1. **Analyse** (no database access): read the export, normalise, classify (§9.4), write aggregate statistics plus a private review
   workbook for the Owner (kept with the source files).
2. **Import** (approved candidates only): register each patient through the real API as a Manager account, with a deterministic
   `Idempotency-Key` per approved candidate (UUIDv5 of the canonical identity) — a repeated run returns the same patient instead of a
   duplicate; paced under the 300 requests/min/user limit with back-off on 429 (≈ 20 min for 5,000); refuses any database that is
   not the one named on the command line; `--dry-run` validates without writing; logs counts and row references only.

Registration through the API keeps every rule: patient codes, audit, contact separation, `WalkIn` without commission, no
appointment (save-only registration), no charge.

### 9.7 Dry-run (isolated database, synthetic fixtures first)

Cases: new patient; repeated rows of one patient; confident duplicate; ambiguous pair; missing optional fields; invalid phone;
`+20` / `0020` / `01` variants; Arabic-Indic digits; Arabic, English and long names; no phone; importing the same file twice (0 new);
patient codes contiguous; Sales search finds imported patients; Doctors see them only through appointments / assignments; Manager
sees all; no medical history exposed; zero appointments, charges, payments, commissions created.

Reconciliation (must add up: source rows = valid + rejected; inserted = approved new):

```text
Source records:          Valid patient candidates:   Unique patients:
Existing matches:        New patients:               Duplicates (merged):
Rejected records:        Ambiguous (held for review): Successfully imported:
```

Then: count check in the database, a 50-patient random sample checked against the source by the Owner, and zero rows in
appointments / charges / payments for imported patients.

---

## 10. Go-live checklist

| # | Step | Status |
|---|---|---|
| 1 | Repository and CI green on GitHub | **Blocked** — fixes local and uncommitted; base-image updates pending |
| 2 | Dependency / security review | Done (this document); merges need Owner approval |
| 3 | Production infrastructure | **Blocked** — hosting decision (§5) |
| 4 | Production configuration and secrets | Not started |
| 5 | Database provisioning (`clinic_prod`, roles) | Not started |
| 6 | Migrations | Ready (62 additive migrations, verified on empty databases) |
| 7 | HTTPS / domain / DNS | Not started (domain not chosen) |
| 8 | Staff accounts and permissions | Not started (`create-initial-manager`, real passwords) |
| 9 | Backup, off-site copy and **restore test on production infrastructure** | Scripts verified locally; production not started; OPS-1 open |
| 10 | Patient import dry-run | **Blocked** — source files and importer |
| 11 | Owner approval of mapping and review list | Waiting |
| 12 | Production backup immediately before import | — |
| 13 | Real patient import | — |
| 14 | Post-import reconciliation | — |
| 15 | Production smoke tests (`deploy/scripts/smoke.sh`) | — |
| 16 | Staff account setup | — |
| 17 | Four-role acceptance testing | — |
| 18 | Go-live approval | — |
| 19 | Monitoring (heartbeats) and recovery readiness | Scripts exist; production not started |

---

## 11. Production deployment procedure (prepared 2026-11-29; nothing deployed)

**Decision gate (Owner):** the hosting option of §5. Option A (DigitalOcean + managed PostgreSQL) is the approved design. Option B
(Oracle Always Free, cheapest) additionally needs the Owner's baseline revision for a self-managed PostgreSQL and its point-in-time
recovery (WAL archiving to off-site storage — **not yet implemented in this repository**). The images are now built for
**linux/amd64 and linux/arm64**, so either server type works.

1. **Domain and DNS** — register the domain; an A record (and AAAA if available) to the server's public IP.
2. **Server** — Ubuntu 24.04 LTS (Oracle: Ampere A1 2 OCPU / 12 GB in the home region; DigitalOcean: 2 vCPU / 4 GB). SSH keys only,
   password login off; firewall: 80 and 443 open, 22 only from the operator's address (Oracle: security list **and** host firewall);
   unattended security upgrades; Docker Engine + Compose plugin; `/opt/clinic` laid out as in `DEPLOYMENT_ARCHITECTURE.md`.
3. **PostgreSQL 18** — A: managed cluster, trusted source = the server only, TLS `verify-full`, PITR enabled. B: PostgreSQL 18 on the
   server, internal Docker network only, data on the block volume, WAL archiving to the off-site bucket. Then
   `deploy/db/bootstrap-roles.sql` (generated passwords) and `deploy/db/create-database.sql` for **`clinic_prod`**.
4. **Secrets** — `/opt/clinic/secrets` root-owned 0700; each file root-owned 0600 **plus a read ACL for the one container user that
   mounts it** (`setfacl -m u:1654:r` for app / worker / migrator / Data Protection files, `u:70:r` for backup files — Compose
   bind-mounts file secrets as they are). The Data Protection certificate (PFX + password). Two backup **public** keys; the private
   keys stay offline with the Manager (OPS-1: where exactly).
5. **Images** — the `release` workflow publishes signed, multi-arch images to GHCR; `deploy.sh` pins them by digest and verifies the
   signature (`COSIGN_IDENTITY_REGEXP`).
6. **Migrations** — `deploy.sh` runs the one-shot migrator (`clinic_migrator`): 64 migrations on an empty `clinic_prod`; `--check`
   afterwards reports "Schema compatible".
7. **HTTPS** — Caddy obtains the certificate (`CLINIC_DOMAIN`, `CLINIC_ACME_EMAIL`); `deploy/scripts/smoke.sh https://<domain>`
   must pass (headers, routing, cookies, HTTP→HTTPS).
8. **Staff accounts** — `Clinic.Api create-initial-manager <name>` (password typed, never the demo password); the Manager then creates
   the Doctor, Sales / Reception and Moderator accounts in «المستخدمون» with real passwords. No demo seed, ever (the seed refuses a
   non-Development environment, a remote host and any database not named `clinic_dev*` / `clinic_demo*` / `clinic_test_*`).
9. **Off-site encrypted backups** — an S3-compatible bucket at a different provider than the server (Backblaze B2 or Cloudflare R2:
   the expected volume stays inside their free 10 GB), a write-only key, lifecycle retention (30 nightly, 12 monthly, 3 yearly);
   `clinic-backup.timer` (23:00 UTC) and its heartbeat. Run one backup immediately.
10. **Restore verification (mandatory before any real data)** — download that backup on another machine, `restore-drill.sh` into a
    throwaway database with the private key: manifest identical, integrity checks 0, grants and guard triggers present. Record the
    time taken (RTO target 4 h). Option A: also restore the managed database to a point in time once.
11. **Monitoring** — `clinic-host-monitor.timer`, the backup and worker heartbeats (Healthchecks.io free), alert contacts (OPS-5).
12. **Patient import** — `docs/PATIENT_IMPORT.md`: fresh backup → dry run → import the rehearsed `manifest.json` → reconcile (created
    + already imported = 2,520, failed 0, `legacy_import` count, no appointments / charges) → 50-patient spot check by the Owner.
13. **Four-role acceptance test** on production with a test patient (then cancelled): Moderator intake → Sales registration, booking,
    arrival → Doctor queue, visit, treatment with lab / implant costs → Sales payment and Daily Sheet → Manager reports, finance,
    both expense sheets.
14. **Go-live** — the Owner approves; staff start working.
