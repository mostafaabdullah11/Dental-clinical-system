import { useState, type FormEvent } from 'react';
import { ApiError, api } from '../../api/client';
import { appointmentKindLabels, label, referralTypeLabels, type AppointmentKind, type ReferralType, type VisitDetail } from '../../api/task3';
import { orthoAreaOptions, orthoProblem, toggleOrthoArea, type NextVisitSuggestion } from '../../lib/procedures';
import { Icon } from '../ui/Icon';
import { useAuth } from '../../auth/AuthContext';
import { isDecimalText, toTwoDecimals } from '../../lib/decimal';
import { clinicLocalToIso } from '../../lib/time';
import { ErrorBanner, Field } from '../Form';

/**
 * FR-SCH-008: the optional next appointment from this Visit, booked through Scheduling. The procedure only suggests the TYPE of the
 * next visit (it prefills the reason); the Doctor chooses whether to book, the date, the time and the duration. No interval is implied.
 */
export function FollowUpForm({ visitId, suggestions = [], onCreated }: { visitId: string; suggestions?: NextVisitSuggestion[]; onCreated?: () => void }) {
  const { me } = useAuth();
  const [start, setStart] = useState('');
  const [duration, setDuration] = useState('30');
  const [reason, setReason] = useState('');
  const [kind, setKind] = useState<AppointmentKind>('Standard');
  const [error, setError] = useState<unknown>(null);
  const [done, setDone] = useState(false);

  async function submit(event: FormEvent) {
    event.preventDefault();
    setError(null);
    setDone(false);
    try {
      await api.post('/api/doctor/appointments/follow-up', {
        visitId, startAt: clinicLocalToIso(start, me?.clinicTimezone), durationMinutes: Number(duration), reason, kind,
      });
      setDone(true);
      setReason('');
      setStart('');
      onCreated?.();
    } catch (e) {
      setError(e);
    }
  }

  return (
    <form className="next-form" onSubmit={(e) => void submit(e)}>
      {suggestions.length > 0 && (
        <div className="field">
          <span>نوع الزيارة القادمة (اقتراح — يمكنك الكتابة بحرية)</span>
          <div className="chips">
            {suggestions.map((s) => (
              <button key={s.reason} type="button" className={`chip${reason === s.reason ? ' selected' : ''}`} aria-pressed={reason === s.reason}
                onClick={() => {
                  setReason(s.reason);
                  setKind(s.kind);
                }}>
                {s.reason}
              </button>
            ))}
          </div>
        </div>
      )}
      <div className="inline wrap">
        <Field label="سبب / نوع الزيارة" field="reason" error={error}>
          <input value={reason} onChange={(e) => setReason(e.target.value)} required placeholder="مثال: استكمال العلاج" />
        </Field>
        <Field label="التاريخ والوقت" field="startAt" error={error}>
          <input type="datetime-local" value={start} onChange={(e) => setStart(e.target.value)} required />
        </Field>
        <Field label="المدة (دقيقة)" field="durationMinutes" error={error}>
          <input type="number" min={1} max={480} value={duration} onChange={(e) => setDuration(e.target.value)} required className="short" />
        </Field>
        <Field label="النوع" field="kind" error={error}>
          <select value={kind} onChange={(e) => setKind(e.target.value as AppointmentKind)}>
            <option value="Standard">{appointmentKindLabels.Standard}</option>
            <option value="ImplantFollowUp">{appointmentKindLabels.ImplantFollowUp}</option>
          </select>
        </Field>
      </div>
      <ErrorBanner error={error} />
      {done && <div className="ok">تم حجز الموعد القادم ويظهر للاستقبال.</div>}
      <button type="submit">حجز الموعد القادم</button>
    </form>
  );
}

/** FR-REF-001: Sales sees the destination, reason and instructions; the notes stay with Doctors and the Manager. */
export function ReferralForm({ visitId, onCreated }: { visitId: string; onCreated?: () => void }) {
  const [type, setType] = useState<ReferralType>('Surgery');
  const [reason, setReason] = useState('');
  const [notes, setNotes] = useState('');
  const [instructions, setInstructions] = useState('');
  const [error, setError] = useState<unknown>(null);
  const [done, setDone] = useState(false);

  async function submit(event: FormEvent) {
    event.preventDefault();
    setError(null);
    setDone(false);
    try {
      await api.post(`/api/doctor/visits/${visitId}/referrals`, {
        referralType: type, reason, notes: notes.trim() || null, followUpInstructions: instructions.trim() || null,
      });
      setDone(true);
      setReason('');
      setNotes('');
      setInstructions('');
      onCreated?.();
    } catch (e) {
      setError(e);
    }
  }

  return (
    <form className="next-form" onSubmit={(e) => void submit(e)}>
      <Field label="جهة / نوع التحويل" field="referralType" error={error}>
        <select value={type} onChange={(e) => setType(e.target.value as ReferralType)}>
          {(Object.keys(referralTypeLabels) as ReferralType[]).map((t) => (
            <option key={t} value={t}>
              {referralTypeLabels[t]}
            </option>
          ))}
        </select>
      </Field>
      <Field label="سبب التحويل (يظهر للمبيعات)" field="reason" error={error}>
        <input value={reason} onChange={(e) => setReason(e.target.value)} required />
      </Field>
      <Field label="تعليمات المتابعة (تظهر للمبيعات)" field="followUpInstructions" error={error}>
        <input value={instructions} onChange={(e) => setInstructions(e.target.value)} />
      </Field>
      <Field label="ملاحظات الطبيب (لا تظهر للمبيعات)" field="notes" error={error}>
        <textarea value={notes} onChange={(e) => setNotes(e.target.value)} />
      </Field>
      <ErrorBanner error={error} />
      {done && <div className="ok">تم التحويل وإشعار المبيعات / الاستقبال.</div>}
      <button type="submit">إرسال التحويل</button>
    </form>
  );
}

