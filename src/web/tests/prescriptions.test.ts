// «روشتة العلاج» — the one-row, category-first builder and the guided treatment steps (Owner decisions 2026-11-01). `npm run test`.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import type { CatalogProduct, PrescriptionCatalog, ProcedureType } from '../src/api/task3.ts';
import * as rx from '../src/lib/prescriptions.ts';
import {
  ALL, PEDIATRIC, categoryOptions, ltr, doseChoices, drugChoices, drugOptions, existingMedicine, formLabels, instructionChoices, isLocalCode, itemCells,
  medicineCategoryOptions, newMedicineBody, newMedicineProblem, presetFor, rowDefaults, rowItem, strengthOptions, withCurrent,
} from '../src/lib/prescriptions.ts';
import { fitSelection } from '../src/lib/procedures.ts';

const augmentin: CatalogProduct = {
  code: 'augmentin-tab', brand: 'Augmentin', generic: 'Amoxicillin + Clavulanic acid', manufacturer: 'GSK', category: 'antibiotic', form: 'Tablet', pediatric: false,
  variants: [{ strength: '625 mg', displayName: 'Augmentin 625 mg' }, { strength: '1 g', displayName: 'Augmentin 1 g' }],
  defaultDose: 'قرص واحد', defaultFrequency: 'كل 12 ساعة', defaultDuration: '7 أيام', suggestedInstructions: ['بعد الأكل', 'إكمال الجرعة كاملة حتى لو تحسّنت الأعراض'], local: false,
};
const augmentinSusp: CatalogProduct = {
  code: 'augmentin-susp', brand: 'Augmentin', generic: 'Amoxicillin + Clavulanic acid', manufacturer: 'GSK', category: 'antibiotic', form: 'Suspension', pediatric: true,
  variants: [{ strength: '457 mg / 5 ml', displayName: 'Augmentin 457 mg / 5 ml' }],
  defaultDose: '5 مل', defaultFrequency: 'كل 12 ساعة', defaultDuration: '7 أيام', suggestedInstructions: ['رجّ الزجاجة قبل الاستخدام'], local: false,
};
const flagyl: CatalogProduct = {
  code: 'flagyl-tab', brand: 'Flagyl', generic: 'Metronidazole', manufacturer: 'Sanofi', category: 'antibiotic', form: 'Tablet', pediatric: false,
  variants: [{ strength: '500 mg', displayName: 'Flagyl 500 mg' }], defaultDose: 'قرص واحد', defaultFrequency: 'كل 8 ساعات', defaultDuration: '7 أيام',
  suggestedInstructions: ['بعد الأكل'], local: false,
};
const brufen: CatalogProduct = {
  code: 'brufen-tab', brand: 'Brufen', generic: 'Ibuprofen', manufacturer: 'Abbott', category: 'analgesic', form: 'Tablet', pediatric: false,
  variants: [{ strength: '400 mg', displayName: 'Brufen 400 mg' }, { strength: '600 mg', displayName: 'Brufen 600 mg' }],
  defaultDose: 'قرص واحد', defaultFrequency: '3 مرات يومياً', defaultDuration: '3 أيام', suggestedInstructions: ['بعد الأكل'], local: false,
};
const hexitol: CatalogProduct = {
  code: 'hexitol-mw', brand: 'Hexitol', generic: 'Chlorhexidine gluconate', manufacturer: 'Arab Drug Company (ADCO)', category: 'mouthwash', form: 'Mouthwash',
  pediatric: false, variants: [{ strength: '0.125%', displayName: 'Hexitol 0.125%' }], defaultDose: '15 مل', defaultFrequency: 'مرتين يومياً', defaultDuration: '7 أيام',
  suggestedInstructions: ['مضمضة لمدة 30 ثانية دون بلع'], local: false,
};
const alphintern: CatalogProduct = {
  code: 'alphintern-tab', brand: 'Alphintern', generic: 'Chymotrypsin + Trypsin', manufacturer: 'Amoun', category: 'postop', form: 'Tablet', pediatric: false,
  variants: [{ strength: '', displayName: 'Alphintern' }], defaultDose: 'قرصان', defaultFrequency: '3 مرات يومياً', defaultDuration: '5 أيام',
  suggestedInstructions: ['قبل الأكل بنصف ساعة'], local: false,
};
/** A medicine the clinic added through «إضافة علاج غير موجود». */
const tantum: CatalogProduct = {
  code: 'local:0193a0b1c2d34e5f8a9b0c1d2e3f4a5b', brand: 'Tantum Verde', generic: '', manufacturer: '', category: 'mouthwash', form: 'Mouthwash', pediatric: false,
  variants: [{ strength: '0.15%', displayName: 'Tantum Verde 0.15%' }], defaultDose: '', defaultFrequency: '', defaultDuration: '', suggestedInstructions: [],
  local: true,
};
const catalog: PrescriptionCatalog = {
  categories: [
    { code: 'analgesic', label: 'مسكنات ومضادات التهاب' }, { code: 'antibiotic', label: 'مضادات حيوية' }, { code: 'mouthwash', label: 'غسول الفم والمطهرات' },
    { code: 'postop', label: 'بعد الخلع والجراحة' },
  ],
  products: [brufen, augmentin, augmentinSusp, flagyl, hexitol, alphintern, tantum],
  choices: {
    dosesByForm: { Tablet: ['نصف قرص', 'قرص واحد', 'قرصان'], Suspension: ['2.5 مل', '5 مل'], Mouthwash: ['10 مل', '15 مل'] },
    frequencies: ['مرة يومياً', 'مرتين يومياً', '3 مرات يومياً', '4 مرات يومياً', 'كل 8 ساعات', 'كل 12 ساعة', 'عند اللزوم'],
    durations: ['يوم واحد', '3 أيام', '5 أيام', '7 أيام', '10 أيام', '14 يوماً'],
    instructions: ['بعد الأكل', 'قبل الأكل', 'مع الأكل', 'عند اللزوم', 'مضمضة', 'استعمال موضعي'],
    instructionsByForm: {
      Tablet: ['بعد الأكل', 'قبل الأكل', 'مع الأكل', 'عند اللزوم'],
      Suspension: ['بعد الأكل', 'قبل الأكل', 'رجّ الزجاجة قبل الاستخدام'],
      Mouthwash: ['مضمضة', 'مضمضة لمدة 30 ثانية دون بلع'],
      Gel: ['استعمال موضعي', 'عند اللزوم'],
    },
  },
};

