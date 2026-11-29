// «روشتة العلاج» — the structured, one-row prescription entry (Owner decisions 2026-11-01), as pure functions so they are
// unit-tested. The catalog comes from the API (which validates every catalog item); the Doctor picks: category → drug → strength /
// form → times per day → duration → quantity → instructions → add. Companies stay catalog metadata only: there is no company step.
// A catalog item stores the variant's exact display name and the product code. A medicine that is not listed is added once to the
// clinic's own catalog («إضافة علاج غير موجود»: category, name, form, strength) and is then chosen like any other medicine.
import type { CatalogProduct, MedicationForm, PrescriptionCatalog } from '../api/task3';

export const formLabels: Record<MedicationForm, string> = {
  Tablet: 'أقراص',
  Capsule: 'كبسولات',
  Syrup: 'شراب',
  Suspension: 'معلّق',
  Mouthwash: 'غسول فم',
  Gel: 'جل',
  Paste: 'معجون فموي',
};

/**
 * Latin text (a strength such as «400 mg», a brand) kept in its own reading order inside an Arabic dropdown option, where markup
 * cannot isolate it: Unicode left-to-right isolate … pop isolate.
 */
export function ltr(text: string): string {
  return `⁦${text}⁩`;
}

/** Pseudo-categories of the first box: children's medicines (the catalog's pediatric flag) and everything. */
export const PEDIATRIC = 'pediatric';
export const ALL = 'all';

/** Codes of the medicines the clinic added (server: `local:{id}`). */
export const LOCAL_PREFIX = 'local:';

export function isLocalCode(code: string | null | undefined): boolean {
  return Boolean(code?.startsWith(LOCAL_PREFIX));
}

/** The item the API saves (MedicationItemInput). */
export interface DraftItem {
  id: string | null;
  medicationName: string;
  dosage: string | null;
  frequency: string | null;
  duration: string | null;
  instructions: string | null;
  catalogCode: string | null;
}

export interface Selection {
  dose: string;
  frequency: string;
  duration: string;
  instructions: string[];
}

/** The choices of one row after the drug is chosen; `dose` is «الكمية» (amount per dose, stored in the existing dosage field). */
export interface RowChoice {
  frequency: string;
  duration: string;
  dose: string;
  instruction: string;
}

/** One strength / form of a drug (box 3); `key` is unique within the drug. */
export interface StrengthOption {
  key: string;
  label: string;
  product: CatalogProduct;
  strength: string;
}

/** Box 1: the catalog's categories, then «أدوية الأطفال» and «الكل». */
export function categoryOptions(catalog: PrescriptionCatalog): { code: string; label: string }[] {
  return [...catalog.categories, { code: PEDIATRIC, label: 'أدوية الأطفال' }, { code: ALL, label: 'الكل' }];
}

function inCategory(product: CatalogProduct, category: string): boolean {
  return category === ALL || (category === PEDIATRIC ? product.pediatric : product.category === category);
}

/** Box 2: the drugs (brand names, no company) of the chosen category, in catalog order; none before a category is chosen. */
export function drugOptions(catalog: PrescriptionCatalog, category: string): string[] {
  return category ? [...new Set(catalog.products.filter((p) => inCategory(p, category)).map((p) => p.brand))] : [];
}

/** Box 2 as shown: a drug that exists only as a clinic addition is marked «مضاف محلياً». */
export function drugChoices(catalog: PrescriptionCatalog, category: string): { value: string; label: string }[] {
  return drugOptions(catalog, category).map((brand) => {
    const local = catalog.products.filter((p) => p.brand === brand && inCategory(p, category)).every((p) => p.local);
    return { value: brand, label: local ? `${ltr(brand)} — مضاف محلياً` : brand };
  });
}

/** Box 3: every strength / form of the chosen drug within the category (e.g. Augmentin: 625 mg, 1 g tablets; 457 mg / 5 ml suspension). */
export function strengthOptions(catalog: PrescriptionCatalog, category: string, brand: string): StrengthOption[] {
  return catalog.products
    .filter((p) => p.brand === brand && inCategory(p, category))
    .flatMap((p) => p.variants.map((v) => ({
      key: `${p.code}|${v.strength}`,
      label: (v.strength ? `${ltr(v.strength)} — ${formLabels[p.form]}` : formLabels[p.form]) + (p.local ? ' (مضاف محلياً)' : ''),
      product: p,
      strength: v.strength,
    })));
}

/** The drug's own defaults, so the usual case is: category, drug, «إضافة». */
export function rowDefaults(product: CatalogProduct): RowChoice {
  return { frequency: product.defaultFrequency, duration: product.defaultDuration, dose: product.defaultDose, instruction: product.suggestedInstructions[0] ?? '' };
}

/** A list that always contains the current value (an older or default value stays selectable and visible). */
export function withCurrent(list: string[], value: string | null | undefined): string[] {
  return value && !list.includes(value) ? [value, ...list] : list;
}

