#!/usr/bin/env python3
"""Clean and reconcile the clinic's old DAILY SHEET workbook (visit + payment history) — local, read-only, repeatable.

    python clean_daily_sheet.py <DAILY SHEET.xlsx> <import-output dir> [--year 2026]

Inputs (never modified): the workbook, and the private outputs of `tools/Clinic.PatientImport analyse` in <import-output dir>
(history.csv links every source row (sheet, row) to its imported patient key / review group / rejection; manifest.json gives the
canonical name + phone that production holds; import-result-*.json, when present, gives the production patient id).

Outputs, written to <import-output dir>/history-clean/ (PRIVATE — patient data; the folder must be outside any git repository):
  daily-sheet-cleaned.xlsx   Summary · Visits (every source row, originals + normalised values + issues) · DayTotals ·
                             Expenses · PatientBalances · Doctors · Procedures · Sales · Review
  daily-sheet-review.xlsx    only the records that need a human decision, with the reason
  clean-summary.txt          counts and totals only (no patient data)

Rules: nothing is invented. A date is accepted only when the sheet name's day + month agree with its weekday (or, when they
disagree, when exactly one date between the neighbouring sheets carries that weekday); money text is parsed only when it is a
number or an explicit sum ("500+300"); «خالص» in الباقي means 0 remaining; everything else is kept as original text and listed
for review. The console prints counts only.
"""
from __future__ import annotations

import argparse
import collections
import csv
import datetime as dt
import glob
import hashlib
import json
import os
import re
import subprocess
import sys
from decimal import Decimal, InvalidOperation

import openpyxl
from openpyxl.styles import Font, PatternFill
from openpyxl.utils import get_column_letter

# ---------------------------------------------------------------------------------------------------------------- normalisation
AR_DIGITS = str.maketrans('٠١٢٣٤٥٦٧٨٩۰۱۲۳۴۵۶۷۸۹', '01234567890123456789')
HARAKAT = re.compile('[ً-ْٰـ]')


def ar_norm(text: str) -> str:
    """Arabic letter-variant / diacritic / tatweel / whitespace normalisation (the same idea as the C# importer)."""
    t = HARAKAT.sub('', str(text).translate(AR_DIGITS))
    for a, b in (('أ', 'ا'), ('إ', 'ا'), ('آ', 'ا'), ('ٱ', 'ا'), ('ة', 'ه'), ('ى', 'ي'), ('ؤ', 'و'), ('ئ', 'ي')):
        t = t.replace(a, b)
    return re.sub(r'\s+', ' ', t).strip()


WEEKDAYS = [  # python weekday(): Monday = 0
    (0, ('الاثنين', 'الاتنين', 'اثنين', 'اتنين')),
    (1, ('الثلاثاء', 'الثلاثا', 'التلات', 'الثلاث', 'ثلاثاء')),
    (2, ('الاربعاء', 'الاربعا', 'الاربع', 'اربعاء')),
    (3, ('الخميس', 'خميس')),
    (4, ('الجمعه', 'جمعه')),
    (5, ('السبت', 'سبت')),
    (6, ('الاحد', 'احد')),
]
MONTHS = {'يناير': 1, 'فبراير': 2, 'مارس': 3, 'ابريل': 4, 'مايو': 5, 'يونيو': 6, 'يونيه': 6, 'يوليو': 7, 'يوليه': 7,
          'اغسطس': 8, 'سبتمبر': 9, 'اكتوبر': 10, 'نوفمبر': 11, 'ديسمبر': 12}
AR_WEEKDAY_NAME = ['الاثنين', 'الثلاثاء', 'الاربعاء', 'الخميس', 'الجمعه', 'السبت', 'الاحد']


def weekday_of(text: str) -> int | None:
    """Whole words only — «سبتمبر» must not read as «سبت» (Saturday)."""
    words = re.findall(r'[^\W\d_]+', ar_norm(text))
    for wd, tokens in WEEKDAYS:
        if any(w in tokens for w in words):
            return wd
    return None


def parse_sheet_name(name: str) -> tuple[int | None, int | None, int | None]:
    """(weekday, day, month) from e.g. «الثلاثاء 13 يناير» / «الاربع 11نوفمبر»."""
    t = ar_norm(name)
    month = next((m for k, m in MONTHS.items() if k in t), None)
    days = [int(x) for x in re.findall(r'\d{1,2}', t) if 1 <= int(x) <= 31]
    return weekday_of(t), (days[0] if days else None), month


DATE_TEXT = re.compile(r'(\d{1,2})\s*[/\\\-.]\s*(\d{1,2})\s*[/\\\-.]\s*(\d{2,4})')


def safe_date(y: int, m: int, d: int) -> dt.date | None:
    try:
        return dt.date(y, m, d)
    except ValueError:
        return None


