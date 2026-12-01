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

## What is still needed before anything financial reaches production

1. **Owner review** of `daily-sheet-review.xlsx` (rows, days and balances that the rules could not settle) and of the Doctor /
   Sales / Procedure mappings.
2. **A design decision (baseline revision)**: the frozen Finance design has no way to record a historical charge or an opening
   balance without a Visit (a Charge is established only at Visit Finalization), and replaying payments would create Sales commission
   and Doctor Share. Options to decide between include: opening balances only, recorded through a new, audited «legacy opening
   balance» mechanism with no commission / Doctor Share; or history kept read-only outside the ledger. Not chosen here (CLAUDE.md §3).
3. Then: implement that mechanism with tests, rehearse on a staging copy of production, reconcile totals against
   `clean-summary.txt`, and import only after the Owner's explicit approval of the result.
