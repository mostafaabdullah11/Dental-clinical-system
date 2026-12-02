# Daily Sheet history — cleaning and reconciliation (visits, payments, opening balances)

Implementation-phase data-migration document. Companion of `PATIENT_IMPORT.md` (patients were imported to production on
2026-12-01: 2,520 created, re-run created 0). This step cleans the **financial and visit history** of the same workbook. **Nothing from
it has been written to the production ledger.** Figures live only in the private `clean-summary.txt` and are not repeated here.

## Tool

`tools/daily_sheet_clean/clean_daily_sheet.py` (Python 3.12 + openpyxl 3.1.5, run locally; synthetic tests in
`test_clean_daily_sheet.py`).

```bash
python -m venv ~/dawood-venv && ~/dawood-venv/bin/pip install openpyxl==3.1.5
~/dawood-venv/bin/python -I tools/daily_sheet_clean/clean_daily_sheet.py "/mnt/d/clinic data/DAILY SHEET.xlsx" "/mnt/d/clinic data/import-output"
```

It reads the workbook and the patient-import outputs (`history.csv`, `manifest.json`, `import-result-*.json`) and writes
`<import-output>/history-clean/`: `daily-sheet-cleaned.xlsx`, `daily-sheet-review.xlsx`, `clean-summary.txt` (counts only),
`clean-data.json`. It refuses a workbook whose SHA-256 differs from the manifest's and an output folder inside a git repository;
the workbook is opened read-only and never written. Output is deterministic (same input → byte-identical `clean-data.json`).

## Workbook facts the rules rely on (verified on all 302 sheets)

- One sheet per day; the sheet **name** holds weekday + day + Arabic month («الثلاثاء 13 يناير»); the year is not written.
- Header row 9 (one sheet: 11). Columns by label, with variants: Cost/Coast, «INSTA \ V.C» / «INSTA \ V.C\ atm» / ATM.
- Day totals above the table, value one cell to the left of the label: Instapay \ V.C, مجموع المصروفات, total income, netcash.
  `total income − Instapay = netcash + expenses` (= grosscash) on 298 sheets, and grosscash = Σ CASH + Σ الكشف on 281 →
  **الكشف is money collected, separate from Cost**; Instapay \ V.C = Σ of its column on every sheet.