test('box 1 is the category: the catalog uses, then «أدوية الأطفال» and «الكل»', () => {
  const options = categoryOptions(catalog);
  assert.deepEqual(options.map((c) => c.label), ['مسكنات ومضادات التهاب', 'مضادات حيوية', 'غسول الفم والمطهرات', 'بعد الخلع والجراحة', 'أدوية الأطفال', 'الكل']);
  assert.deepEqual(options.slice(-2).map((c) => c.code), [PEDIATRIC, ALL]);
});

test('box 2 lists the drugs of the chosen category only, by name — never by company', () => {
  assert.deepEqual(drugOptions(catalog, ''), []); // nothing before a category is chosen
  assert.deepEqual(drugOptions(catalog, 'antibiotic'), ['Augmentin', 'Flagyl']); // one entry per drug, whatever its forms
  assert.deepEqual(drugOptions(catalog, 'analgesic'), ['Brufen']);
  assert.deepEqual(drugOptions(catalog, PEDIATRIC), ['Augmentin']);
  assert.deepEqual(drugOptions(catalog, ALL), ['Brufen', 'Augmentin', 'Flagyl', 'Hexitol', 'Alphintern', 'Tantum Verde']);
  const companies = new Set(catalog.products.map((p) => p.manufacturer));
  for (const category of [ALL, PEDIATRIC, ...catalog.categories.map((c) => c.code)]) {
    assert.ok(drugOptions(catalog, category).every((d) => !companies.has(d)), category);
  }
  assert.equal('manufacturers' in rx, false); // the company step is gone from the builder
});

