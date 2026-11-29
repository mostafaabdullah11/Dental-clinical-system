// The Doctor's treatment model on top of the existing catalog (FR-CLN-003). The catalog's option_definition stays the single
// source of the fields and their rules; this module only arranges it for the UI (groups, which panels apply, tooth chart, next-visit
// suggestions). Nothing here is persisted and no clinical interval is ever implied.
import type { OptionField, ProcedureType } from '../api/task3';

export interface ProcedureGroup {
  key: string;
  label: string;
  codes: string[];
}

/** The Owner's treatment groups, in the Doctor's order. A catalog code not listed here falls into «أخرى». */
export const procedureGroups: ProcedureGroup[] = [
  { key: 'endo', label: 'علاج العصب', codes: ['RootCanal'] },
  { key: 'filling', label: 'الحشو', codes: ['Filling'] },
  { key: 'extraction', label: 'الخلع', codes: ['Extraction'] },
  {
    key: 'pediatric',
    label: 'أطفال',
    codes: ['PediatricPulpotomy', 'PediatricPulpectomy', 'PediatricSpaceMaintainer', 'PediatricStainlessSteelCrown', 'PediatricExtraction',
      'PediatricZirconCrown', 'PediatricOther'],
  },
  { key: 'implant', label: 'زراعة', codes: ['Implant'] },
  { key: 'fixed', label: 'تركيبات ثابتة', codes: ['FixedProsthetics'] },
  { key: 'removable', label: 'تركيبات متحركة', codes: ['RemovableProsthetics'] },
  { key: 'cleaning', label: 'تنظيف وتجميل', codes: ['ScalingCleaning', 'DeepCleaning', 'Polishing', 'LaserBleaching'] },
  { key: 'ortho', label: 'تقويم', codes: ['Orthodontics'] },
  { key: 'other', label: 'أخرى', codes: ['Other'] },
];

/**
 * A «أطفال» procedure already names the treatment, so the generic optional «التفاصيل» text is not asked (Owner decision 2026-11-01).
 * Only «Other» keeps the catalog's required field — what was done — shown as «اسم الإجراء».
 */
const hiddenPediatricFields = ['details'];

/** The label of a catalog field in the Doctor's form, when the procedure gives it a more precise name than the generic one. */
export function fieldLabel(code: string, field: string): string | null {
  return code === 'PediatricOther' && field === 'name' ? 'اسم الإجراء' : null;
}

export function groupOf(code: string): ProcedureGroup {
  return procedureGroups.find((g) => g.codes.includes(code)) ?? procedureGroups[procedureGroups.length - 1]!;
}

/** Owner decision 2026-10-31: installment months for Fixed and Removable Prosthetics only. */
export const installmentProcedures = ['FixedProsthetics', 'RemovableProsthetics'];

/** Cases that usually span several Visits (the case journey is shown; Visit ≠ Case). */
export const multiVisitProcedures = ['RootCanal', 'Implant', 'FixedProsthetics', 'RemovableProsthetics', 'Orthodontics'];

export interface ProcedureForm {
  /** none | optional | single | required (from the catalog). */
  teeth: ProcedureType['optionDefinition']['teeth'];
  /** Area / arch / whole mouth instead of a tooth, when the catalog does not require a tooth. */
  allowArea: boolean;
  /** Root canal steps + canal lengths after the work item exists. */
  rootCanal: boolean;
  /** Implant details (bone graft, membrane, procedure date, healing). */
  implant: boolean;
  /** Initial Fixed Lab amount (internal cost, required before finalization). */
  fixedLab: boolean;
  /** Prosthetic installment months (patient-facing plan). */
  installmentMonths: boolean;
  /** Orthodontics is created through its own case form (gross, deposit, months). */
  ortho: boolean;
}

export function procedureForm(type: ProcedureType): ProcedureForm {
  const teeth = type.optionDefinition.teeth;
  return {
    teeth,
    allowArea: teeth === 'optional' && type.optionDefinition.area !== 'none',
    rootCanal: type.code === 'RootCanal',
    implant: type.code === 'Implant',
    fixedLab: type.labModel === 'Fixed',
    installmentMonths: installmentProcedures.includes(type.code),
    ortho: type.code === 'Orthodontics',
  };
}

/** A catalog condition: the named field equals a value, or (a multi-value field) contains it. */
function holds(condition: NonNullable<OptionField['allowedWhen']>, values: Record<string, string>): boolean {
  const entered = values[condition.field] ?? '';
  return condition.contains !== undefined ? entered.split(',').includes(condition.contains) : entered === condition.equals;
}

/** The option fields to show now: a field with allowedWhen appears only once its condition holds. */
export function visibleFields(type: ProcedureType, values: Record<string, string>): OptionField[] {
  return type.optionDefinition.fields.filter((f) => !f.allowedWhen || holds(f.allowedWhen, values));
}

