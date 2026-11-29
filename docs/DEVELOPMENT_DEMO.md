# Development demo data and accounts

**Audience:** developers and reviewers on a local machine. **Never for production, staging or any shared server.**

This is implementation-phase documentation. It does not change the frozen V1.1 baseline: no business rule, role, permission,
status or formula is added, and the demo tool uses only the public API of the application.

## What it is

`tools/Clinic.DemoSeed` is a development-only console tool. It hosts the real API in-process and plays a scripted clinic history
(about two months, ending today) through the real HTTP endpoints with a controllable clock. Every business rule, validation,
audit entry and ledger invariant therefore applies to the demo data exactly as it would to real usage. Nothing is inserted with
SQL, and there are no mock arrays in the frontend.

It is **not** part of any container image (`deploy/docker/*` copy `src/` only), not referenced by any `src` project, and it
refuses to run anywhere that is not a local Development database.

## Safety rules (enforced in code: `DemoGuard`)

| Rule | Behaviour |
|---|---|
| Environment | `ASPNETCORE_ENVIRONMENT` / `DOTNET_ENVIRONMENT` set to anything other than `Development` (for example `Production`, `Staging`) → refused. |
| Server | The database host must be this machine (`localhost`, `127.0.0.1`, `::1`) → otherwise refused. |
| Reset | `reset` only touches a database named `clinic_dev`, `clinic_demo` or `clinic_demo_<suffix>`. |
| Credentials | No production secret exists in the tool. The demo password is a development value (below) that you can override. |
| Roles | Database roles are created only when none of the four exist on the server; existing roles and their passwords are never changed. |
| Idempotent | A finished run marks the clinic name with `(بيانات تجريبية)`; a second run does nothing. A half-finished run is detected (`(قيد تجهيز البيانات التجريبية)`) and must be rebuilt with `reset`. |
| Existing data | A database that already holds staff but no demo marker is refused unless `--allow-existing-data` is passed. |

## Commands

Prerequisites: .NET 10 SDK, a **local** PostgreSQL 18 server, and an administrative connection for the first setup.

```powershell
# Build once (also builds the API it hosts)
dotnet build tools/Clinic.DemoSeed/Clinic.DemoSeed.csproj

# 1) Create (or recreate) a throwaway database, apply every migration, play the demo history.
#    The admin connection is used only for this step. Put the password in PGPASSWORD / pgpass; do not commit it.
$env:CLINIC_DEMO_PG_ADMIN = "Host=localhost;Port=5432;Username=postgres"
dotnet run --no-build --project tools/Clinic.DemoSeed -- reset --database clinic_demo

# 2) Re-run against an existing, empty (migrated) development database. Safe to repeat: it does nothing the second time.
$env:ConnectionStrings__Clinic = "Host=localhost;Port=5432;Database=clinic_dev;Username=clinic_app;Password=<your dev password>"
dotnet run --no-build --project tools/Clinic.DemoSeed -- seed
```

* The history is anchored to the day you run it ("today" has arrivals, a started Visit, the whole queue). After a few days it
  ages: run `reset` again to re-anchor it.
* The tool prints the number of scripted steps, the counts per scenario, and finishes with the ledger integrity check (the same
  independent checks the nightly backup runs); any violation fails the run.
* If a `manager` account already exists with another password, `seed` stops. Pass `--reset-manager-password` to set the demo
  password on the `manager` account (development databases only).

### Add the clinic days 12–15 November 2026 (`days`)

Owner decision 2026-11-14: a fixed, realistic set of days for the Sales home's per-Doctor tables and the Daily Sheet, added to an
already seeded demo **without** a reset. Everything goes through the real API in clinic order (register → book → confirm → arrive →
Visit → treat → finalize → pay), like the main seed; synthetic people only (phones `0109913xxxx`).

```powershell
$env:ConnectionStrings__Clinic = "Host=localhost;Port=5432;Database=clinic_demo;Username=postgres;Options=-c role=clinic_app"
dotnet run --no-build --project tools/Clinic.DemoSeed -- days
```