test('box 3 offers only the valid strengths / forms of the chosen drug', () => {
  assert.deepEqual(strengthOptions(catalog, 'antibiotic', 'Augmentin').map((s) => s.label),
    [`${ltr('625 mg')} — أقراص`, `${ltr('1 g')} — أقراص`, `${ltr('457 mg / 5 ml')} — معلّق`]);
  assert.deepEqual(strengthOptions(catalog, PEDIATRIC, 'Augmentin').map((s) => s.label), [`${ltr('457 mg / 5 ml')} — معلّق`]); // children's forms only
  assert.equal(ltr('400 mg'), '⁦400 mg⁩'); // the strength keeps its reading order inside the Arabic option
  assert.deepEqual(strengthOptions(catalog, 'postop', 'Alphintern').map((s) => s.label), ['أقراص']);
  assert.deepEqual(strengthOptions(catalog, 'analgesic', 'Augmentin'), []);
  const keys = strengthOptions(catalog, ALL, 'Augmentin').map((s) => s.key);
  assert.equal(new Set(keys).size, keys.length);
});

test('choosing the drug preselects its own regimen; every box is a fixed list of choices', () => {
  assert.deepEqual(rowDefaults(augmentin), { frequency: 'كل 12 ساعة', duration: '7 أيام', dose: 'قرص واحد', instruction: 'بعد الأكل' });
  assert.ok(catalog.choices.frequencies.includes('مرتين يومياً') && catalog.choices.frequencies.includes('عند اللزوم'));
  assert.ok(catalog.choices.durations.includes('5 أيام'));
  // الكمية follows the form and always includes the drug's default.
  assert.deepEqual(doseChoices(catalog, augmentinSusp), ['2.5 مل', '5 مل']);
  assert.deepEqual(doseChoices(catalog, hexitol), ['10 مل', '15 مل']);
  assert.deepEqual(doseChoices(catalog, alphintern), ['نصف قرص', 'قرص واحد', 'قرصان']);
  assert.deepEqual(doseChoices(catalog, { ...hexitol, defaultDose: '20 مل' }), ['20 مل', '10 مل', '15 مل']);
  // التعليمات suit the form: the drug's own first, never «بعد الأكل» for a rinse.
  assert.deepEqual(instructionChoices(catalog, hexitol), ['مضمضة لمدة 30 ثانية دون بلع', 'مضمضة']);
  assert.deepEqual(instructionChoices(catalog, augmentin), ['بعد الأكل', 'إكمال الجرعة كاملة حتى لو تحسّنت الأعراض', 'قبل الأكل', 'مع الأكل', 'عند اللزوم']);
  // An older saved value stays visible in its box.
  assert.deepEqual(withCurrent(['a', 'b'], 'z'), ['z', 'a', 'b']);
  assert.deepEqual(withCurrent(['a', 'b'], 'a'), ['a', 'b']);
});

test('«إضافة» stores the exact catalog name and code with the chosen frequency, duration, quantity and instruction', () => {
  const option = strengthOptions(catalog, 'antibiotic', 'Augmentin').find((s) => s.strength === '1 g')!;
  const item = rowItem(option, { frequency: 'مرتين يومياً', duration: '5 أيام', dose: 'قرص واحد', instruction: 'بعد الأكل' });
  assert.deepEqual(item, {
    id: null, medicationName: 'Augmentin 1 g', dosage: 'قرص واحد', frequency: 'مرتين يومياً', duration: '5 أيام', instructions: 'بعد الأكل', catalogCode: 'augmentin-tab',
  });
  assert.deepEqual(itemCells(item), ['مرتين يومياً', '5 أيام', 'قرص واحد', 'بعد الأكل']);
  const noInstruction = rowItem(strengthOptions(catalog, 'postop', 'Alphintern')[0]!, { ...rowDefaults(alphintern), instruction: '' });
  assert.equal(noInstruction.medicationName, 'Alphintern');
  assert.equal(noInstruction.instructions, null);
});

test('a clinic-added medicine is listed in its category like any other, marked «مضاف محلياً»', () => {
  assert.deepEqual(drugOptions(catalog, 'mouthwash'), ['Hexitol', 'Tantum Verde']);
  assert.deepEqual(drugChoices(catalog, 'mouthwash').map((d) => d.label), ['Hexitol', `${ltr('Tantum Verde')} — مضاف محلياً`]);
  assert.deepEqual(strengthOptions(catalog, 'mouthwash', 'Tantum Verde').map((o) => o.label), [`${ltr('0.15%')} — غسول فم (مضاف محلياً)`]);
  // Chosen and added like a built-in medicine: its local code and exact name, this prescription's regimen.
  const item = rowItem(strengthOptions(catalog, 'mouthwash', 'Tantum Verde')[0]!, { frequency: '3 مرات يومياً', duration: '7 أيام', dose: '15 مل', instruction: 'مضمضة' });
  assert.equal(item.medicationName, 'Tantum Verde 0.15%');
  assert.ok(isLocalCode(item.catalogCode));
  assert.equal(isLocalCode('augmentin-tab'), false);
  assert.equal(isLocalCode(null), false);
});