/**
 * The Doctor-facing name of the internal cost of a Fixed-Lab procedure. Owner decision 2026-11-21: «مصاريف معمل» for Fixed and Removable
 * Prosthetics, «مصاريف زراعة» for an Implant (entered as three parts). The label only: the amount is the same Fixed Lab cost as before.
 */
export function costLabel(code: string): string {
  return code === 'Implant' ? 'مصاريف زراعة' : 'مصاريف معمل';
}

/** What the procedure picker of a group is called («نوع التنظيف» for cleaning and cosmetic, otherwise «الإجراء»). */
export function subtypeLabel(groupKey: string): string {
  return groupKey === 'cleaning' ? 'نوع التنظيف' : 'الإجراء';
}

/** Orthodontics: the three options the Doctor may combine in one case (Owner decision 2026-11-13). */
export const orthoAreaOptions = ['UpperArch', 'LowerArch', 'Appliance'] as const;

/** The selected Orthodontics options in the catalog's order (a second tap removes one). */
export function toggleOrthoArea(selected: readonly string[], area: string): string[] {
  const next = selected.includes(area) ? selected.filter((a) => a !== area) : [...selected, area];
  return orthoAreaOptions.filter((a) => next.includes(a));
}

/** What blocks saving an Orthodontics case before it is sent, or null. */
export function orthoProblem(areas: readonly string[], appliance: string): string | null {
  if (areas.length === 0) {
    return 'اختر خيارًا واحدًا على الأقل: الفك العلوي أو الفك السفلي أو جهاز.';
  }
  return areas.includes('Appliance') && !appliance.trim() ? 'اكتب نوع الجهاز.' : null;
}

/**
 * What the add-treatment form shows as soon as a procedure is chosen (Owner decision 2026-11-01: every detail is filled before
 * «إضافة العلاج إلى الزيارة»; nothing of another procedure is ever shown).
 */
export interface DetailPlan {
  /** The catalog fields visible now (e.g. Composite adds Anterior / Posterior). */
  fields: OptionField[];
  /** Root canal: canal working lengths (قناة 1–5) and the steps done in this session. */
  rootCanal: boolean;
  /** Implant: bone graft, membrane, procedure date, healing months. */
  implant: boolean;
  /** Fixed / Removable Prosthetics: «مصاريف معمل», entered explicitly (FR-LAB-001, once only; 0 is a real answer, blank is not). */
  labCost: boolean;
  /** Implant (Owner decision 2026-11-21): «مصاريف زراعة» as exactly three required parts — implant, accessories, abutment. */
  implantCosts: boolean;
  /** What that cost is called in the Doctor's form («مصاريف معمل» / «مصاريف زراعة»). */
  costLabel: string;
  /** Fixed / Removable Prosthetics: optional installment months (Owner decision 2026-10-31). */
  installmentMonths: boolean;
  /** Orthodontics has its own case form (gross, deposit, months) instead of price / discount. */
  ortho: boolean;
  /** Anything to fill at all; otherwise the details step stays a one-line header and the Doctor goes on to the price. */
  hasDetails: boolean;
}

export function detailPlan(type: ProcedureType, values: Record<string, string>): DetailPlan {
  const form = procedureForm(type);
  const pediatric = groupOf(type.code).key === 'pediatric';
  const fields = form.ortho ? [] : visibleFields(type, values).filter((f) => !(pediatric && hiddenPediatricFields.includes(f.name)));
  const implantCosts = form.fixedLab && !form.ortho && type.code === 'Implant';
  const labCost = form.fixedLab && !form.ortho && !implantCosts;
  return {
    fields, rootCanal: form.rootCanal, implant: form.implant, labCost, implantCosts, costLabel: costLabel(type.code),
    installmentMonths: form.installmentMonths, ortho: form.ortho,
    hasDetails: fields.length > 0 || form.rootCanal || form.implant || labCost || implantCosts || form.installmentMonths || form.ortho,
  };
}

/** Client-side mirror of the catalog rules for a clear message before sending; the server still enforces them. */
export function missingInput(type: ProcedureType, teeth: string[], values: Record<string, string>): string | null {
  const rule = type.optionDefinition.teeth;
  if (rule === 'single' && teeth.length !== 1) {
    return 'اختر سنًا واحدًا.';
  }
  if (rule === 'required' && teeth.length === 0) {
    return 'يرجى اختيار سن واحد على الأقل';
  }
  if (rule === 'none' && teeth.length > 0) {
    return 'هذا الإجراء لا يُسجَّل على سن.';
  }
  for (const field of visibleFields(type, values)) {
    const required = field.required === true || (field.requiredWhen !== undefined && holds(field.requiredWhen, values));
    if (required && !(values[field.name] ?? '').trim()) {
      return 'أكمل بيانات الإجراء المطلوبة.';
    }
  }
  return null;
}