def money(value) -> tuple[Decimal | None, str]:
    """(amount, how). how: '' empty · num · sum · khalas (0 remaining) · text (kept for review)."""
    if value is None or (isinstance(value, str) and not value.strip()):
        return None, ''
    if isinstance(value, bool):
        return None, 'text'
    if isinstance(value, (int, float)):
        return Decimal(str(value)).quantize(Decimal('0.01')), 'num'
    t = ar_norm(value).replace(',', '').replace('٫', '.')
    try:
        return Decimal(t).quantize(Decimal('0.01')), 'num'
    except InvalidOperation:
        pass
    if re.fullmatch(r'\d+(\.\d+)?(\s*\+\s*\d+(\.\d+)?)+', t):
        return sum((Decimal(p) for p in re.split(r'\s*\+\s*', t)), Decimal(0)).quantize(Decimal('0.01')), 'sum'
    if t in ('خالص', 'خالصه'):
        return Decimal('0.00'), 'khalas'
    return None, 'text'


DOCTOR_PREFIX = re.compile(r'^(?:دكتور[ه]?\s+|doctor\s+|dr\.?\s*|د\s*[./]?\s*(?=\S))', re.IGNORECASE)


def person_key(text) -> str:
    """Normalised label for a Doctor / Sales cell (prefix «د.» / Dr removed). The mapping to real accounts is the Owner's."""
    if text is None:
        return ''
    t = ar_norm(text).lower().strip(' .-_/')
    for _ in range(2):
        t = DOCTOR_PREFIX.sub('', t).strip(' .-_/')
    return t


# Suggested procedure categories (keyword based, multi-label). The original text is always kept; the category is a suggestion.
PROCEDURE_CATEGORIES = [
    ('كشف / استشارة', ('كشف', 'استشاره', 'متابعه', 'consult')),
    ('حشو', ('حشو', 'حشوه', 'filling', 'كومبوزيت', 'composite')),
    ('علاج عصب', ('عصب', 'جذور', 'rct', 'root')),
    ('خلع', ('خلع', 'extraction', 'جراحه')),
    ('تنظيف / جير', ('تنظيف', 'جير', 'scaling', 'تلميع')),
    ('تقويم', ('تقويم', 'ortho', 'بريكت', 'ريتينر', 'retainer')),
    ('زراعة', ('زراعه', 'زرعه', 'implant', 'دعامه', 'abutment')),
    ('تركيبات / تيجان', ('تركيب', 'طربوش', 'كراون', 'crown', 'زيركون', 'zircon', 'بورسلين', 'emax', 'ايماكس', 'كوبري', 'bridge', 'فينير', 'veneer')),
    ('طقم', ('طقم', 'denture', 'برشل')),
    ('تبييض', ('تبييض', 'bleach', 'whitening')),
    ('أشعة', ('اشعه', 'xray', 'x-ray', 'بانوراما')),
    ('أطفال', ('اطفال', 'بلبوتومي', 'pulpotomy', 'فلورايد')),
]


def procedure_categories(text) -> str:
    if text is None:
        return ''
    t = ar_norm(text).lower()
    return ' + '.join(name for name, keys in PROCEDURE_CATEGORIES if any(k in t for k in keys))


# ---------------------------------------------------------------------------------------------------------------- reading
HEADERS = {
    'name': ('الاسم',), 'phone': ('NUMBER',), 'procedure': ('الإجراء', 'الاجراء'), 'doctor': ('DR',), 'exam': ('الكشف',),
    'cash': ('CASH',), 'insta': ('INSTA \\ V.C', 'INSTA \\ V.C\\ atm', 'ATM'), 'remaining': ('الباقي',),
    'cost': ('Cost', 'Coast'), 'sales': ('السيلز',), 'expense': ('المصروفات',),
}
TOTAL_LABELS = {'Instapay \\ V.C': 'insta', 'مجموع المصروفات': 'expenses', 'total income': 'income', 'netcash': 'net'}


