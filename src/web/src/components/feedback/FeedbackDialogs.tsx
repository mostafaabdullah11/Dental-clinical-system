import { useRef, useState, type FormEvent } from 'react';
import { api } from '../../api/client';
import type { RecordedFeedback } from '../../api/task3';
import { useAuth } from '../../auth/AuthContext';
import { Dialog } from '../Dialog';
import { ErrorBanner, Field } from '../Form';
import { DoctorSelect, PatientPicker, type PickedPatient } from '../Pickers';
import { formatClinicDateTime } from '../../lib/time';

/** What the patient said; an older patient-web entry without words shows its rating. */
export function feedbackText(f: { comment: string | null; rating: number | null }): string {
  if (f.comment) {
    return f.comment;
  }
  return f.rating !== null ? `تقييم سابق عبر الرابط: ${f.rating} من 5` : '—';
}

type Problems = Partial<Record<'patientId' | 'doctorId' | 'comment', string>>;

/**
 * «إضافة تقييم» (owner decisions 2026-11-03 and 2026-11-15): the patient (fixed when opened from a patient's row — «التقييمات» or the
 * Sales home's «مرضى بدون تقييم مسجل» — otherwise searched), the Doctor (required; the latest Visit's Doctor is preselected) and the
 * patient's words (required). Saved through the one feedback API; a second click while saving never sends a second entry.
 */
export function AddFeedbackDialog({ initial, onClose, onSaved }: {
  initial: { patient: PickedPatient | null; doctorId: string };
  onClose: () => void;
  onSaved: () => Promise<void>;
}) {
  const { me } = useAuth();
  const [patient, setPatient] = useState<PickedPatient | null>(initial.patient);
  const [doctorId, setDoctorId] = useState(initial.doctorId);
  const [comment, setComment] = useState('');
  const [problems, setProblems] = useState<Problems>({});
  const [error, setError] = useState<unknown>(null);
  const [busy, setBusy] = useState(false);
  const sending = useRef(false);
  const searchUrl = me?.role === 'MANAGER' ? '/api/manager/patients/search' : '/api/sales/patients/search';

  async function submit(event: FormEvent) {
    event.preventDefault();
    if (sending.current) {
      return;
    }
    const found: Problems = {};
    if (!patient) {
      found.patientId = 'اختر المريض.';
    }
    if (!doctorId) {
      found.doctorId = 'اختر الطبيب.';
    }
    if (!comment.trim()) {
      found.comment = 'اكتب التقييم كما قاله المريض.';
    }
    setProblems(found);
    if (!patient || Object.keys(found).length > 0) {
      return;
    }
    sending.current = true;
    setBusy(true);
    setError(null);
    try {
      await api.post('/api/sales/feedback-entries', { patientId: patient.id, doctorId, comment: comment.trim() });
      await onSaved();
    } catch (e) {
      setError(e);
    } finally {
      sending.current = false;
      setBusy(false);
    }
  }

  return (
    <Dialog labelledBy="feedback-dialog-title" onClose={onClose} className="feedback-dialog" onSubmit={(e) => void submit(e)}>
      <h2 id="feedback-dialog-title">إضافة تقييم</h2>
      <ErrorBanner error={error} />
      {initial.patient ? (
        <div className="field">
          <span>المريض</span>
          <div className="feedback-picked">
            <strong>{initial.patient.fullName}</strong> <span className="hint">{initial.patient.patientCode}</span>
          </div>
        </div>
      ) : (
        <Field label="المريض" field="patientId" error={error}>
          <PatientPicker searchUrl={searchUrl} value={patient} onChange={setPatient} />
          {problems.patientId && <small className="field-error">{problems.patientId}</small>}
        </Field>
      )}
      <Field label="الطبيب" field="doctorId" error={error}>
        <DoctorSelect value={doctorId} onChange={(id) => { setDoctorId(id); setProblems((p) => ({ ...p, doctorId: undefined })); }} />
        {problems.doctorId && <small className="field-error">{problems.doctorId}</small>}
      </Field>
      <Field label="التقييم" field="comment" error={error}>
        <textarea rows={4} maxLength={2000} value={comment} placeholder="مثال: الدكتور ممتاز والتعامل كان محترم جداً" required
          aria-invalid={problems.comment ? true : undefined}
          onChange={(e) => { setComment(e.target.value); setProblems((p) => ({ ...p, comment: undefined })); }} />
        {problems.comment && <small className="field-error">{problems.comment}</small>}
      </Field>
      <div className="actions">
        <button type="submit" disabled={busy}>
          {busy ? 'جارٍ الحفظ…' : 'حفظ التقييم'}
        </button>
        <button type="button" className="secondary" onClick={onClose}>
          إلغاء
        </button>
      </div>
    </Dialog>
  );
}

/** A recorded feedback, read-only. */
export function FeedbackReadDialog({ feedback, onClose }: { feedback: RecordedFeedback; onClose: () => void }) {
  const { me } = useAuth();
  return (
    <Dialog labelledBy="feedback-read-title" onClose={onClose} className="feedback-dialog">
      <h2 id="feedback-read-title">تقييم {feedback.patient.fullName}</h2>
      <dl className="feedback-read">
        <div>
          <dt>المريض</dt>
          <dd>
            {feedback.patient.fullName} <span className="hint">{feedback.patient.patientCode}</span>
          </dd>
        </div>
        <div>
          <dt>الطبيب</dt>
          <dd>{feedback.doctor.name}</dd>
        </div>
        <div>
          <dt>تاريخ التسجيل</dt>
          <dd>{formatClinicDateTime(feedback.recordedAt, me?.clinicTimezone)}</dd>
        </div>
      </dl>
      <p className="feedback-quote prewrap">{feedbackText(feedback)}</p>
      <div className="actions">
        <button type="button" className="secondary" onClick={onClose}>
          إغلاق
        </button>
      </div>
    </Dialog>
  );
}
