// The treatment prepared before it exists (Owner decision 2026-11-01): the Doctor fills every procedure-specific detail — canal working
// lengths and the steps done today (root canal), implant details, the internal material cost (required wherever the procedure has one,
// Owner decision 2026-11-13), installment months — before «إضافة العلاج إلى الزيارة». Nothing is persisted while preparing; the button
// creates the work item and then saves the prepared details through their existing routes, in this order. Pure functions so the order
// and the validation are unit-tested.
import type { DetailPlan } from './procedures.ts';
import { canalProblem, canalRequest, type CanalRow } from './canals.ts';
import { formatMoney, sumMoney, toTwoDecimals } from './decimal.ts';

export interface ImplantDraft {
  boneGraft: boolean;
  membrane: boolean;
  procedureDate: string;
  /** 1–6; empty = not entered now (it can still be completed on the treatment card). */
  healingMonths: string;
}

/** Owner decision 2026-11-27 — «مصاريف زراعة»: Crown, Abutment, Screw, as typed (all required; blank is never zero, 0 is a real answer). */
export interface ImplantCostDraft {
  crown: string;
  abutment: string;
  screw: string;
}

export interface TreatmentExtras {
  canals: CanalRow[];
  /** Root canal steps done in this session (completed right after the work item is created). */
  steps: string[];
  implant: ImplantDraft;
  labCost: string;
  implantCosts: ImplantCostDraft;
  months: string;
}

/** The three part names exactly as the Owner wrote them (English inside the Arabic RTL screen). */
export const implantCostLabels: Record<keyof ImplantCostDraft, string> = {
  crown: 'Crown',
  abutment: 'Abutment',
  screw: 'Screw',
};

export const implantCostKeys = ['crown', 'abutment', 'screw'] as const;

export const emptyImplantCosts = (): ImplantCostDraft => ({ crown: '', abutment: '', screw: '' });

/** Saved Crown / Abutment / Screw (GET …/fixed-lab, revisions, the implant sheet). */
export interface SavedImplantParts {
  crown: string;
  abutment: string;
  screw: string;
}

/**
 * The breakdown entered between 2026-11-21 and 2026-11-27 under other names. It is shown under ITS OWN labels — never as Crown / Abutment /
 * Screw — because the Owner did not confirm the components are the same.
 */
export interface EarlierImplantParts {
  implantFixture: string;
  accessories: string;
  tarboosh: string;
}

export const earlierImplantCostLabels = { implantFixture: 'سعر الزرعة', accessories: 'الأكسسوريز', tarboosh: 'سعر الطربوش' } as const;

/** One line describing a saved Implant cost's parts, or null when it was entered as one total. */
export function implantPartsText(parts?: SavedImplantParts | null, earlier?: EarlierImplantParts | null): string | null {
  if (parts) {
    return implantCostKeys.map((k) => `${implantCostLabels[k]} ${formatMoney(parts[k])}`).join(' · ');
  }
  if (earlier) {
    const e = earlierImplantCostLabels;
    return `تفصيل سابق: ${e.implantFixture} ${formatMoney(earlier.implantFixture)} · ${e.accessories} ${formatMoney(earlier.accessories)} · ${e.tarboosh} ${formatMoney(earlier.tarboosh)}`;
  }
  return null;
}

const money = /^\d{1,7}(\.\d{1,2})?$/;

/** The first problem of the three parts, or null: each one typed, each a non-negative EGP amount (at most two decimals). */
export function implantCostProblem(costs: ImplantCostDraft): string | null {
  for (const key of implantCostKeys) {
    const value = costs[key].trim();
    if (!value) {
      return `أدخل «${implantCostLabels[key]}» — مطلوب (اكتب 0 إذا لم توجد تكلفة).`;
    }
    if (!money.test(value)) {
      return `«${implantCostLabels[key]}» مبلغ غير صحيح (رقم موجب، بحد أقصى رقمين عشريين).`;
    }
  }
  return null;
}

/** «إجمالي مصاريف الزراعة» shown while typing (exact, no floating point); null until all three are valid. The server recomputes it. */
export function implantCostTotal(costs: ImplantCostDraft): string | null {
  return implantCostProblem(costs) ? null : sumMoney([costs.crown, costs.abutment, costs.screw]);
}

/** POST /api/doctor/fixed-lab/{caseId} for an Implant: Crown, Abutment, Screw only (the server stores their sum as the amount). */
export function implantCostBody(costs: ImplantCostDraft) {
  return {
    crownAmount: toTwoDecimals(costs.crown),
    abutmentAmount: toTwoDecimals(costs.abutment),
    screwAmount: toTwoDecimals(costs.screw),
  };
}