def read_workbook(path: str):
    wb = openpyxl.load_workbook(path, data_only=True)
    sheets = []
    for index, ws in enumerate(wb.worksheets):
        h = next((r for r in range(1, 31) if any(isinstance(c.value, str) and c.value.strip() == 'الاسم' for c in ws[r])), None)
        info = {'index': index, 'name': ws.title, 'header': h, 'rows': [], 'expenses': [], 'totals': {}, 'cell_dates': [],
                'weekday_cell': None}
        sheets.append(info)
        if h is None:
            continue
        cols: dict[str, list[int]] = collections.defaultdict(list)
        for c in ws[h]:
            if isinstance(c.value, str):
                for field, labels in HEADERS.items():
                    if c.value.strip() in labels:
                        cols[field].append(c.column)
        above = {(c.row, c.column): c.value for r in range(1, h) for c in ws[r] if c.value is not None}
        for (r, col), v in above.items():
            if isinstance(v, str) and v.strip() in TOTAL_LABELS and col > 1:
                info['totals'][TOTAL_LABELS[v.strip()]] = money(ws.cell(r, col - 1).value)[0]
            if isinstance(v, str) and v.strip() == 'اليوم':
                for dc in (1, -1):
                    w = above.get((r, col + dc))
                    if isinstance(w, str) and weekday_of(w) is not None:
                        info['weekday_cell'] = weekday_of(w)
            if isinstance(v, (dt.datetime, dt.date)):
                info['cell_dates'].append(('datetime', v.date() if isinstance(v, dt.datetime) else v))
            elif isinstance(v, str) and DATE_TEXT.search(v.translate(AR_DIGITS)):
                d, m, y = (int(x) for x in DATE_TEXT.search(v.translate(AR_DIGITS)).groups())
                info['cell_dates'].append(('text', (d, m, y + 2000 if y < 100 else y)))
        header_texts = {str(c.value).strip() for c in ws[h] if c.value is not None}
        for r in range(h + 1, ws.max_row + 1):
            raw = {}
            for field, columns in cols.items():
                if field == 'expense':
                    continue
                values = [ws.cell(r, c).value for c in columns]
                values = [v for v in values if v is not None and not (isinstance(v, str) and not v.strip())]
                raw[field] = values[0] if len(values) == 1 else (values if values else None)
            texts = {str(v).strip() for v in raw.values() if v is not None and not isinstance(v, list)}
            if texts and texts <= header_texts:
                continue  # repeated header row
            if any(v is not None for v in raw.values()):
                info['rows'].append((r, raw))
            for c in cols.get('expense', []):
                desc = ws.cell(r, c).value
                amount = ws.cell(r, c + 1).value
                if (desc is not None and str(desc).strip()) or (amount is not None and str(amount).strip()):
                    info['expenses'].append((r, desc, amount))
    return sheets


# ---------------------------------------------------------------------------------------------------------------- dates
def resolve_dates(sheets, year: int):
    """Per sheet: (date | None, method, confidence, note). Never guesses: unresolved sheets are listed for review."""
    out = {}
    for s in sheets:
        wd_name, day, month = parse_sheet_name(s['name'])
        wd = wd_name if wd_name is not None else s['weekday_cell']
        cand = safe_date(year, month, day) if day and month else None
        corroborated = False
        if cand:
            for kind, v in s['cell_dates']:
                options = [v, safe_date(v.year, v.day, v.month) if v.day <= 12 else None] if kind == 'datetime' else \
                          [safe_date(v[2], v[1], v[0])]
                corroborated |= cand in options
        if cand and wd is not None and cand.weekday() == wd:
            out[s['index']] = (cand, 'sheet name + weekday', 'high', 'also matches the date cell' if corroborated else '')
        elif cand and wd is None and corroborated:
            out[s['index']] = (cand, 'sheet name + date cell', 'high', 'no weekday written')
        else:
            out[s['index']] = (None, '', '', f'name day/month {"%s/%s" % (day, month) if cand else "unreadable"}; '
                                             f'weekday {AR_WEEKDAY_NAME[wd] if wd is not None else "none"}')
            s['_wd'] = wd
    # second pass: a sheet whose day number disagrees with its weekday → exactly one date between its resolved neighbours
    order = [s['index'] for s in sheets]
    for pos, idx in enumerate(order):
        if out[idx][0] is not None:
            continue
        s = sheets[pos]
        prev = next((out[order[p]][0] for p in range(pos - 1, -1, -1) if out[order[p]][0]), None)
        nxt = next((out[order[p]][0] for p in range(pos + 1, len(order)) if out[order[p]][0]), None)
        wd = s.get('_wd')
        if prev and nxt and wd is not None and prev < nxt:
            options = [prev + dt.timedelta(days=k) for k in range(1, (nxt - prev).days)]
            options = [d for d in options if d.weekday() == wd]
            if len(options) == 1:
                out[idx] = (options[0], 'weekday + neighbouring sheets', 'medium', out[idx][3])
    # order check
    last = None
    for idx in order:
        d = out[idx][0]
        if d and last and d < last:
            out[idx] = (d, out[idx][1], 'low', (out[idx][3] + '; ' if out[idx][3] else '') + 'earlier than the previous sheet')
        if d:
            last = d
    counts = collections.Counter(out[i][0] for i in order if out[i][0])
    for idx in order:
        d = out[idx][0]
        if d and counts[d] > 1:
            out[idx] = (d, out[idx][1], out[idx][2], (out[idx][3] + '; ' if out[idx][3] else '') + 'another sheet has the same date')
    return out


# ---------------------------------------------------------------------------------------------------------------- main build
def load_links(import_dir: str):
    links = {}
    with open(os.path.join(import_dir, 'history.csv'), encoding='utf-8-sig', newline='') as f:
        for r in csv.DictReader(f):
            links[(r['sheet'], int(r['row']))] = r['status']
    manifest = json.load(open(os.path.join(import_dir, 'manifest.json'), encoding='utf-8-sig'))
    patients = {p['key']: p for p in manifest['patients']}
    prod = {}
    results = sorted(glob.glob(os.path.join(import_dir, 'import-result-*.json')))
    for path in results:
        res = json.load(open(path, encoding='utf-8-sig'))
        if 'sslip.io' in res.get('api', '') or not res.get('api', '').startswith('https://localhost'):
            for o in res['outcomes']:
                if o.get('patientId'):
                    prod[o['key']] = (o['patientId'], o.get('patientCode') or '')
    return links, patients, prod, manifest['sourceSha256']


