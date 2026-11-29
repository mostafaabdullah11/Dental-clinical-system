// Operational expenses (Owner decision 2026-11-01): category + item + amount > 0 + optional notes. `npm run test`.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { categoryOptions, expenseBody, expenseProblems } from '../src/lib/expenses.ts';

const form = { categoryId: 'cat-gas', specification: 'تعبئة غاز', amount: '300', notes: '' };

test('category, description and an amount above zero are required; notes are optional', () => {
  assert.deepEqual(expenseProblems(form), {});
  assert.deepEqual(expenseProblems({ ...form, categoryId: '' }), { categoryId: 'اختر فئة المصروف.' });
  assert.deepEqual(expenseProblems({ ...form, specification: '   ' }), { specification: 'اكتب اسم أو بيان المصروف.' });
  for (const amount of ['0', '0.00', '-50', 'abc', '10.555']) {
    assert.equal(expenseProblems({ ...form, amount }).amount, 'المبلغ رقم أكبر من صفر، بحد أقصى رقمين عشريين.', amount);
  }
  assert.equal(expenseProblems({ ...form, amount: '' }).amount, 'اكتب المبلغ.');
  assert.deepEqual(expenseProblems({ ...form, amount: '1200.5' }), {});
});

test('the request carries the exact item, a two-decimal amount and the notes (or null)', () => {
  assert.deepEqual(expenseBody({ categoryId: 'cat-1', specification: '  أكياس تعقيم 200 قطعة ', amount: '450', notes: '' }),
    { categoryId: 'cat-1', amount: '450.00', specification: 'أكياس تعقيم 200 قطعة', notes: null });
  assert.equal(expenseBody({ ...form, amount: '12.5', notes: ' عاجل ' }).amount, '12.50');
  assert.equal(expenseBody({ ...form, notes: ' عاجل ' }).notes, 'عاجل');
});

test('the Manager picks active categories; an expense filed under a retired one keeps it while being corrected', () => {
  const categories = [{ id: 'a', isActive: true }, { id: 'old', isActive: false }, { id: 'b', isActive: true }];
  assert.deepEqual(categoryOptions(categories).map((c) => c.id), ['a', 'b']);
  assert.deepEqual(categoryOptions(categories, 'old').map((c) => c.id), ['a', 'old', 'b']);
});
