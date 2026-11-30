# Legacy patient import (old daily-sheet workbook)

**Owner decision O44 (2026-11-29)** — the patients of the clinic's old daily-sheet workbook are registered by the Manager's legacy
import. The old sheet never recorded a date of birth or an age, so these patients may have none («العمر غير مسجل»); Reception records the
age through the normal identity edit at the next visit. Every other registration still requires a date of birth or an age.

## Privacy rules

- The workbook and **every output except `summary.txt`** contain patient data. Keep them on the clinic computer, in a folder outside any
  git repository (the tool refuses a folder inside one — including a home folder that is itself a repository). Never commit, upload,
  e-mail, paste into a chat or attach them to a ticket. The repository holds the tool and synthetic tests only.
- The console prints counts only. `summary.txt` holds counts only and may be shared.

## What is imported

| Imported | Not imported |
|---|---|
| Full name (as written), mobile phone (canonical `01XXXXXXXXX`) | Date of birth / age (absent in the source) |
| Walk-In, no Original / Responsible Sales employee (no commission) | Appointments, arrivals, visits, procedures |
| Marked `legacy_import`; the import moment is the registration time | Prices, payments, balances, commissions, expenses |

The daily sheets' visit columns (procedure, doctor, examination fee, cash, InstaPay / card, remaining, cost, Sales employee) are kept
only in the private `history.csv` for a separate, carefully validated migration later — never mixed into the finance ledger.

## Identity rules (conservative — nothing is merged on a shared name alone or a shared phone alone)

| Situation | Result |
|---|---|
| Same canonical phone + same name (after normalising Arabic letter variants, spaces, diacritics) | One patient — the repeat visits |
| Same phone, one name is the other plus more words, in a single chain | One patient with the fuller name |
| Same phone, two different extensions of one short name | Review |
| Same phone, names differing by a spelling slip (≤ 2 letters) | Review |
| Same phone, clearly different names | Separate patients (family sharing a phone) |
| Same full name (3+ words) with different phones / same name with phones one digit apart | Review |
| Same short name with unrelated phones | Separate patients |
| Invalid phone (not `01[0125]` + 8 digits after normalising `+20`, `0020`, Arabic-Indic digits and a lost leading 0) | Review |
| No phone: the name also appears with a phone / a one-word name / the same name on several rows | Review |
| No phone, a unique name of 2+ words seen once | One patient without a phone |
| No name | Rejected (listed with its row) |

Every source row ends in exactly one of: an imported patient, a review group, the rejected list (`summary.txt` checks the sum).

## Commands

```powershell
# 1. Analyse (local, no database): writes summary.txt, manifest.json, review.csv, rejected.csv, history.csv next to the workbook
dotnet run --project tools/Clinic.PatientImport -c Release -- analyse "D:\clinic data\DAILY SHEET.xlsx"

# 2. Dry run against the target API (signs in, reads the manifest, sends nothing)
dotnet run --project tools/Clinic.PatientImport -c Release -- import "D:\clinic data\import-output\manifest.json" `
  --api https://<clinic-domain> --user <manager-user> --password-file <file> --dry-run

# 3. Import (paced at 250 / minute — under the API's 300 requests / minute / user — about 10 minutes for 2,500 patients)
dotnet run --project tools/Clinic.PatientImport -c Release -- import "D:\clinic data\import-output\manifest.json" `
  --api https://<clinic-domain> --user <manager-user> --password-file <file>
```

- The import signs in like the web app and calls `POST /api/manager/patients/legacy-import` with a stable `Idempotency-Key` per
  patient (a UUIDv5 of the canonical phone + name). **Run it again at any time**: already imported patients answer 200 with the same
  patient and nobody is registered twice. Use the **same Manager account** for every run (another account gets 409 for a key it did not
  create — never a duplicate).
- `--insecure-localhost` (accepts the development certificate) works only for a local API.
- Each run writes `import-result-<UTC>.json` (key → status, patient id, code) next to the manifest.

## Production procedure

1. Production is up, backed up off-site, a restore verified, staff accounts created (see `PRODUCTION_READINESS_AUDIT.md`).
2. The Owner reviews `review.csv` (decisions are made in the application afterwards: those patients are registered normally, with
   their age, when they next come — or added to a later approved manifest).
3. Take a fresh production backup.
4. Dry run, then import the **same `manifest.json`** that was rehearsed (its `sourceSha256` identifies the workbook).
5. Reconcile: created + already-imported = manifest patients; failed = 0; and in the database
   `SELECT count(*) FROM patients.patients WHERE legacy_import` = manifest patients; no appointment, charge or payment for them.
6. Spot-check 50 random patients against the workbook (Owner), then go live.

## Rehearsal (2026-11-29, local database `clinic_import`, counts only)

See the final report of that day: 302 sheets, 4,904 source rows → 2,520 patients, 667 rows in 355 review groups, 7 rejected rows; the
import and its repetition are recorded there.