def build(workbook: str, import_dir: str, year: int):
    sha = hashlib.sha256(open(workbook, 'rb').read()).hexdigest()
    links, patients, prod, manifest_sha = load_links(import_dir)
    if sha != manifest_sha:
        raise SystemExit('The workbook is not the one the patient manifest was built from (sha256 differs) — re-run the analyse step.')
    sheets = read_workbook(workbook)
    dates = resolve_dates(sheets, year)

    visits, review, day_rows, expense_rows = [], [], [], []
    unlinked = 0
    for s in sheets:
        d, method, conf, note = dates[s['index']]
        sums = collections.Counter()
        for r, raw in s['rows']:
            link = links.get((s['name'], r))
            if link is None:
                unlinked += 1
                link = 'not-in-patient-analysis'
            kind, _, key = link.partition(':')
            p = patients.get(key) if kind == 'import' else None
            m = {}
            hows = {}
            issues = []
            for f in ('exam', 'cash', 'insta', 'remaining', 'cost'):
                v = raw.get(f)
                if isinstance(v, list):
                    vals = [money(x) for x in v]
                    if all(a is not None for a, _ in vals):
                        m[f] = sum((a for a, _ in vals), Decimal(0)); hows[f] = 'sum'
                    else:
                        m[f] = None; hows[f] = 'text'
                else:
                    m[f], hows[f] = money(v)
                if hows[f] == 'text':
                    issues.append(f'نص في عمود المبلغ ({f})')
                if m[f] is not None and m[f] < 0:
                    issues.append(f'مبلغ سالب ({f})')
            for f in ('exam', 'cash', 'insta'):
                if m[f] is not None:
                    sums[f] += m[f]
            paid = (m['cash'] or 0) + (m['insta'] or 0)
            if m['cost'] is not None:
                expected = m['cost'] - paid
                if m['remaining'] is None and hows['remaining'] == '':
                    check = 'ok (no remaining written)' if expected == 0 else 'remaining not written'
                    if expected != 0:
                        issues.append('الباقي غير مكتوب والمدفوع أقل من التكلفة' if expected > 0 else 'المدفوع أكبر من التكلفة')
                elif m['remaining'] is not None and m['remaining'] == expected:
                    check = 'ok'
                elif m['remaining'] is not None and m['exam'] is not None and m['remaining'] == expected - m['exam']:
                    check = 'ok (exam counted in cost)'
                else:
                    check = 'cost ≠ paid + remaining'
                    issues.append('التكلفة ≠ المدفوع + الباقي')
                row_type = 'treatment'
            elif paid:
                check, row_type = '', 'payment toward an earlier balance'
            elif m['exam'] is not None:
                check, row_type = '', 'examination only'
            else:
                check, row_type = '', 'no money'
            if d is None:
                issues.append('تاريخ اليوم غير مؤكد')
            if kind != 'import':
                issues.append({'review': 'المريض في قائمة المراجعة', 'rejected': 'صف بلا اسم',
                               'not-in-patient-analysis': 'صف غير موجود في تحليل المرضى'}.get(kind, kind))
            vis = {
                'source_sheet': s['name'], 'source_row': r, 'date': d.isoformat() if d else '', 'date_method': method,
                'date_confidence': conf, 'patient_status': kind, 'patient_key': key if kind == 'import' else '',
                'review_reason': key if kind == 'review' else '',
                'production_patient_code': prod.get(key, ('', ''))[1] if kind == 'import' else '',
                'name_original': str(raw.get('name') or ''), 'name_canonical': p['fullName'] if p else '',
                'phone_original': str(raw.get('phone') or ''), 'phone_canonical': p['phone'] if p and p.get('phone') else '',
                'procedure_original': str(raw.get('procedure') or ''), 'procedure_category_suggested': procedure_categories(raw.get('procedure')),
                'doctor_original': str(raw.get('doctor') or ''), 'doctor_key': person_key(raw.get('doctor')),
                'sales_original': str(raw.get('sales') or ''), 'sales_key': person_key(raw.get('sales')),
                **{f'{f}_original': '' if raw.get(f) is None else str(raw.get(f)) for f in ('exam', 'cash', 'insta', 'remaining', 'cost')},
                **{f: m[f] for f in ('exam', 'cash', 'insta', 'remaining', 'cost')},
                'row_type': row_type, 'row_check': check, 'issues': ' | '.join(issues),
                'classification': 'موثق تلقائيًا' if not issues else 'يحتاج مراجعة',
            }
            visits.append(vis)
            if issues:
                review.append(vis)
        t = s['totals']
        row_income = sums['cash'] + sums['exam'] + sums['insta']
        exp_sum = Decimal(0)
        for r, desc, amount in s['expenses']:
            a, how = money(amount)
            if a is not None:
                exp_sum += a
            expense_rows.append({'source_sheet': s['name'], 'source_row': r, 'date': d.isoformat() if d else '',
                                 'description': '' if desc is None else str(desc), 'amount_original': '' if amount is None else str(amount),
                                 'amount': a, 'issue': '' if a is not None else ('مبلغ غير مكتوب' if how == '' else 'المبلغ نص')})
        status = []
        if t.get('income') is not None and t['income'] != row_income:
            status.append('إجمالي الدخل ≠ مجموع الصفوف')
        if t.get('insta') is not None and t['insta'] != sums['insta']:
            status.append('إنستاباي/فيزا ≠ مجموع الصفوف')
        if t.get('expenses') is not None and t['expenses'] != exp_sum:
            status.append('المصروفات ≠ مجموع البنود')
        if None not in (t.get('income'), t.get('insta'), t.get('expenses'), t.get('net')) and \
                t['income'] - t['insta'] - t['expenses'] != t['net']:
            status.append('netcash ≠ grosscash − المصروفات')
        # Likely cause of a mismatch (a diagnosis for the reviewer — the figures themselves are never changed).
        day_visits = [x for x in visits if x['source_sheet'] == s['name']]
        text_cells = sum(1 for x in day_visits if 'نص في عمود المبلغ' in x['issues'])
        exp_missing = sum(1 for e in expense_rows if e['source_sheet'] == s['name'] and e['issue'])
        income_diff = None if t.get('income') is None else t['income'] - row_income
        expense_diff = None if t.get('expenses') is None else t['expenses'] - exp_sum
        causes = []
        if income_diff:
            causes.append(f'{text_cells} خلية مبلغ مكتوبة كنص في هذا اليوم' if text_cells else 'فرق في الدخل دون خلية نصية: إجمالي مكتوب يدويًا أو صف ناقص')
        if expense_diff:
            causes.append(f'{exp_missing} بند مصروف بلا مبلغ رقمي' if exp_missing else 'فرق في المصروفات دون بند ناقص: إجمالي مكتوب يدويًا')
        if 'netcash ≠ grosscash − المصروفات' in status:
            causes.append('خطأ حسابي في خانة netcash نفسها')
        day_rows.append({'sheet_order': s['index'] + 1, 'source_sheet': s['name'], 'date': d.isoformat() if d else '',
                         'date_method': method, 'date_confidence': conf, 'date_note': note, 'rows': len(s['rows']),
                         'rows_exam': sums['exam'], 'rows_cash': sums['cash'], 'rows_insta': sums['insta'], 'rows_income': row_income,
                         'sheet_total_income': t.get('income'), 'income_difference': income_diff,
                         'sheet_insta': t.get('insta'), 'expense_items': exp_sum, 'sheet_expenses': t.get('expenses'), 'expense_difference': expense_diff,
                         'sheet_netcash': t.get('net'), 'status': ' | '.join(status) or 'متطابق', 'likely_cause': ' | '.join(causes)})

    # ------------------------------------------------------------------ per-patient opening balances (imported patients only)
    by_patient = collections.defaultdict(list)
    for v in visits:
        if v['patient_status'] == 'import':
            by_patient[v['patient_key']].append(v)
    balances = []
    for key, rows in by_patient.items():
        rows.sort(key=lambda v: (v['date'] or '9999', next(s['index'] for s in sheets if s['name'] == v['source_sheet']), v['source_row']))
        paid_total = sum(((v['cash'] or 0) + (v['insta'] or 0) for v in rows), Decimal(0))
        exam = sum((v['exam'] or 0 for v in rows), Decimal(0))
        # (A) the sheet's own last statement: the last written / implied «الباقي», minus payment-only rows after it.
        last_i = next((i for i in range(len(rows) - 1, -1, -1) if rows[i]['cost'] is not None or rows[i]['remaining'] is not None), None)
        if last_i is None:
            statement = Decimal(0) - paid_total
            remaining_written = False
        else:
            lv = rows[last_i]
            remaining_written = lv['remaining'] is not None
            statement = lv['remaining'] if remaining_written else (lv['cost'] or 0) - (lv['cash'] or 0) - (lv['insta'] or 0)
            statement -= sum(((v['cash'] or 0) + (v['insta'] or 0) for v in rows[last_i + 1:]), Decimal(0))
        # (B) chain over every row: a Cost equal to the running balance is that balance carried forward, not new work.
        balance, charges, carried, steps = Decimal(0), Decimal(0), 0, []
        for v in rows:
            p = (v['cash'] or 0) + (v['insta'] or 0)
            if v['cost'] is not None:
                if balance > 0 and v['cost'] == balance:
                    carried += 1
                else:
                    if balance > 0:
                        steps.append('تكلفة جديدة والرصيد السابق لم يُغلق')
                    charges += v['cost']
                    balance += v['cost']
                    if balance != v['cost'] and v['remaining'] is not None and v['remaining'] == v['cost'] - p:
                        steps.append('الشيت أسقط الرصيد السابق عند التكلفة الجديدة')
            balance -= p
        problems = []
        if any('تاريخ' in v['issues'] for v in rows):
            problems.append('صف بلا تاريخ مؤكد')
        if any('نص في عمود المبلغ' in v['issues'] or 'التكلفة ≠' in v['issues'] or 'مبلغ سالب' in v['issues'] for v in rows):
            problems.append('صف بمبلغ غير واضح أو غير متطابق')
        if statement != balance:
            problems.append('طريقتا الحساب مختلفتان')
            problems.extend(sorted(set(steps)))
        if statement < 0 or balance < 0:
            problems.append('المدفوع أكبر من المستحق (رصيد دائن محتمل)')
        if problems:
            status = 'يحتاج مراجعة'
        elif statement == 0:
            status = 'لا رصيد'
        elif remaining_written:
            status = 'رصيد مؤكد (الباقي مكتوب ومتطابق)'
        else:
            status = 'رصيد محسوب (الباقي غير مكتوب)'
        balances.append({'patient_key': key, 'production_patient_code': prod.get(key, ('', ''))[1], 'name_canonical': patients[key]['fullName'],
                         'phone_canonical': patients[key].get('phone') or '', 'rows': len(rows),
                         'first_date': next((v['date'] for v in rows if v['date']), ''), 'last_date': next((v['date'] for v in reversed(rows) if v['date']), ''),
                         'charges_new_work': charges, 'rows_carrying_balance_forward': carried, 'total_paid_cash_insta': paid_total,
                         'total_exam_fees': exam, 'balance_by_last_statement': statement, 'balance_by_chain': balance,
                         'opening_balance': statement if not problems else None, 'status': status, 'problems': ' | '.join(problems)})

    return {'sha': sha, 'sheets': sheets, 'dates': dates, 'visits': visits, 'review': review, 'days': day_rows,
            'expenses': expense_rows, 'balances': balances, 'unlinked': unlinked, 'prod_linked': len(prod)}


