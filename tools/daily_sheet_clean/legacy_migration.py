#!/usr/bin/env python3
"""Owner decision O45 — preview and apply the historical migration of the cleaned DAILY SHEET (run after clean_daily_sheet.py).

    python legacy_migration.py preview <import-output dir> --result <import-result-*.json> [--balances confirmed|confirmed+implied]
    python legacy_migration.py emit    <import-output dir> --result <import-result-*.json> [--balances ...]   (then send-batches.ps1)
    python legacy_migration.py apply   <import-output dir> --result <import-result-*.json> --api https://host --user manager \
                                       --password-file <file> [--balances ...] [--dry-run] [--insecure-localhost]

* Patient ids come from the patient-import result of the TARGET (production or a staging rehearsal): never from names.
* Eligible history rows: linked to an imported patient, dated (high / medium confidence), every money cell parsed, row arithmetic clean.
  Everything else stays in the review workbook — nothing is guessed.
* Eligible opening balances: both independent methods agree (clean_daily_sheet.py), amount > 0. `confirmed` = the written «الباقي»;
  `implied` = no «الباقي» written but Cost − paid agrees in both methods.
* apply: POST /api/manager/finance/legacy-history, batches of ≤ 800 rows / ≤ 400 balances grouped by patient, deterministic
  Idempotency-Key per batch (re-running is safe), paced under the API rate limit. Prints counts only.
Outputs (PRIVATE, next to the cleaned data): history-clean/migration-preview.xlsx, migration-preview.txt (counts and totals only),
history-clean/apply-result-<UTC>.json.
"""
from __future__ import annotations

import argparse
import collections
import datetime as dt
import http.cookiejar
import json
import os
import ssl
import sys
import time
import urllib.error
import urllib.request
import uuid
from decimal import Decimal

import openpyxl

# Run with `python -I` (isolated mode drops the script folder from sys.path): import the sibling module from THIS tool's folder only —
# never from the current directory or the private data folder.
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from clean_daily_sheet import inside_git_repo, write_sheet  # noqa: E402

NAMESPACE = uuid.UUID('6f1c1d1e-4a52-4d0e-9a5b-2f0c4b8e6a45')
ROW_TYPES = {'treatment': 'Treatment', 'payment toward an earlier balance': 'Payment', 'examination only': 'Examination', 'no money': 'NoMoney'}
CONFIRMED, IMPLIED = 'رصيد مؤكد (الباقي مكتوب ومتطابق)', 'رصيد محسوب (الباقي غير مكتوب)'


def D(v):
    return None if v in (None, '', 'None') else Decimal(str(v)).quantize(Decimal('0.01'))


def money_text(v):
    return None if v is None else f'{v:.2f}'