/** The root canal steps the work item starts with (the server creates them; «إتمام» completes one). */
export const rootCanalSteps = ['AccessCavity', 'MechanicalPreparation', 'Obturation'];

/** A fresh draft: what a newly chosen treatment starts with (changing the treatment discards the previous one's details). */
export function emptyExtras(): TreatmentExtras {
  return {
    canals: [], steps: [], implant: { boneGraft: false, membrane: false, procedureDate: '', healingMonths: '' }, labCost: '', implantCosts: emptyImplantCosts(),
    months: '',
  };
}

const decimal = /^\d{1,7}(\.\d{1,2})?$/;

function implantEntered(implant: ImplantDraft): boolean {
  return implant.boneGraft || implant.membrane || implant.procedureDate !== '' || implant.healingMonths.trim() !== '';
}

/** What blocks «إضافة» in the prepared details (checked before anything is saved), or null. */
export function extrasProblem(plan: DetailPlan, extras: TreatmentExtras): string | null {
  if (plan.rootCanal && extras.canals.length > 0) {
    const canals = canalProblem(extras.canals);
    if (canals) {
      return canals;
    }
  }
  if (plan.implant && implantEntered(extras.implant)) {
    const months = Number(extras.implant.healingMonths);
    if (!/^\d$/.test(extras.implant.healingMonths.trim()) || months < 1 || months > 6) {
      return 'مدة الالتئام من 1 إلى 6 أشهر.';
    }
  }
  // Owner decision 2026-11-13: the cost is entered explicitly — a blank is never read as zero (0 is typed when there is no cost).
  if (plan.labCost && !extras.labCost.trim()) {
    return `أدخل ${plan.costLabel} — مطلوبة (اكتب 0 إذا لم توجد تكلفة).`;
  }
  if (plan.labCost && !decimal.test(extras.labCost.trim())) {
    return `${plan.costLabel} غير صحيحة.`;
  }
  if (plan.implantCosts) {
    const parts = implantCostProblem(extras.implantCosts);
    if (parts) {
      return parts;
    }
  }
  if (plan.installmentMonths && extras.months.trim()) {
    const months = Number(extras.months);
    if (!/^\d{1,3}$/.test(extras.months.trim()) || months < 1 || months > 120) {
      return 'عدد شهور التقسيط من 1 إلى 120.';
    }
  }
  return null;
}

export interface FollowUpCall {
  method: 'PUT' | 'POST';
  url: string;
  body?: object;
}

/** After the work item exists: the prepared details, each through its existing route (canals, steps, implant, lab cost, months). */
export function followUpCalls(plan: DetailPlan, extras: TreatmentExtras, visitId: string, caseId: string): FollowUpCall[] {
  const calls: FollowUpCall[] = [];
  const base = `/api/doctor/visits/${visitId}/cases/${caseId}`;
  if (plan.rootCanal && extras.canals.length > 0) {
    calls.push({ method: 'PUT', url: `${base}/canal-measurements`, body: canalRequest(extras.canals) });
  }
  if (plan.rootCanal) {
    for (const step of rootCanalSteps.filter((s) => extras.steps.includes(s))) {
      calls.push({ method: 'POST', url: `${base}/steps/${step}/complete` });
    }
  }
  if (plan.implant && implantEntered(extras.implant)) {
    const { boneGraft, membrane, procedureDate, healingMonths } = extras.implant;
    calls.push({
      method: 'PUT', url: `${base}/implant`,
      body: { hasBoneGraft: boneGraft, hasMembrane: membrane, procedureDate: procedureDate || null, healingMonths: Number(healingMonths) },
    });
  }
  if (plan.labCost && extras.labCost.trim()) {
    calls.push({ method: 'POST', url: `/api/doctor/fixed-lab/${caseId}`, body: { amount: toTwoDecimals(extras.labCost) } });
  }
  if (plan.implantCosts && !implantCostProblem(extras.implantCosts)) {
    calls.push({ method: 'POST', url: `/api/doctor/fixed-lab/${caseId}`, body: implantCostBody(extras.implantCosts) });
  }
  if (plan.installmentMonths && extras.months.trim()) {
    calls.push({ method: 'PUT', url: `/api/doctor/installment-plans/${caseId}`, body: { months: Number(extras.months) } });
  }
  return calls;
}