# ---------------------------------------------------------------------------------------------------------------- writing
HEAD_FONT = Font(bold=True, color='FFFFFF')
HEAD_FILL = PatternFill('solid', fgColor='1F4E78')


def write_sheet(wb, title: str, rows: list[dict], columns: list[str] | None = None):
    ws = wb.create_sheet(title)
    ws.sheet_view.rightToLeft = True
    columns = columns or (list(rows[0].keys()) if rows else [])
    ws.append(columns)
    for c in ws[1]:
        c.font, c.fill = HEAD_FONT, HEAD_FILL
    for r in rows:
        ws.append([float(r[k]) if isinstance(r.get(k), Decimal) else r.get(k) for k in columns])
    for i, col in enumerate(columns, start=1):
        ws.column_dimensions[get_column_letter(i)].width = min(45, max(10, len(col) + 2))
    ws.freeze_panes = 'A2'
    if rows:
        ws.auto_filter.ref = ws.dimensions
    return ws


def mapping(visits, original: str, key: str, extra=None):
    groups = collections.defaultdict(lambda: collections.Counter())
    for v in visits:
        if v[original].strip():
            groups[v[key]][v[original].strip()] += 1
    rows = []
    for k, variants in sorted(groups.items(), key=lambda kv: -sum(kv[1].values())):
        rows.append({'normalised': k, 'rows': sum(variants.values()), 'variants': len(variants),
                     'spellings (count)': ' ؛ '.join(f'{t} ({n})' for t, n in variants.most_common()),
                     **({'suggested category': extra(k)} if extra else {}), 'Owner: maps to (fill in)': ''})
    return rows