def plan(import_dir: str, result_path: str, balances_mode: str):
    data = json.load(open(os.path.join(import_dir, 'history-clean', 'clean-data.json'), encoding='utf-8'))
    result = json.load(open(result_path, encoding='utf-8-sig'))
    if result['sourceSha256'] != data['sha256']:
        raise SystemExit('The patient-import result belongs to another workbook (sha256 differs).')
    ids = {o['key']: o['patientId'] for o in result['outcomes'] if o.get('patientId') and o['status'] in ('created', 'already-imported', 'alreadyImported')}
    if not ids:
        ids = {o['key']: o['patientId'] for o in result['outcomes'] if o.get('patientId')}

    eligible, excluded = [], collections.Counter()
    for v in data['visits']:
        reason = None
        if v['patient_status'] != 'import':
            reason = 'المريض غير مستورد (مراجعة / بلا اسم)'
        elif v['patient_key'] not in ids:
            reason = 'لا يوجد رقم مريض في نتيجة الاستيراد'
        elif not v['date'] or v['date_confidence'] not in ('high', 'medium'):
            reason = 'تاريخ غير مؤكد'
        elif any(k in v['issues'] for k in ('نص في عمود المبلغ', 'مبلغ سالب')):
            reason = 'مبلغ مكتوب كنص أو سالب'
        elif any(k in v['issues'] for k in ('التكلفة ≠', 'الباقي غير مكتوب والمدفوع أقل', 'المدفوع أكبر من التكلفة')):
            reason = 'حساب الصف غير متطابق'
        if reason:
            excluded[reason] += 1
            continue
        eligible.append({
            'patientId': ids[v['patient_key']], 'sourceSheet': v['source_sheet'], 'sourceRow': int(v['source_row']), 'occurredOn': v['date'],
            'rowType': ROW_TYPES[v['row_type']], 'procedureText': v['procedure_original'][:500] or None, 'doctorLabel': v['doctor_original'][:100] or None,
            'salesLabel': v['sales_original'][:100] or None, 'examFee': D(v['exam']), 'cash': D(v['cash']), 'instapayCard': D(v['insta']),
            'cost': D(v['cost']), 'remaining': D(v['remaining']), '_key': v['patient_key'],
        })

    wanted = {CONFIRMED} | ({IMPLIED} if balances_mode == 'confirmed+implied' else set())
    by_patient = collections.defaultdict(list)
    for v in data['visits']:
        if v['patient_status'] == 'import':
            by_patient[v['patient_key']].append(f"{v['source_sheet']}!{v['source_row']}")
    balances, held = [], collections.Counter()
    for b in data['balances']:
        amount = D(b['opening_balance'])
        if b['status'] in (CONFIRMED, IMPLIED) and amount and amount > 0:
            if b['status'] not in wanted:
                held['رصيد محسوب غير مختار'] += 1
                continue
            if b['patient_key'] not in ids:
                held['لا يوجد رقم مريض'] += 1
                continue
            balances.append({'patientId': ids[b['patient_key']], 'amount': amount, 'asOf': b['last_date'],
                             'basis': 'WrittenRemaining' if b['status'] == CONFIRMED else 'ImpliedRemaining',
                             'sourceRefs': '; '.join(by_patient[b['patient_key']])[:2000], '_key': b['patient_key'], '_status': b['status']})
        elif b['status'] == 'يحتاج مراجعة':
            held['رصيد يحتاج مراجعة'] += 1
    return data, eligible, excluded, balances, held


def batches(eligible, balances, max_rows=800, max_balances=400):
    rows_by = collections.defaultdict(list)
    for e in eligible:
        rows_by[e['patientId']].append(e)
    bal_by = {b['patientId']: b for b in balances}
    patients = sorted(set(rows_by) | set(bal_by))
    batch = {'entries': [], 'openingBalances': []}
    for pid in patients:
        if len(batch['entries']) + len(rows_by[pid]) > max_rows or len(batch['openingBalances']) + (pid in bal_by) > max_balances:
            yield batch
            batch = {'entries': [], 'openingBalances': []}
        batch['entries'].extend(rows_by[pid])
        if pid in bal_by:
            batch['openingBalances'].append(bal_by[pid])
    if batch['entries'] or batch['openingBalances']:
        yield batch


def wire(batch, sha):
    strip = lambda d: {k: (money_text(v) if isinstance(v, Decimal) else v) for k, v in d.items() if not k.startswith('_')}
    return {'sourceSha256': sha, 'entries': [strip(e) for e in batch['entries']], 'openingBalances': [strip(b) for b in batch['openingBalances']]}


def batch_key(body) -> str:
    return str(uuid.uuid5(NAMESPACE, json.dumps(body, sort_keys=True, ensure_ascii=False)))