/** Box 6 «الكمية»: the amounts that suit the form (tablets, capsules, ml, a thin layer), always including the drug's default. */
export function doseChoices(catalog: PrescriptionCatalog, product: CatalogProduct): string[] {
  return withCurrent(catalog.choices.dosesByForm[product.form] ?? [], product.defaultDose);
}

/** Box 7: the drug's own instructions first, then those that suit its form (oral / rinse / topical). */
export function instructionChoices(catalog: PrescriptionCatalog, product: CatalogProduct): string[] {
  return [...new Set([...product.suggestedInstructions, ...(catalog.choices.instructionsByForm[product.form] ?? [])])];
}

/** The product's own defaults as a multi-instruction selection. */
export function defaultSelection(product: CatalogProduct): Selection {
  return { dose: product.defaultDose, frequency: product.defaultFrequency, duration: product.defaultDuration, instructions: product.suggestedInstructions.slice(0, 1) };
}

export function catalogItem(product: CatalogProduct, strength: string, selection: Selection): DraftItem {
  const variant = product.variants.find((v) => v.strength === strength) ?? product.variants[0]!;
  return {
    id: null,
    medicationName: variant.displayName,
    dosage: selection.dose || null,
    frequency: selection.frequency || null,
    duration: selection.duration || null,
    instructions: selection.instructions.length ? selection.instructions.join('، ') : null,
    catalogCode: product.code,
  };
}

const asSelection = (row: RowChoice): Selection => ({ dose: row.dose, frequency: row.frequency, duration: row.duration, instructions: row.instruction ? [row.instruction] : [] });

/** «إضافة» on the row: the variant's exact catalog name and code with the chosen regimen. */
export function rowItem(option: StrengthOption, row: RowChoice): DraftItem {
  return catalogItem(option.product, option.strength, asSelection(row));
}

// ---------- «إضافة علاج غير موجود»: a reusable clinic medicine ----------

export interface NewMedicine {
  category: string;
  name: string;
  form: MedicationForm;
  strength: string;
}

/** The categories a clinic medicine can be filed under: the catalog's, and «أدوية الأطفال». */
export function medicineCategoryOptions(catalog: PrescriptionCatalog): { code: string; label: string }[] {
  return [...catalog.categories, { code: PEDIATRIC, label: 'أدوية الأطفال' }];
}

const collapse = (text: string) => text.trim().replace(/\s+/g, ' ');

/** Same rule as the server: form + name (case and spaces ignored) + strength (spaces ignored) identify one medicine. */
function medicineKey(form: string, name: string, strength: string): string {
  return `${form}|${collapse(name).toLowerCase()}|${collapse(strength).toLowerCase().replace(/ /g, '')}`;
}

/** The listed medicine a new entry would duplicate (built-in or clinic-added), so the Doctor picks it instead of adding it again. */
export function existingMedicine(catalog: PrescriptionCatalog, medicine: NewMedicine): CatalogProduct | null {
  const key = medicineKey(medicine.form, medicine.name, medicine.strength);
  return catalog.products.find((p) => p.variants.some((v) => medicineKey(p.form, p.brand, v.strength) === key)) ?? null;
}

/** What is still missing before a clinic medicine can be saved (all four boxes are required), or null. */
export function newMedicineProblem(medicine: NewMedicine): string | null {
  if (!medicine.category) {
    return 'اختر فئة الدواء.';
  }
  if (!collapse(medicine.name)) {
    return 'اكتب اسم الدواء.';
  }
  if (!collapse(medicine.strength)) {
    return 'اكتب الجرعة / التركيز.';
  }
  return null;
}

/** The request body of POST /api/doctor/prescription-catalog/medicines (trimmed, single-spaced). */
export function newMedicineBody(medicine: NewMedicine): NewMedicine {
  return { category: medicine.category, name: collapse(medicine.name), form: medicine.form, strength: collapse(medicine.strength) };
}

/** After a medicine is added (or found already listed), the row opens on it: its category, drug and strength are chosen. */
export function presetFor(product: CatalogProduct): { category: string; drug: string; strengthKey: string; row: RowChoice } {
  const strength = product.variants[0]?.strength ?? '';
  return { category: product.category, drug: product.brand, strengthKey: `${product.code}|${strength}`, row: rowDefaults(product) };
}

/** One readable line for the review: «قرص واحد — 3 مرات يومياً — 5 أيام». */
export function itemLine(item: { dosage: string | null; frequency: string | null; duration: string | null }): string {
  return [item.dosage, item.frequency, item.duration].filter(Boolean).join(' — ');
}

/** The compact cells of an added medicine, in row order: times per day | duration | quantity | instructions. */
export function itemCells(item: { dosage: string | null; frequency: string | null; duration: string | null; instructions: string | null }): string[] {
  return [item.frequency, item.duration, item.dosage, item.instructions].filter((x): x is string => Boolean(x));
}
