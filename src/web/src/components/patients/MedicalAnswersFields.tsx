import type { MedicalAnswers, TriState } from '../../api/types';
import { answeredCount, medicalQuestions } from '../../lib/patients';

const choices: { value: TriState; label: string }[] = [
  { value: true, label: 'نعم' },
  { value: false, label: 'لا' },
  { value: null, label: '—' },
];

/**
 * The existing structured Medical History questions (FR-MED-001) — exactly the same fields, no new question — as compact tri-state
 * choices: نعم / لا / — (not answered). «—» is never sent as «لا». Used inside the patient registration form (Owner decision 2026-11-21).
 */
export function MedicalAnswersFields({ answers, onChange, idPrefix }: {
  answers: MedicalAnswers;
  onChange: (answers: MedicalAnswers) => void;
  idPrefix: string;
}) {
  const set = (key: keyof MedicalAnswers, value: TriState) => onChange({ ...answers, [key]: value });
  return (
    <div className="medical-answers">
      <p className="hint">
        أُجيب على {answeredCount(answers)} من {medicalQuestions.length + 1}. ما يُترك «—» يعني لم تتم الإجابة، ويمكن استكماله لاحقاً من ملف المريض.
      </p>
      <div className="medical-grid">
        {medicalQuestions.map((q) => (
          <div key={q.key} className="medical-question" role="radiogroup" aria-labelledby={`${idPrefix}-${q.key}`}>
            <span id={`${idPrefix}-${q.key}`} className="medical-label">
              {q.label}
              {q.femaleOnly && <small className="muted"> (للإناث — عند الانطباق)</small>}
            </span>
            <span className="tri-state">
              {choices.map((c) => (
                <button key={String(c.value)} type="button" role="radio" aria-checked={answers[q.key] === c.value}
                  className={`tri-option${answers[q.key] === c.value ? ' active' : ''}${c.value === true ? ' yes' : c.value === null ? ' none' : ''}`}
                  onClick={() => set(q.key, c.value)}>
                  {c.label}
                </button>
              ))}
            </span>
          </div>
        ))}
      </div>
      <label className="field">
        <span>آخر زيارة لطبيب الأسنان <small className="optional">(اختياري)</small></span>
        <input value={answers.lastDentalVisit ?? ''} maxLength={200} placeholder="مثال: منذ سنة تقريباً"
          onChange={(e) => onChange({ ...answers, lastDentalVisit: e.target.value ? e.target.value : null })} />
      </label>
    </div>
  );
}