def preview(args):
    data, eligible, excluded, balances, held = plan(args.import_dir, args.result, args.balances)
    s = lambda rows, k: sum((r[k] for r in rows if r[k] is not None), Decimal(0))
    bb = collections.Counter(b['basis'] for b in balances)
    bt = collections.defaultdict(Decimal)
    for b in balances:
        bt[b['basis']] += b['amount']
    all_batches = list(batches(eligible, balances))
    lines = [
        'Historical migration preview (counts and totals only; no patient data)',
        f'source sha256 {data["sha256"]}   target patient ids from {os.path.basename(args.result)}   balances mode: {args.balances}',
        '',
        f'history rows: {len(data["visits"])} in the workbook → ELIGIBLE {len(eligible)}, held back {sum(excluded.values())}',
        *[f'    held: {n:5}  {k}' for k, n in excluded.most_common()],
        f'  eligible by type: ' + ', '.join(f'{k} {n}' for k, n in collections.Counter(e["rowType"] for e in eligible).most_common()),
        f'  eligible money as written (EGP): examination {s(eligible, "examFee")}, cash {s(eligible, "cash")}, instapay/card {s(eligible, "instapayCard")}, '
        f'cost {s(eligible, "cost")}, remaining {s(eligible, "remaining")}',
        f'  patients with eligible history: {len({e["patientId"] for e in eligible})}',
        '',
        f'opening balances to create (LegacyBalance charges, no Doctor share, no commission): {len(balances)} patients, '
        f'{sum((b["amount"] for b in balances), Decimal(0))} EGP',
        *[f'    {k}: {bb[k]} patients, {bt[k]} EGP' for k in sorted(bb)],
        *[f'    not created: {n:5}  {k}' for k, n in held.most_common()],
        '',
        f'reconciliation: eligible {len(eligible)} + held {sum(excluded.values())} = {len(eligible) + sum(excluded.values())} '
        f'(workbook rows {len(data["visits"])}) {"OK" if len(eligible) + sum(excluded.values()) == len(data["visits"]) else "MISMATCH"}',
        f'API batches: {len(all_batches)} (≤ 800 rows / ≤ 400 balances each, deterministic Idempotency-Key)',
        'Nothing is written to any ledger as a payment: history rows are read-only; only the listed opening balances become collectable charges.',
    ]
    out = os.path.join(args.import_dir, 'history-clean')
    open(os.path.join(out, 'migration-preview.txt'), 'w', encoding='utf-8').write('\n'.join(lines) + '\n')
    wb = openpyxl.Workbook(); wb.remove(wb.active)
    ws = wb.create_sheet('ملخص'); ws.sheet_view.rightToLeft = True
    for line in lines:
        ws.append([line])
    ws.column_dimensions['A'].width = 140
    names = {p_key: v for v in data['balances'] for p_key in [v['patient_key']]}
    write_sheet(wb, 'OpeningBalances', [{'patient_code': names[b['_key']]['production_patient_code'], 'name': names[b['_key']]['name_canonical'],
                                         'amount': b['amount'], 'as_of': b['asOf'], 'basis': b['basis'], 'source_refs': b['sourceRefs']} for b in balances])
    write_sheet(wb, 'EligibleRows', [{k: v for k, v in e.items() if k not in ('patientId',)} for e in eligible])
    wb.save(os.path.join(out, 'migration-preview.xlsx'))
    print('\n'.join(lines))


# ------------------------------------------------------------------------------------------------------------------------ apply
class Api:
    def __init__(self, base, insecure):
        self.base = base.rstrip('/')
        ctx = ssl._create_unverified_context() if insecure else ssl.create_default_context()
        self.op = urllib.request.build_opener(urllib.request.HTTPCookieProcessor(http.cookiejar.CookieJar()), urllib.request.HTTPSHandler(context=ctx))

    def call(self, method, path, body=None, headers=None):
        req = urllib.request.Request(self.base + path, method=method, data=None if body is None else json.dumps(body, ensure_ascii=False).encode())
        req.add_header('Content-Type', 'application/json')
        for k, v in (headers or {}).items():
            req.add_header(k, v)
        try:
            with self.op.open(req, timeout=120) as r:
                raw = r.read()
                return r.status, json.loads(raw) if raw else None
        except urllib.error.HTTPError as e:
            raw = e.read()
            try:
                return e.code, json.loads(raw)
            except Exception:
                return e.code, None

    def csrf(self):
        return self.call('GET', '/api/auth/csrf')[1]['token']

    def login(self, user, password):
        status, _ = self.call('POST', '/api/auth/login', {'userName': user, 'password': password}, {'X-CSRF-TOKEN': self.csrf()})
        if status != 200:
            raise SystemExit(f'login failed ({status})')


