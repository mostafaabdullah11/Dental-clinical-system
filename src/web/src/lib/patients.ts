import type { AgeDisplay, MedicalAnswers } from '../api/types';

/** Arabic rendering of the language-neutral age display (FR-PAT-003). */
export function formatAge(age: AgeDisplay): string {
  if (age.kind === 'Computed') {
    return `${age.years} سنة`;
  }
  if (age.kind === 'NotRecorded') {
    // Owner decision 2026-11-29: imported from the old daily sheet, which never recorded an age — Reception adds it at the next visit.
    return 'العمر غير مسجل';
  }
  return `العمر المسجل عند التسجيل: ${age.years} سنة (سُجّل في ${age.recordedOn ?? '—'})`;
}

/** Exactly the confirmed intake questions (FR-MED-001), in order, with Arabic labels. */
export const medicalQuestions: { key: Exclude<keyof MedicalAnswers, 'lastDentalVisit'>; label: string; femaleOnly?: boolean }[] = [
  { key: 'hasAllergy', label: 'حساسية' },
  { key: 'hasHypertension', label: 'ارتفاع ضغط الدم' },
  { key: 'hasViralHepatitis', label: 'التهاب الكبد الفيروسي' },
  { key: 'hasDiabetes', label: 'السكري' },
  { key: 'hasKidneyProblems', label: 'مشاكل الكلى' },
  { key: 'hasBleedingOrClottingProblem', label: 'مشاكل النزيف / تجلط الدم' },
  { key: 'hasHeartProblems', label: 'مشاكل القلب' },
  { key: 'hasRheumaticDisease', label: 'أمراض روماتيزمية' },
  { key: 'isSmoker', label: 'مدخن' },
  { key: 'hasPreviousSurgicalOperations', label: 'عمليات جراحية سابقة' },
  { key: 'isTakingMedications', label: 'يتناول أدوية حالياً' },
  { key: 'isPregnant', label: 'حامل', femaleOnly: true },
  { key: 'isBreastfeeding', label: 'مرضعة', femaleOnly: true },
];

/**
 * The intake answers that need the Doctor's attention before treatment: every question answered «نعم» (structured fields only;
 * no free-text history exists). «لم تتم الإجابة» is never an alert and never shown as «لا».
 */
export function medicalAlerts(intake: MedicalAnswers): string[] {
  return medicalQuestions.filter((q) => intake[q.key] === true).map((q) => q.label);
}

/** Tri-state: true = نعم, false = لا, null = لم تتم الإجابة / لا ينطبق. Null is never shown or sent as "لا". */
export function triStateLabel(value: boolean | null): string {
  return value === true ? 'نعم' : value === false ? 'لا' : 'لم تتم الإجابة / لا ينطبق';
}

export const emptyAnswers: MedicalAnswers = {
  hasAllergy: null,
  hasHypertension: null,
  hasViralHepatitis: null,
  hasDiabetes: null,
  hasKidneyProblems: null,
  hasBleedingOrClottingProblem: null,
  hasHeartProblems: null,
  hasRheumaticDisease: null,
  isSmoker: null,
  hasPreviousSurgicalOperations: null,
  isTakingMedications: null,
  lastDentalVisit: null,
  isPregnant: null,
  isBreastfeeding: null,
};

/**
 * Owner decision 2026-11-21 (Medical History in the registration form): how many of the intake's fields have an answer — a tri-state flag
 * that is not null, or a non-blank «آخر زيارة لطبيب الأسنان».
 */
export function answeredCount(answers: MedicalAnswers): number {
  return (Object.keys(emptyAnswers) as (keyof MedicalAnswers)[]).filter((key) => {
    const value = answers[key];
    return typeof value === 'string' ? value.trim().length > 0 : value !== null;
  }).length;
}

/** The intake to send with a registration: only when something was answered (otherwise the patient is registered without one). */
export function intakeToSend(answers: MedicalAnswers, allowed: boolean): MedicalAnswers | null {
  if (!allowed || answeredCount(answers) === 0) {
    return null;
  }
  const trimmed = answers.lastDentalVisit?.trim() ?? '';
  return { ...answers, lastDentalVisit: trimmed.length > 0 ? trimmed : null };
}