def staff_mapping(visits, original: str, key: str, role: str):
    """One row per normalised label (obvious spelling variants of the SAME label already merged by person_key). Labels that merely look
    alike are only flagged («ربما نفس الشخص») — never merged — and no label is matched to an account: identities are the Owner's."""
    import difflib
    groups = collections.defaultdict(lambda: {'variants': collections.Counter(), 'dates': []})
    for v in visits:
        if v[original].strip():
            g = groups[v[key]]
            g['variants'][v[original].strip()] += 1
            if v['date']:
                g['dates'].append(v['date'])
    keys = sorted(groups, key=lambda k: -sum(groups[k]['variants'].values()))
    rows = []
    for k in keys:
        g = groups[k]
        similar = [o for o in keys if o != k and difflib.SequenceMatcher(None, k, o).ratio() >= 0.8]
        rows.append({'normalised_label': k, 'rows': sum(g['variants'].values()), 'first_date': min(g['dates'], default=''),
                     'last_date': max(g['dates'], default=''), 'spellings (count)': ' ؛ '.join(f'{t} ({n})' for t, n in g['variants'].most_common()),
                     'ربما نفس الشخص (للتأكيد فقط)': ' ؛ '.join(similar), 'role': role,
                     'Owner: الاسم الكامل المؤكد': '', 'Owner: اسم المستخدم': '', 'Owner: نفس شخص آخر؟ (اكتب التسمية)': '', 'Owner: ليس موظفًا / تجاهل': ''})
    return rows