- Expenses: description in «المصروفات», amount in the next column (the sheet's total matches on 270 sheets).
- No formulas; numbers stored as values; a few money cells hold notes («خالص», «سجلتها», «المره الجايه» …).

## Rules (nothing is invented)

| Item | Rule |
|---|---|
| Date | Sheet name day + month in 2026 **and** the written weekday agree → high. When they disagree, the one date between the neighbouring dated sheets carrying that weekday → medium. Out-of-order → low (listed). Otherwise unresolved (listed). |
| Money | Numbers and Arabic-Indic digits; an explicit sum «500+300»; «خالص» in الباقي = 0. Any other text stays as original text, amount empty, row listed for review. |
| Row check | Cost = CASH + INSTA + الباقي (or no الباقي written and fully paid). Anything else is listed. |
| Patient link | Through the patient analysis (sheet + row → imported patient key → production patient code). Rows of review-group or nameless patients are kept but not linked. |
| Doctor / Sales / Procedure | Original text kept; normalised key (Arabic variants, «د.» / «دكتور» / Dr removed) and a suggested procedure category. Mapping to real accounts / catalogue entries is the Owner's (empty column «Owner: maps to»). |
| Opening balance | Two independent methods: (A) the sheet's last statement — last written / implied الباقي minus later payment-only rows; (B) a chain over every row where a Cost equal to the running balance is that balance carried forward. Accepted only when A = B and every row of the patient is dated and arithmetically clean; otherwise «يحتاج مراجعة» with both numbers and the reason. |

Every output row carries `source_sheet` + `source_row` and the original cell text (`*_original`).

## Owner decision O45 (2026-12-01) — the migration mechanism

The Owner asked for the history to be migrated rather than archived, without new Sales commission or Doctor share:

| Data | Where it goes | Effect |
|---|---|---|
| Eligible history rows (dated high / medium, linked to an imported patient, every money cell a number, row arithmetic clean) | `finance.legacy_history_entries` — as written, with `source_sheet` + `source_row` | Read-only history on the patient's finance page (Sales / Reception and Manager; never Doctor). Never a charge, payment, allocation, commission, Doctor share or Daily Sheet figure. |
| Opening balances where both methods agree | one `LegacyBalance` charge per patient + `finance.legacy_opening_balances` (amount, as-of date, basis, source rows) | A normal outstanding charge, collected through the ordinary payment flow. No Visit, no Doctor, no case → the Distribution Engine creates nothing (non-Treatment); `PayrollLedgerSource` excludes it from commission. Excluded from «billed» in reports and dashboards; its collections are clinic revenue (report line `legacyBalanceCollected`). |
| Everything else (review patients, unclear money, mismatched rows, the 274 uncertain balances) | stays in the private review workbooks | Nothing. |

Guards: insert-only (grants + `BEFORE UPDATE OR DELETE` triggers), a LegacyBalance charge cannot exist without its record (deferred trigger) or carry a Visit / Doctor / discount (CHECK), a source row or a patient's balance can be imported once (unique indexes; identical repeats are skipped, different values are refused with 409), only O44 legacy patients are accepted, Manager-only key `Finance.LegacyHistory.Import`, Idempotency-Key per batch, audit row per batch with counts only. Two new invariants in `integrity-checks.sql` (`legacy_balance_record_mismatch`, `legacy_balance_distributed`). Migrations: `Finance_LegacyHistory`, `Xref_LegacyHistoryForeignKeys`, `Identity_LegacyHistoryImportPermission`. Tests: `LegacyHistoryTests`.

Tools: `legacy_migration.py preview|emit` (WSL, `python -I`) builds the preview workbook and deterministic batches from the TARGET's patient-import result; `send-batches.ps1` (Windows) posts them as the Manager (`-TrustLocalhostCertificate` only for a local staging API).

### Staging rehearsal (2026-12-01, `clinic_staging_o45` = copy of the rehearsal database, 2,520 patients)

Migrations applied as `clinic_migrator` (64 → 67). Import: 3,941 history rows + 180 opening balances (326,265 EGP: 98 written = 271,550; 82 implied = 54,715), 5 batches, 0 failures; database totals identical to the preview (every money column); a full re-run replayed all 5 batches and wrote nothing; 0 payments, 0 Doctor entitlements / earnings / distributions; 13/13 integrity checks 0. Synthetic patient + synthetic 1,000 EGP balance, 400 EGP cash collected: outstanding 600, dashboard «billed today» unchanged (0), «collected today» 400, report line legacyBalanceCollected 400 = clinic gross 400, 0 Doctor rows, 0 commission items, integrity 0.

## Production migration — DONE 2026-12-02 (Owner approval of the reconciled preview)

Release `9d558ba` (CI green), migrations 64 → 67, then the import: 3,941 history rows (2,420 patients) + 180 opening balances
(98 written = 271,550 EGP; 82 implied = 54,715 EGP; total 326,265 EGP) — database figures identical to the preview, 0 payments, 0 Doctor
entitlements / earnings / distributions, 13/13 integrity checks 0; a second run replayed every batch. Before it: no intervening activity on
any migrated patient (the clinic's first 4 new patients were unrelated), a fresh encrypted off-site backup and a restore rehearsal.
Not imported (private review workbooks): 964 rows, 274 balances. Procedure used:

1. Fresh off-site backup (`sudo systemctl start dawood-oracle-backup`).
2. Build the backend and migrator images of the release commit on the server (`dawood-ctl build backend`, `dawood-ctl build migrator`), `dawood-ctl migrate` (64 → 67), `dawood-ctl up` (smoke).
3. `legacy_migration.py emit … --result import-result-20261201T071118Z.json --balances confirmed|confirmed+implied` (production ids), then
   `send-batches.ps1 -Api https://158-101-232-116.sslip.io -User manager -PasswordFile "D:\clinic data\secure\manager-password.txt" -BatchDir …`.
4. Reconcile with the same SQL as staging (rows / money / balances = preview; payments 0; integrity 0); run the sender again (all replayed).
5. Backup again.

## Still open after the import

1. **Owner review** of `daily-sheet-review.xlsx` (954 rows, 26 days with a diagnosed likely cause, 274 balances with both
   methods' figures) — corrections are entered later as ordinary records; nothing in the review set is imported automatically.
2. **Staff mapping** (`staff-mapping.xlsx`): 19 Doctor and 47 Sales labels after merging spelling variants; production has no Doctor
   or Sales accounts yet, so nothing was matched. The Manager creates the real accounts in the application after confirming names.