/** Only the values the server accepts: visible fields with a value. */
export function cleanDetails(type: ProcedureType, values: Record<string, string>): Record<string, string> | null {
  const entries = visibleFields(type, values)
    .map((f) => [f.name, (values[f.name] ?? '').trim()] as const)
    .filter(([, v]) => v !== '');
  return entries.length ? Object.fromEntries(entries) : null;
}

/** The tooth / area chosen first is kept when the procedure changes, trimmed to the procedure's rule (none / one tooth / area). */
export function fitSelection(type: ProcedureType, teeth: string[], area: string): { teeth: string[]; area: string } {
  const rule = type.optionDefinition.teeth;
  return {
    teeth: rule === 'none' ? [] : rule === 'single' ? teeth.slice(0, 1) : teeth,
    area: procedureForm(type).allowArea ? area : '',
  };
}

// ---------- Tooth / area selection (the drawn chart and its quadrant labels live in lib/teeth.ts) ----------

/** Area presets for procedures recorded on an arch or the whole mouth (stored in the existing free-text case area). */
export const areaPresets = ['الفم كامل', 'الفك العلوي', 'الفك السفلي', 'الربع العلوي الأيمن', 'الربع العلوي الأيسر', 'الربع السفلي الأيمن', 'الربع السفلي الأيسر'];

/** Single-tooth procedures replace the selection; the others toggle a tooth in or out. */
export function toggleTooth(selected: string[], tooth: string, single: boolean): string[] {
  if (single) {
    return selected[0] === tooth ? [] : [tooth];
  }
  return selected.includes(tooth) ? selected.filter((t) => t !== tooth) : [...selected, tooth];
}

// ---------- Next visit (UX suggestions only) ----------

export interface NextVisitSuggestion {
  reason: string;
  /** An existing appointment kind (no new kind is ever created). */
  kind: 'Standard' | 'ImplantFollowUp';
}

const standard = (reason: string): NextVisitSuggestion => ({ reason, kind: 'Standard' });
const implantStage = (reason: string): NextVisitSuggestion => ({ reason, kind: 'ImplantFollowUp' });

/**
 * Suggested TYPES of next visit for a procedure (Owner decision 2026-10-31). They only prefill the reason: the Doctor decides
 * whether there is a next appointment and chooses its date, time and duration. No interval or date is suggested.
 */
export function nextVisitSuggestions(code: string, details: Record<string, string> = {}): NextVisitSuggestion[] {
  switch (code) {
    case 'RootCanal':
      return [standard('استكمال علاج العصب'), standard('ترميم نهائي / تاج بعد علاج العصب')];
    case 'Extraction':
      return details.extraction_type === 'Simple' ? [standard('مراجعة بعد الخلع')] : [standard('مراجعة بعد الخلع الجراحي')];
    case 'Implant':
      return [implantStage('مراجعة الزراعة'), implantStage('المرحلة الثانية'), implantStage('أخذ المقاس'),
        implantStage('تركيب التاج / التركيبة'), implantStage('مراجعة بعد التركيب')];
    case 'FixedProsthetics':
      return [standard('أخذ المقاس / المسح الرقمي'), standard('تجربة'), standard('التركيب النهائي'), standard('مراجعة التركيبة')];
    case 'RemovableProsthetics':
      return [standard('أخذ المقاس'), standard('تسجيل العلاقة الفكية'), standard('تجربة'), standard('تسليم التركيبة'), standard('مراجعة التركيبة')];
    case 'Orthodontics':
      return [standard('متابعة وضبط التقويم')];
    case 'PediatricPulpotomy':
    case 'PediatricPulpectomy':
    case 'PediatricStainlessSteelCrown':
    case 'PediatricZirconCrown':
    case 'PediatricOther':
      return [standard('استكمال علاج الطفل'), standard('مراجعة')];
    case 'PediatricSpaceMaintainer':
      return [standard('تسليم حافظ المسافة'), standard('مراجعة')];
    case 'PediatricExtraction':
      return [standard('مراجعة بعد الخلع')];
    default:
      return [];
  }
}

/** The case journey stages a Doctor typically names for multi-visit work (labels for the next-visit reason; never stored). */
export function caseStages(code: string): string[] {
  return multiVisitProcedures.includes(code) && code !== 'RootCanal' ? nextVisitSuggestions(code).map((s) => s.reason) : [];
}

export const weekdayLabels = ['الأحد', 'الاثنين', 'الثلاثاء', 'الأربعاء', 'الخميس', 'الجمعة', 'السبت'];

/** Display order of the weekdays (Saturday first, as on Arabic calendars); display only. */
export const weekdayOrder = [6, 0, 1, 2, 3, 4, 5];