/**
 * FR-ORT-001 / -002 and Owner decision 2026-11-13: the Doctor ticks one or more of الفك العلوي / الفك السفلي / جهاز — any combination,
 * at least one — and enters the initial terms once. Whatever is ticked it is ONE Orthodontics case with one total, one deposit and one
 * installment plan (created at finalization). It sits inside the treatment form, so it is a block with its own button, not a form.
 */
export function OrthoCaseForm({ visitId, onCreated }: { visitId: string; onCreated: () => void }) {
  const [areas, setAreas] = useState<string[]>([]);
  const [appliance, setAppliance] = useState('');
  const [gross, setGross] = useState('');
  const [deposit, setDeposit] = useState('');
  const [months, setMonths] = useState('12');
  const [error, setError] = useState<unknown>(null);
  const [busy, setBusy] = useState(false);
  const withAppliance = areas.includes('Appliance');

  async function submit() {
    setError(null);
    const blocking = orthoProblem(areas, appliance);
    if (blocking) {
      setError(blocking);
      return;
    }
    if (!isDecimalText(gross) || !isDecimalText(deposit)) {
      setError(new ApiError(400, 'validation_failed'));
      return;
    }
    setBusy(true);
    try {
      await api.post(`/api/doctor/visits/${visitId}/orthodontic-cases`, {
        areas, applianceType: withAppliance ? appliance.trim() : null, grossTotalPrice: toTwoDecimals(gross), depositAmount: toTwoDecimals(deposit),
        numberOfMonths: Number(months),
      });
      onCreated();
    } catch (e) {
      setError(e);
    } finally {
      setBusy(false);
    }
  }

  return (
    <div className="ortho-form">
      <div className="field">
        <span>
          التقويم على <span className="required-mark">اختر واحدًا أو أكثر</span>
        </span>
        <div className="choice-cards" role="group" aria-label="التقويم على">
          {orthoAreaOptions.map((option) => {
            const selected = areas.includes(option);
            return (
              <button key={option} type="button" role="checkbox" aria-checked={selected} className={`choice-card${selected ? ' selected' : ''}`}
                onClick={() => setAreas(toggleOrthoArea(areas, option))}>
                <span className="toggle-box" aria-hidden="true">
                  {selected && <Icon name="check" size={13} />}
                </span>
                {label(option)}
              </button>
            );
          })}
        </div>
      </div>
      <div className="detail-grid">
        {withAppliance && (
          <Field label="نوع الجهاز" field="applianceType" error={error}>
            <input value={appliance} onChange={(e) => setAppliance(e.target.value)} />
          </Field>
        )}
        <Field label="إجمالي التقويم (ج.م)" field="grossTotalPrice" error={error}>
          <input inputMode="decimal" value={gross} onChange={(e) => setGross(e.target.value)} />
        </Field>
        <Field label="المقدم (ج.م)" field="depositAmount" error={error}>
          <input inputMode="decimal" value={deposit} onChange={(e) => setDeposit(e.target.value)} />
        </Field>
        <Field label="عدد الأشهر" field="numberOfMonths" error={error}>
          <input type="number" min={1} max={120} value={months} onChange={(e) => setMonths(e.target.value)} />
        </Field>
      </div>
      <ErrorBanner error={error} />
      <p className="hint">حالة تقويم واحدة بإجمالي واحد مهما كان الاختيار. تُنشأ الأقساط عند إنهاء الزيارة وتثبيت المستحق، ويجب ألا يتجاوز المقدم الإجمالي بعد الخصم.</p>
      <div className="actions">
        <button type="button" disabled={busy} onClick={() => void submit()}>
          إضافة حالة التقويم إلى الزيارة
        </button>
      </div>
    </div>
  );
}

/** FR-CLN-014: the own Doctor's controlled correction of the notes of a finalized Visit (audited; never reopened). */
export function NotesCorrection({ visit, onCorrected }: { visit: VisitDetail; onCorrected: (v: VisitDetail) => void }) {
  const [notes, setNotes] = useState(visit.clinicalNotes ?? '');
  const [reason, setReason] = useState('');
  const [error, setError] = useState<unknown>(null);
  const [open, setOpen] = useState(false);

  if (!open) {
    return (
      <button type="button" className="secondary" onClick={() => setOpen(true)}>
        تصحيح ملاحظات الزيارة
      </button>
    );
  }

  async function submit() {
    setError(null);
    try {
      onCorrected(await api.post<VisitDetail>(`/api/doctor/visits/${visit.id}/corrections`,
        { recordType: 'VisitNotes', recordId: visit.id, clinicalNotes: notes, reason: reason.trim() || null }));
      setOpen(false);
    } catch (e) {
      setError(e);
    }
  }

  return (
    <div className="card">
      <h2>تصحيح ملاحظات زيارة منتهية</h2>
      <textarea rows={4} value={notes} onChange={(e) => setNotes(e.target.value)} />
      <label className="field">
        <span>سبب التصحيح</span>
        <input value={reason} onChange={(e) => setReason(e.target.value)} />
      </label>
      <ErrorBanner error={error} />
      <button type="button" onClick={() => void submit()}>
        حفظ التصحيح
      </button>
    </div>
  );
}