test('«إضافة علاج غير موجود» needs category, name and strength; the categories include «أدوية الأطفال» but not «الكل»', () => {
  const options = medicineCategoryOptions(catalog).map((c) => c.code);
  assert.ok(options.includes(PEDIATRIC) && !options.includes(ALL));
  assert.equal(newMedicineProblem({ category: '', name: 'X', form: 'Tablet', strength: '1 g' }), 'اختر فئة الدواء.');
  assert.equal(newMedicineProblem({ category: 'analgesic', name: '  ', form: 'Tablet', strength: '1 g' }), 'اكتب اسم الدواء.');
  assert.equal(newMedicineProblem({ category: 'analgesic', name: 'X', form: 'Tablet', strength: ' ' }), 'اكتب الجرعة / التركيز.');
  assert.equal(newMedicineProblem({ category: 'analgesic', name: 'X', form: 'Tablet', strength: '1 g' }), null);
  assert.deepEqual(newMedicineBody({ category: 'analgesic', name: '  Solpadeine   Max ', form: 'Tablet', strength: ' 500  mg ' }),
    { category: 'analgesic', name: 'Solpadeine Max', form: 'Tablet', strength: '500 mg' });
});

test('a medicine that is already listed is found instead of being added twice (same rule as the server)', () => {
  assert.equal(existingMedicine(catalog, { category: 'antibiotic', name: ' augmentin ', form: 'Tablet', strength: '1g' })?.code, 'augmentin-tab');
  assert.equal(existingMedicine(catalog, { category: 'postop', name: 'TANTUM  verde', form: 'Mouthwash', strength: '0.15 %' })?.code, tantum.code);
  assert.equal(existingMedicine(catalog, { category: 'antibiotic', name: 'Augmentin', form: 'Capsule', strength: '1 g' }), null); // another form
  assert.equal(existingMedicine(catalog, { category: 'antibiotic', name: 'Augmentin', form: 'Tablet', strength: '2 g' }), null); // another strength
});

test('after it is added, the row opens on the new medicine: category, drug and strength chosen', () => {
  const start = presetFor(tantum);
  assert.equal(start.category, 'mouthwash');
  assert.equal(start.drug, 'Tantum Verde');
  assert.ok(drugOptions(catalog, start.category).includes(start.drug));
  assert.deepEqual(strengthOptions(catalog, start.category, start.drug).map((o) => o.key), [start.strengthKey]);
  assert.deepEqual(start.row, { frequency: '', duration: '', dose: '', instruction: '' }); // this prescription's regimen is chosen next
  assert.equal(presetFor(augmentin).strengthKey, 'augmentin-tab|625 mg');
});

test('every pharmaceutical form has an Arabic label', () => {
  for (const label of Object.values(formLabels)) {
    assert.match(label, /[؀-ۿ]/);
  }
});

test('the tooth / area chosen first survives the procedure choice, trimmed to its rule', () => {
  const type = (teeth: ProcedureType['optionDefinition']['teeth']): ProcedureType => ({ code: 'X', name: 'X', category: 'X', labModel: 'General', optionDefinition: { teeth, fields: [] } });
  assert.deepEqual(fitSelection(type('single'), ['16', '17'], 'الفك العلوي'), { teeth: ['16'], area: '' });
  assert.deepEqual(fitSelection(type('required'), ['16', '17'], 'الفك العلوي'), { teeth: ['16', '17'], area: '' });
  assert.deepEqual(fitSelection(type('optional'), ['16'], 'الفك العلوي'), { teeth: ['16'], area: 'الفك العلوي' });
  assert.deepEqual(fitSelection(type('none'), ['16'], 'الفك العلوي'), { teeth: [], area: '' });
});