* **Friday 13 November** (main test day): 25 appointments with five Doctors (Karim, Hisham, Mona, Ahmed, Nourhan) — Scheduled,
  Confirmed, arrived and waiting, In Treatment, Completed, Cancelled, No Show and Rescheduled (moved to Saturday); durations 15–90
  minutes; a direct walk-in Visit without appointment; root canal, filling + cleaning, consultation only, implant, fixed and removable
  prosthetics with installment plans, orthodontic follow-ups. Payments: cash, InstaPay, Visa, cash + InstaPay, cash + Visa, partial,
  full, unpaid, two payments of an earlier balance, a partial refund, a reversed InstaPay payment followed by the correct cash payment,
  orthodontic and prosthetic installments; three expenses. Leads: never converted (A), converted and confirmed but never came (B),
  arrived without paying (C), arrived and paid (D), refunded (F); walk-ins who paid (E).
* **Thursday 12**: a smaller day (crown with a 5-month plan, a filling, an unpaid extraction, a no-show, one expense).
* **Saturday 14**: three bookings (one Confirmed, one Scheduled, the rescheduled one).
* The Friday is the demo clinic's weekly day off, so the Manager publishes the week 13–19 November for those five Doctors with Friday
  added and every standing hour kept (their standing schedules are not changed).
* **Sunday 15 November** (Owner decision 2026-11-15, "today" for hands-on testing; second phase, synthetic phones `0109915xxxx`): 31
  appointments with all seven active Doctors (Karim 8; Hisham, Mona, Ahmed, Yasmin, Nourhan 4; Sara 3) in every status, a direct
  walk-in Visit and two payment-only rows (Friday balances) — 32 Daily Sheet rows. Consultation only, filling, root canal, simple and
  surgical extraction, cleaning, implant, zirconia crown and complete denture (lab cost + 4-month plans), two procedures in one Visit,
  a new orthodontic case (deposit) and an orthodontic follow-up (installment), a prosthetic installment. Cash / InstaPay / Visa only and
  mixed, partial, unpaid, a partial refund, a reversed payment, three expenses (day totals: grosscash 15,925.00 · instapay / V.C
  10,850.00 · مجموع المصروفات 1,380.00 · total income 26,775.00 · netcash 14,545.00). Seven Moderator Leads stay Leads (three untouched,
  phone only). Left for hands-on testing, everything scripted ends at 16:55: Karim's patient in a Visit without treatment (نهى عادل
  رشوان), his waiting patient who still owes Friday's extraction (حنان فاروق عيد), Ahmed's Visit with a priced filling, Yasmin's waiting
  patient, confirmed evening patients (17:00–18:45, one a Lead) and a booked 19:30 (to confirm). The phase refuses to run before 17:00
  Cairo on 15 November so nothing is dated in the future; arrival is only possible on the appointment's own day.