def inside_git_repo(path: str) -> bool:
    try:
        return subprocess.run(['git', '-C', path, 'rev-parse', '--is-inside-work-tree'], capture_output=True, text=True).stdout.strip() == 'true'
    except FileNotFoundError:
        return False


def money_total(rows, key):
    return sum((r[key] for r in rows if isinstance(r.get(key), Decimal)), Decimal(0))


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('workbook'); ap.add_argument('import_dir'); ap.add_argument('--year', type=int, default=2026)
    a = ap.parse_args()
    out_dir = os.path.join(a.import_dir, 'history-clean')
    os.makedirs(out_dir, exist_ok=True)
    if inside_git_repo(out_dir):
        raise SystemExit('Refusing to write patient data inside a git repository.')
    r = build(a.workbook, a.import_dir, a.year)
    v, days, bal = r['visits'], r['days'], r['balances']

    dated_sheets = sum(1 for d in days if d['date'])
    conf = collections.Counter(d['date_confidence'] or 'unresolved' for d in days)
    st = collections.Counter(d['status'] == 'متطابق' for d in days)
    bstat = collections.Counter(b['status'] for b in bal)
    issue_counts = collections.Counter(i for x in v for i in x['issues'].split(' | ') if i)
    sum_by = lambda status, k='balance_by_last_statement': sum((b[k] for b in bal if b['status'] == status), Decimal(0))
    pos = lambda k: sum((b[k] for b in bal if b['status'] == 'يحتاج مراجعة' and b[k] > 0), Decimal(0))
    neg = lambda k: -sum((b[k] for b in bal if b['status'] == 'يحتاج مراجعة' and b[k] < 0), Decimal(0))
    lines = [
        'Daily Sheet history — cleaning & reconciliation summary (counts and totals only; no patient data)',
        f'source sha256 {r["sha"]}   generated {dt.datetime.now(dt.timezone.utc):%Y-%m-%dT%H:%M:%SZ}',
        '',
        f'sheets {len(days)}: dated {dated_sheets} (high {conf["high"]}, medium {conf["medium"]}, low {conf["low"]}), unresolved {conf["unresolved"]}',
        f'source rows {len(v)}: dated {sum(1 for x in v if x["date"])}; linked to an imported patient {sum(1 for x in v if x["patient_status"] == "import")}, '
        f'review-group patients {sum(1 for x in v if x["patient_status"] == "review")}, rejected {sum(1 for x in v if x["patient_status"] == "rejected")}, '
        f'not in patient analysis {r["unlinked"]}',
        f'production patient ids known for {r["prod_linked"]} imported patients',
        f'row types: ' + ', '.join(f'{k} {n}' for k, n in collections.Counter(x['row_type'] for x in v).most_common()),
        f'row arithmetic: ' + ', '.join(f'{k or "n/a"} {n}' for k, n in collections.Counter(x['row_check'] for x in v).most_common()),
        '',
        'money (EGP, parsed cells only):',
        f'  examination fees {money_total(v, "exam")}   cash {money_total(v, "cash")}   instapay/card {money_total(v, "insta")}',
        f'  treatment cost {money_total(v, "cost")}   written remaining {money_total(v, "remaining")}',
        f'  collected per rows (cash+insta+exam) {money_total(v, "cash") + money_total(v, "insta") + money_total(v, "exam")}'
        f'   vs sum of the sheets\' own «total income» {money_total(days, "sheet_total_income")}',
        f'  expense items {money_total(r["expenses"], "amount")}   vs sheets\' «مجموع المصروفات» {money_total(days, "sheet_expenses")}',
        f'  days whose own totals match their rows: {st[True]} of {len(days)}; mismatched-day likely causes: ' + ', '.join(
            f'{k} {n}' for k, n in collections.Counter(re.sub(r'^\d+ ', 'N ', c) for d in days for c in d['likely_cause'].split(' | ') if c).most_common()),
        f'  rows verified automatically {sum(1 for x in v if x["classification"] == "موثق تلقائيًا")}, needing review '
        f'{sum(1 for x in v if x["classification"] != "موثق تلقائيًا")}',
        f'  staff labels: {len({x["doctor_key"] for x in v if x["doctor_key"]})} doctor, {len({x["sales_key"] for x in v if x["sales_key"]})} sales '
        f'(after merging spelling variants; none matched to an account — see staff-mapping.xlsx)',
        '',
        f'patients with history {len(bal)}: ' + ', '.join(f'{k} {n}' for k, n in bstat.most_common()),
        f'  opening balances where both methods agree: written remaining {sum_by("رصيد مؤكد (الباقي مكتوب ومتطابق)")} EGP '
        f'({bstat["رصيد مؤكد (الباقي مكتوب ومتطابق)"]} patients); remaining not written but implied {sum_by("رصيد محسوب (الباقي غير مكتوب)")} EGP '
        f'({bstat["رصيد محسوب (الباقي غير مكتوب)"]} patients)',
        f'  needing review: {bstat["يحتاج مراجعة"]} patients — owing by last statement {pos("balance_by_last_statement")} / by chain '
        f'{pos("balance_by_chain")} EGP; possible credit by last statement {neg("balance_by_last_statement")} / by chain {neg("balance_by_chain")} EGP',
        '  review reasons: ' + ', '.join(f'{k} {n}' for k, n in collections.Counter(
            p for b in bal if b['status'] == 'يحتاج مراجعة' for p in b['problems'].split(' | ')).most_common()),
        '',
        f'rows needing review {len(r["review"])}; reasons:',
        *[f'  {n:5}  {k}' for k, n in issue_counts.most_common()],
    ]
    open(os.path.join(out_dir, 'clean-summary.txt'), 'w', encoding='utf-8').write('\n'.join(lines) + '\n')

    wb = openpyxl.Workbook(); wb.remove(wb.active)
    ws = wb.create_sheet('ملخص'); ws.sheet_view.rightToLeft = True
    for line in lines + ['', 'الأعمدة *_original = النص الأصلي كما في الشيت دون تعديل؛ source_sheet + source_row = موضع الصف الأصلي.',
                         'التصنيف المقترح للإجراء وربط الأطباء/السيلز بالحسابات يحتاج اعتماد المالك قبل أي استيراد مالي.']:
        ws.append([line])
    ws.column_dimensions['A'].width = 140
    write_sheet(wb, 'Visits', v)
    write_sheet(wb, 'DayTotals', days)
    write_sheet(wb, 'Expenses', r['expenses'])
    write_sheet(wb, 'PatientBalances', sorted(bal, key=lambda b: (b['status'], -b['balance_by_last_statement'])))
    write_sheet(wb, 'Doctors', mapping(v, 'doctor_original', 'doctor_key'))
    write_sheet(wb, 'Sales', mapping(v, 'sales_original', 'sales_key'))
    write_sheet(wb, 'Procedures', mapping(v, 'procedure_original', 'procedure_original', procedure_categories))
    write_sheet(wb, 'Review', r['review'])
    write_sheet(wb, 'ReviewDays', [d for d in days if d['status'] != 'متطابق' or not d['date']])
    write_sheet(wb, 'ReviewBalances', [b for b in bal if b['status'] == 'يحتاج مراجعة'])
    write_sheet(wb, 'Verified', [x for x in v if x['classification'] == 'موثق تلقائيًا'])
    cleaned = os.path.join(out_dir, 'daily-sheet-cleaned.xlsx'); wb.save(cleaned)

    wb3 = openpyxl.Workbook(); wb3.remove(wb3.active)
    ws3 = wb3.create_sheet('تعليمات'); ws3.sheet_view.rightToLeft = True
    for line in ['ربط تسميات الأطباء والسيلز في الشيت القديم بالموظفين الحقيقيين — يملؤه المالك.',
                 'الإنتاج لا يحتوي حاليًا على أي طبيب أو موظف مبيعات، لذلك لم يُربط أي اسم تلقائيًا بحساب.',
                 'التسميات المتطابقة بعد توحيد الكتابة (د. / دكتور / المسافات / الهمزات) مدمجة بالفعل في صف واحد.',
                 'عمود «ربما نفس الشخص» تنبيه فقط ولا يدمج شيئًا. لا تُنشأ أي حسابات أو عمولات من هذا الملف دون تأكيد المالك.']:
        ws3.append([line])
    ws3.column_dimensions['A'].width = 120
    write_sheet(wb3, 'Doctors', staff_mapping(v, 'doctor_original', 'doctor_key', 'DOCTOR'))
    write_sheet(wb3, 'Sales', staff_mapping(v, 'sales_original', 'sales_key', 'SALES_RECEPTION'))
    wb3.save(os.path.join(out_dir, 'staff-mapping.xlsx'))

    wb2 = openpyxl.Workbook(); wb2.remove(wb2.active)
    write_sheet(wb2, 'صفوف للمراجعة', r['review'])
    write_sheet(wb2, 'أيام للمراجعة', [d for d in days if d['status'] != 'متطابق' or not d['date']])
    write_sheet(wb2, 'أرصدة للمراجعة', [b for b in bal if b['status'] == 'يحتاج مراجعة'])
    wb2.save(os.path.join(out_dir, 'daily-sheet-review.xlsx'))

    # machine-readable copy for the staging checks
    json.dump({'sha256': r['sha'], 'visits': v, 'balances': bal, 'days': days}, open(os.path.join(out_dir, 'clean-data.json'), 'w', encoding='utf-8'),
              ensure_ascii=False, default=str)
    print('\n'.join(lines))
    print(f'\nwritten: {out_dir}')


if __name__ == '__main__':
    main()
