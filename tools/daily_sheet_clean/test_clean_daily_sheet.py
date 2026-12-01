"""Synthetic tests for clean_daily_sheet.py (no clinic data). Run: python -m unittest test_clean_daily_sheet.py"""
import csv
import datetime as dt
import json
import os
import tempfile
import unittest
from decimal import Decimal

import openpyxl

import clean_daily_sheet as c


class Rules(unittest.TestCase):
    def test_weekday_is_a_whole_word(self):
        self.assertEqual(c.weekday_of('الاحد 6 سبتمبر'), 6)          # «سبتمبر» is not «سبت»
        self.assertEqual(c.weekday_of('السبت21نوفمبر'), 5)
        self.assertEqual(c.weekday_of('الاربع 11نوفمبر'), 2)
        self.assertEqual(c.weekday_of('الأربعاء'), 2)
        self.assertIsNone(c.weekday_of('سبتمبر'))

    def test_sheet_name(self):
        self.assertEqual(c.parse_sheet_name('الثلاثاء 13 يناير'), (1, 13, 1))
        self.assertEqual(c.parse_sheet_name('الاتنين16 نوفمبر'), (0, 16, 11))
        self.assertEqual(c.parse_sheet_name('الخميس ١٥ أكتوبر'), (3, 15, 10))
        self.assertEqual(c.parse_sheet_name('الاربعاء 21 اكنوبر')[2], None)  # a typo is never guessed into a month

    def test_money_never_guesses(self):
        self.assertEqual(c.money(1500), (Decimal('1500.00'), 'num'))
        self.assertEqual(c.money('١٬٥٠٠'.replace('٬', ',')), (Decimal('1500.00'), 'num'))
        self.assertEqual(c.money('500+300'), (Decimal('800.00'), 'sum'))
        self.assertEqual(c.money('خالص'), (Decimal('0.00'), 'khalas'))
        self.assertEqual(c.money('500 كشف'), (None, 'text'))
        self.assertEqual(c.money('المره الجايه'), (None, 'text'))
        self.assertEqual(c.money(None), (None, ''))

    def test_people_and_procedures(self):
        self.assertEqual(c.person_key('د. أحمد'), c.person_key('دكتور احمد'))
        self.assertEqual(c.person_key('Dr. Ahmed'), 'ahmed')
        self.assertIn('حشو', c.procedure_categories('حشوه عصب'))
        self.assertIn('علاج عصب', c.procedure_categories('حشوه عصب'))


def sheet(wb, name, rows, totals, date_cell=None):
    ws = wb.create_sheet(name)
    ws['B2'], ws['A2'] = 'اليوم', None
    ws['D2'] = 'التاريخ'
    if date_cell:
        ws['C2'] = date_cell
    for i, (label, value) in enumerate(totals.items()):
        ws.cell(3 + i, 10, label); ws.cell(3 + i, 9, value)
    header = ['المصروفات', '', 'الباقي', 'DR', 'الكشف', 'INSTA \\ V.C', 'CASH', 'الإجراء', 'Cost', 'NUMBER', 'الاسم']
    for col, label in enumerate(header, start=1):
        ws.cell(9, col, label or None)
    for i, r in enumerate(rows):
        for col, label in enumerate(header, start=1):
            if label in r:
                ws.cell(10 + i, col, r[label])
        if 'exp' in r:
            ws.cell(10 + i, 1, r['exp'][0]); ws.cell(10 + i, 2, r['exp'][1])


class EndToEnd(unittest.TestCase):
    def test_dates_balances_and_day_reconciliation(self):
        with tempfile.TemporaryDirectory() as tmp:
            wb = openpyxl.Workbook(); wb.remove(wb.active)
            # Day 1: new work 1000, paid 400, remaining 600 written; exam 100; expense 50.
            sheet(wb, 'الثلاثاء 13 يناير', [
                {'الاسم': 'مريض أ', 'NUMBER': 1000000001, 'Cost': 1000, 'CASH': 400, 'الباقي': 600, 'الكشف': 100, 'DR': 'د. س', 'exp': ('شاش', 50)},
                {'الاسم': 'مريض ب', 'NUMBER': 1000000002, 'Cost': 300, 'INSTA \\ V.C': 300},
            ], {'Instapay \\ V.C': 300, 'مجموع المصروفات': 50, 'total income': 800, 'netcash': 450})
            # Day 2 (weekday contradicts the day number → neighbours decide 14 Jan): balance carried forward 600, paid 600.
            sheet(wb, 'الاربعاء 15 يناير', [
                {'الاسم': 'مريض أ', 'NUMBER': 1000000001, 'Cost': 600, 'CASH': 600, 'الباقي': 0},
            ], {'Instapay \\ V.C': 0, 'مجموع المصروفات': 0, 'total income': 999, 'netcash': 999})
            sheet(wb, 'الخميس 15 يناير', [
                {'الاسم': 'مريض ب', 'NUMBER': 1000000002, 'Cost': 500, 'CASH': 200},
            ], {'Instapay \\ V.C': 0, 'مجموع المصروفات': 0, 'total income': 200, 'netcash': 200})
            path = os.path.join(tmp, 'book.xlsx'); wb.save(path)
            sha = c.hashlib.sha256(open(path, 'rb').read()).hexdigest()
            with open(os.path.join(tmp, 'history.csv'), 'w', encoding='utf-8', newline='') as f:
                w = csv.writer(f); w.writerow(['sheet', 'row', 'status'])
                w.writerows([['الثلاثاء 13 يناير', 10, 'import:A'], ['الثلاثاء 13 يناير', 11, 'import:B'],
                             ['الاربعاء 15 يناير', 10, 'import:A'], ['الخميس 15 يناير', 10, 'import:B']])
            json.dump({'sourceSha256': sha, 'patients': [{'key': 'A', 'fullName': 'مريض أ', 'phone': '01000000001'},
                                                         {'key': 'B', 'fullName': 'مريض ب', 'phone': '01000000002'}]},
                      open(os.path.join(tmp, 'manifest.json'), 'w', encoding='utf-8'))
            r = c.build(path, tmp, 2026)

            days = {d['source_sheet']: d for d in r['days']}
            self.assertEqual(days['الثلاثاء 13 يناير']['date'], '2026-01-13')
            self.assertEqual(days['الثلاثاء 13 يناير']['date_confidence'], 'high')
            self.assertEqual(days['الاربعاء 15 يناير']['date'], '2026-01-14')
            self.assertEqual(days['الاربعاء 15 يناير']['date_confidence'], 'medium')
            self.assertEqual(days['الثلاثاء 13 يناير']['status'], 'متطابق')
            self.assertIn('إجمالي الدخل', days['الاربعاء 15 يناير']['status'])  # 999 ≠ 600: reported, never corrected
            self.assertEqual(r['expenses'][0]['amount'], Decimal('50.00'))

            bal = {b['patient_key']: b for b in r['balances']}
            self.assertEqual(bal['A']['status'], 'لا رصيد')                 # 600 carried forward then paid
            self.assertEqual(bal['A']['rows_carrying_balance_forward'], 1)
            self.assertEqual(bal['A']['charges_new_work'], Decimal('1000.00'))
            # B: 300 paid in full, then new work 500 paid 200, remaining not written → implied 300, both methods agree.
            self.assertEqual(bal['B']['opening_balance'], Decimal('300.00'))
            self.assertEqual(bal['B']['status'], 'رصيد محسوب (الباقي غير مكتوب)')
            self.assertTrue(all(v['source_row'] for v in r['visits']))


if __name__ == '__main__':
    unittest.main()