* **Sunday installment payments** (Owner decision 2026-11-15, third phase, 16:56–16:58): the patient who settled her overdue first
  orthodontic installment at her 14:00 follow-up (cash) also pays part of the next one by InstaPay — recorded exactly like «تسجيل دفعة»
  on the Daily Sheet (one payment on her existing case's charge, then applied to the chosen installment). Its state is kept on the Sunday
  sentinel's note («مكتملة مع دفعات الأقساط»).
* **Idempotent**: each phase registers a sentinel patient (`01099130001`, `01099150001`) whose CRM note ends «(مكتملة)» when it
  finishes; a second run does nothing (a database with 12–14 only gets Sunday). A run that stopped half-way is refused — restore the
  backup taken before it. Take a `pg_dump` first.

### A pack for the day you run it (`today`)

Owner decision 2026-11-21 ("new realistic demo data"): a connected pack anchored to the **clinic-local date the command runs on** — no
date is hard-coded — added to a finished demo without a reset, through the real API in clinic order, synthetic people only (phones
`0109DDDnnnn`, DDD = the day of the year). It also creates the **`manager.demo`** account (below).

```powershell
$env:ConnectionStrings__Clinic = "Host=localhost;Port=5432;Database=clinic_demo;Username=postgres;Options=-c role=clinic_app"
dotnet run --no-build --project tools/Clinic.DemoSeed -- today
```

* **Previous working day** (Friday, the demo clinic's day off, is skipped): registrations — with and without Medical History, by
  Reception, by the Moderator, converted Leads —, a complete denture with «مصاريف معمل» 1,800 and a 3-month plan, a new orthodontic case
  (deposit by InstaPay), a root canal left partly unpaid, a No Show, a Lead whose follow-up date has passed (overdue today), a Lead due
  today, and the day's bills (water, electricity, gas).
* **Today** (scripted up to 13:40 — the command refuses to run before 13:45 Cairo so nothing is dated in the future): appointments with
  six Doctors in all seven statuses (Scheduled, Confirmed, In Treatment, Completed, Cancelled, No Show, Rescheduled to the next working
  day) plus arrivals waiting for the Doctor and a direct walk-in Visit; consultation, filling, root canal, extraction, cleaning, two
  procedures in one Visit, a porcelain crown (`مصاريف معمل` 900) and a flexible partial denture (1,250, 4-month plan), two implants with
  the three «مصاريف زراعة» parts (3,200 + 450 + 950 and 2,800 + 0 + 850); cash, InstaPay, Visa, partial and full payments, a partial
  refund, a reversed InstaPay payment followed by cash, payment-only rows (an earlier balance, a prosthetic installment, an orthodontic
  installment applied by hand); a returning patient's Medical History completed later; operating expenses (medical supplies,
  sterilization, cleaning, maintenance); Moderator Leads — three phone-only and untouched, worked ones, one converted and booked
  («مهتم وحجز»).
* **Left for hands-on testing:** two patients waiting for the Doctor (start the Visit), a Visit in treatment, confirmed afternoon
  appointments waiting for arrival, booked ones to confirm or reschedule, balances to collect with «تسجيل دفعة», patients without
  Medical History, untouched Leads, and the next working day's bookings.
* **Second phase — the lab / implant sheets** (Owner decision 2026-11-21): two more Implants with the three parts on the pack day, by
  د. هشام (3,500 + 600 + 1,000) and د. ياسمين (2,600 + 350 + 800, with bone graft), so «مصاريف الزراعة» has broken-down cases of three
  Doctors and its «الطبيب» filter shows real differences («مصاريف المعمل» already has Fixed and Removable of several Doctors).
* **Idempotent per date**: a sentinel patient (`0109DDD0001`) whose CRM note ends «(مكتملة مع شيتات المعمل والزراعة)»; a second run that
  day does nothing; another date adds its own pack. A pack finished before the second phase existed (note «(مكتملة)») gets only the second
  phase. The run ends with the ledger integrity checks (0 violations required). Take a `pg_dump` first.
* **An earlier date**: `dotnet run --no-build --project tools/Clinic.DemoSeed -- today --date 2026-11-21` completes that date's pack
  (anchored at 18:00 Cairo that day; today or a future date is refused).

### Run the application against the demo database

```powershell
$env:ConnectionStrings__Clinic = "Host=localhost;Port=5432;Database=clinic_demo;Username=postgres;Options=-c role=clinic_app"  # + PGPASSWORD / pgpass
dotnet run --project src/Clinic.Api      # https://localhost:5081 (development certificate)
cd src/web; npm install; npm run dev     # http://localhost:5173 proxies /api to the API
```

Using the administrative login with `Options=-c role=clinic_app` makes the API run with the application role's limited
privileges, the same technique the integration tests use.

### Leads and the two cost sheets (`sheets-leads`, Owner decisions 2026-11-27)

Adds to a finished demo, through the real API at **past** moments (nothing dated after the run): 12 Leads over two months (several on one
day, registered by the Moderator and created by Sales / Reception directly, phone-only and named, follow-up dates and later contacts on
other days than the registration), Fixed + Removable Prosthetics of د. كريم, Fixed of د. سارة, Removable of د. ياسمين, and Implants with
Crown / Abutment / Screw of د. كريم, د. هشام and د. ياسمين — finalized and partly paid. Synthetic phones `0107750xxxx`. Idempotent through
the sentinel Lead 01077500001; a second run prints «Nothing to do». Needs the migrations of 2026-11-27 (see below).

```powershell
$env:ConnectionStrings__Clinic = "Host=localhost;Port=5432;Database=clinic_demo;Username=postgres;Options=-c role=clinic_app"
dotnet run --no-build --project tools/Clinic.DemoSeed -- sheets-leads
```

### After pulling code with new migrations (keep the data)

The application never migrates itself. When the code brings new migrations, an existing demo database is **behind** the running
code: pages then fail with «حدث خطأ غير متوقع» (HTTP 500, e.g. `column "areas" does not exist`) and `GET /health/ready` answers
not-ready. Apply the pending migrations with the migrator — additive, no reset, no data removed — then **restart the API**: it
loads the role → permission map once per process (ADR-006), so permissions added by a migration (e.g. `Reports.DailySheet.Read`
for «إدارة اليوم») apply only to a freshly started API.

```powershell
dotnet build src/Clinic.Migrator
$env:CLINIC_MIGRATOR_CONNECTION = "Host=localhost;Port=5432;Database=clinic_demo;Username=postgres;Options=-c role=clinic_migrator"
dotnet run --no-build --project src/Clinic.Migrator -- --check   # read-only: lists missing migrations (exit 3 when any)
dotnet run --no-build --project src/Clinic.Migrator              # applies them; re-running is a no-op
# then stop and start `dotnet run --project src/Clinic.Api` again, and sign in again
```

## Accounts

All demo accounts share one **development-only** password, `DemoClinic@2026`, unless you set `CLINIC_DEMO_PASSWORD` before
running the tool. It exists only in this document and in the tool's defaults; the production Compose files, the API and the
web bundle never contain it. Authentication stays username + password.

| Username | Role | Linked record |
|---|---|---|
| `manager` | Manager | the initial Manager (created through the API's own `create-initial-manager` operator command) |
| `manager.demo` | Manager | none: an account only (Owner decision 2026-11-21), created by `today` through the Manager's user management with the existing MANAGER role; reused when it exists, and given the demo password again only if it no longer signs in |
| `doctor.demo` | Doctor | د. كريم فؤاد — general practitioner (the fullest schedule) |
| `sales.demo` | Sales / Reception | ريم علاء |
| `moderator.demo` | Moderator | none: an account only. Registers new Leads / patients and assigns each to a Sales employee |
| `dr.hisham` | Doctor | د. هشام عبد الرحمن — oral surgeon |
| `dr.mona` | Doctor | د. منى السيد — orthodontist |
| `dr.sara`, `dr.ahmed`, `dr.yasmin`, `dr.nourhan` | Doctor | general practitioners |
| `dr.amr` | Doctor (**inactive** at the end of the history) | general practitioner — old work and entitlement stay with them |
| `sales.mohamed` | Sales / Reception | محمد سمير |
| `sales.heba` | Sales / Reception (**inactive** at the end of the history) | هبة جمال |

Assistants (4) exist as staff records only: no account, no login, no role, no dashboard.

Every Lead in the history was registered by `moderator.demo` and assigned to a Sales employee, who then added its details and status
(owner decision 2026-11-03). Walk-In patients were registered either by `moderator.demo` (assigned to a Sales employee, who added the
other contact fields) or directly by Reception (owner correction 2026-11-05).

The login page has no demo shortcuts (owner decision 2026-11-03): sign in by typing one of the usernames above and the demo
password, in `npm run dev` exactly as in production.

## How it is verified

* `tests/Clinic.IntegrationTests/Demo/DemoSeedTests.cs` runs one complete seed on a throwaway database and then checks: a second run
  changes nothing; the staff structure (8 / 3 / 4); the three accounts sign in and are linked to real staff; all seven appointment
  statuses, four follow-up statuses, eight lead statuses and three feedback states are present; patient-origin rules (Walk-In has no
  Original Sales); every ledger invariant (the nightly backup's integrity checks) holds; Lab / Orthodontic examples work through the
  API; Doctor and Sales privacy on the demo data; the dashboards (exactly the eight Sales items, no Doctor dashboard route); and the
  guard refuses Production, Staging, remote servers and non-throwaway reset targets; and the Doctor-module scenarios (standing schedules,
  the live day, every procedure path, installment plans without the Lab Cost, next appointments).
* `tests/Clinic.ArchitectureTests/DemoUpgradeContractTests.cs` proves that nothing under `src/` or `deploy/` references the tool or
  contains the demo password, that the Doctor start page calls only the Doctor's own-day endpoints, that the Sales home has exactly
  the eight frozen items, and that the production web bundle contains no demo helper.

## What the dataset covers (all through existing flows)

* **Staff:** 8 Doctors (1 oral surgeon, 1 orthodontist, 6 general practitioners), 3 Sales / Reception, 4 Assistants; effective-dated
  rate changes (lab percentage, one Sales commission, one Doctor percentage); a Manager-defined standing working week for every
  Doctor and one published exception week (gp2 off on Thursday next week) — see `docs/DOCTOR_MODULE.md`.
* **Patients:** 48 synthetic patients (fictional `0100000xxxx` phones, `@example.com` emails, every CRM note carries
  «بيانات تجريبية»). 38 Walk-In (Original Sales = none, zero commission) and 10 converted from Leads (Original Sales = the lead owner).
  Structured Medical History intake for 31 of them; none for the rest (booking never depends on it). About 33 patients have a
  chief complaint recorded by their Doctor (clinical profile, never visible to Sales).
* **Leads:** all eight statuses, each registered by the Moderator and worked by its assigned Sales employee. **Follow-ups:** none
  (manual follow-ups were removed, owner decision 2026-11-03).
* **Appointments:** all seven statuses (Scheduled, Confirmed, InTreatment, Completed, Cancelled, NoShow, Rescheduled); patients who
  arrived and are waiting; a started and an unfinished Visit; overlapping bookings for one Doctor; yesterday's and tomorrow's days.
* **Clinical:** consultation-only visits; fillings, root canals (canal measurements, steps), extractions, cleaning, bleaching,
  pediatric procedures (including «أخرى»), implants, prosthetics, an «Other» treatment; prescriptions; Doctor referrals; implant
  follow-up appointments and Doctor-booked next appointments («التركيب النهائي», «تسجيل العلاقة الفكية»).
* **Doctor's day (doctor.demo):** patients waiting now (arrived), confirmed, completed and in-treatment appointments today; the
  start page and the waiting list update live when Reception records an arrival.
* **Finance:** unpaid, partially paid, fully paid, multiple payments, Doctor- and Sales-set discounts, Patient Credit from an
  overpayment and from an advance payment, credit applied, a Manager refund, a payment reversal, a discount correction, Fixed Lab
  with Lab-first priority and a pending Doctor entitlement, a Fixed Lab revision; two prosthetic installment plans (a Zirconia
  crown over 6 months — 700 a month, first month paid — and a complete denture over 10 months) visible to Reception without the
  internal Lab Cost.
* **Sales commission (Q-COMM-1):** a commission rate is effective from the *database clock* at the moment it is saved and is never
  back-dated, and the replayed history uses a movable application clock. Collections recorded earlier in the replayed history
  therefore predate the saved rates and carry no commission (Walk-In patients never do). To show real figures, the tool also records
  collections on Lead-sourced patients' open balances a few minutes after the rates were saved and drafts this month's Sales payroll
  for two employees, so the commission items, the Sales performance report and the payroll sheet are produced by the real rules.
* **Orthodontics:** three cases (progressed and paid, partly paid with an overdue installment, brand new) and a Manager Gross
  Total increase that adds a PriceChange installment.
* **Feedback:** Pending, Sent and Submitted (patient link and Sales-entered). No expiry exists.
* **Back office:** expenses in all 11 categories (some recorded by Sales in the two allowed ones, one audited edit), attendance for
  Assistants and Sales, approved Assistant overtime, and last month's payroll for Sales, Doctors and Assistants (some Draft, some
  Finalized, some Paid).

The Manager's home page, the Sales dashboard (exactly the eight frozen items) and the Doctor start page are all driven by this data
through the normal API; the Doctor start page reads only the Doctor's own day (`/api/doctor/today` and its live stream) and own
appointments (there is no Doctor dashboard permission).