def apply(args):
    if args.insecure_localhost and not args.api.startswith('https://localhost'):
        raise SystemExit('--insecure-localhost is accepted only for a local API')
    data, eligible, excluded, balances, held = plan(args.import_dir, args.result, args.balances)
    bodies = [wire(b, data['sha256']) for b in batches(eligible, balances)]
    print(f'{len(bodies)} batches, {len(eligible)} history rows, {len(balances)} opening balances ({sum((b["amount"] for b in balances), Decimal(0))} EGP)')
    if args.dry_run:
        print('dry run: nothing sent.')
        return
    api = Api(args.api, args.insecure_localhost)
    api.login(args.user, open(args.password_file, encoding='utf-8').read().strip('\r\n'))
    totals, outcomes = collections.Counter(), []
    for i, body in enumerate(bodies, start=1):
        key = batch_key(body)
        status, res = api.call('POST', '/api/manager/finance/legacy-history', body, {'X-CSRF-TOKEN': api.csrf(), 'Idempotency-Key': key})
        outcomes.append({'batch': i, 'key': key, 'status': status, 'result': res if status == 200 else {'code': (res or {}).get('code')}})
        if status != 200:
            print(f'batch {i}: HTTP {status} {(res or {}).get("code")} — stopping (re-run continues safely)')
            break
        for k in ('entriesImported', 'entriesAlreadyPresent', 'openingBalancesImported', 'openingBalancesAlreadyPresent'):
            totals[k] += res[k]
        totals['replayed'] += res['replayed']
        time.sleep(1.0)
    path = os.path.join(args.import_dir, 'history-clean', f'apply-result-{dt.datetime.now(dt.timezone.utc):%Y%m%dT%H%M%SZ}.json')
    json.dump({'api': args.api, 'sourceSha256': data['sha256'], 'balancesMode': args.balances, 'totals': totals, 'batches': outcomes},
              open(path, 'w', encoding='utf-8'), ensure_ascii=False, default=str, indent=1)
    print(dict(totals))
    print('result:', os.path.basename(path))
    sys.exit(0 if all(o['status'] == 200 for o in outcomes) and len(outcomes) == len(bodies) else 1)


def emit(args):
    """Writes the batches (deterministic Idempotency-Key + body) for send-batches.ps1; replaces any earlier emit for this mode."""
    data, eligible, excluded, balances, held = plan(args.import_dir, args.result, args.balances)
    out = os.path.join(args.import_dir, 'history-clean', f'batches-{args.balances.replace("+", "-")}')
    os.makedirs(out, exist_ok=True)
    for old in os.listdir(out):
        os.remove(os.path.join(out, old))
    bodies = [wire(b, data['sha256']) for b in batches(eligible, balances)]
    for i, body in enumerate(bodies, start=1):
        json.dump(body, open(os.path.join(out, f'batch-{i:03}.json'), 'w', encoding='utf-8'), ensure_ascii=False)
        open(os.path.join(out, f'batch-{i:03}.key'), 'w', encoding='ascii').write(batch_key(body))
    print(f'{len(bodies)} batches written ({len(eligible)} history rows, {len(balances)} opening balances, '
          f'{sum((b["amount"] for b in balances), Decimal(0))} EGP) for target ids from {os.path.basename(args.result)}')


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('command', choices=['preview', 'emit', 'apply'])
    ap.add_argument('import_dir')
    ap.add_argument('--result', required=True)
    ap.add_argument('--balances', choices=['confirmed', 'confirmed+implied'], default='confirmed')
    ap.add_argument('--api'); ap.add_argument('--user'); ap.add_argument('--password-file')
    ap.add_argument('--dry-run', action='store_true'); ap.add_argument('--insecure-localhost', action='store_true')
    a = ap.parse_args()
    if inside_git_repo(os.path.join(a.import_dir, 'history-clean')):
        raise SystemExit('Refusing to work on patient data inside a git repository.')
    {'preview': preview, 'emit': emit, 'apply': apply}[a.command](a)


if __name__ == '__main__':
    main()
