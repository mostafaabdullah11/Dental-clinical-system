import { useCallback, useEffect, useState, type FormEvent } from 'react';
import { Link, useParams } from 'react-router-dom';
import { ApiError, api } from '../api/client';
import { visitStatusLabels, type VisitDetail } from '../api/task3';
import { useAuth } from '../auth/AuthContext';
import { ErrorBanner, Field } from '../components/Form';
import { Badge, ConfirmDialog, LoadError, Loading } from '../components/ui';
import { AddTreatmentPanel } from '../components/visit/AddTreatmentPanel';
import { DiscountEditor } from '../components/visit/DiscountEditor';
import { PrescriptionPanel } from '../components/visit/PrescriptionPanel';
import { TreatmentCard } from '../components/visit/TreatmentCard';
import { FollowUpForm, NotesCorrection, ReferralForm } from '../components/visit/VisitExtras';
import { finalizeBlockers, useVisitExtras, VisitSummary } from '../components/visit/VisitSummary';
import { isDecimalText, toTwoDecimals } from '../lib/decimal';
import { formatAge } from '../lib/patients';
import { nextVisitSuggestions, type NextVisitSuggestion } from '../lib/procedures';
import { formatClinicDateTime } from '../lib/time';
import { useDoctorLive } from '../live/DoctorLive';
import { useWorkspacePresence } from '../live/DoctorPresence';
import { MedicalAlertStrip, useMedicalIntake } from './doctor/DoctorPatientWorkspace';

/**
 * The Doctor's treatment workspace for one Visit (FR-CLN-001..015, Owner decisions 2026-10-31 / 2026-11-01): work items (treatment type,
 * then tooth / area, procedure-specific details, price, discount) → clinical notes → «روشتة العلاج» → next appointment / referral → review and finalize in
 * one transaction. Afterwards only the own Doctor's audited correction path remains. No contact data exists in any DTO it reads.
 */
export function VisitPage() {
  const { id = '' } = useParams();
  const [visit, setVisit] = useState<VisitDetail | null>(null);
  const [error, setError] = useState<unknown>(null);
  // «الملف مفتوح عند الطبيب» on the Daily Sheet while the Doctor has this Visit open.
  useWorkspacePresence(visit?.patient.id, visit?.id ?? null);

  const reload = useCallback(async () => {
    try {
      setError(null);
      setVisit(await api.get<VisitDetail>(`/api/doctor/visits/${id}`));
    } catch (e) {
      setError(e);
    }
  }, [id]);

  useEffect(() => {
    void reload();
  }, [reload]);

  if (!visit) {
    return error ? <LoadError error={error} /> : <Loading />;
  }
  return <VisitWorkspace visit={visit} setVisit={setVisit} reload={reload} />;
}

/**
 * The guided Doctor workflow (Owner decisions 2026-11-01): the treatment type comes first and decides the tooth chart; steps 1–4
 * belong to the «إضافة علاج» panel of an editable Visit.
 */
const steps = [
  { id: 'step-procedure', label: 'نوع العلاج', editOnly: true },
  { id: 'step-tooth', label: 'السن أو المنطقة', editOnly: true },
  { id: 'step-details', label: 'تفاصيل العلاج', editOnly: true },
  { id: 'step-price', label: 'السعر والخصم', editOnly: true },
  { id: 'step-notes', label: 'الملاحظات', editOnly: false },
  { id: 'step-rx', label: 'روشتة العلاج', editOnly: false },
  { id: 'step-next', label: 'الموعد القادم', editOnly: false },
  { id: 'step-finish', label: 'المراجعة والإنهاء', editOnly: false },
];

/** The step the Doctor is looking at, for the stepper (display only). */
function useActiveStep(ids: string[]): string {
  const [active, setActive] = useState(ids[0] ?? '');
  const key = ids.join('|');
  useEffect(() => {
    const seen = new Map<string, boolean>();
    const observer = new IntersectionObserver((entries) => {
      for (const entry of entries) {
        seen.set(entry.target.id, entry.isIntersecting);
      }
      const first = key.split('|').find((id) => seen.get(id));
      if (first) {
        setActive(first);
      }
    }, { rootMargin: '-25% 0px -55% 0px' });
    for (const id of key.split('|')) {
      const element = document.getElementById(id);
      if (element) {
        observer.observe(element);
      }
    }
    return () => observer.disconnect();
  }, [key]);
  return active;
}

function VisitWorkspace({ visit, setVisit, reload }: { visit: VisitDetail; setVisit: (v: VisitDetail) => void; reload: () => Promise<void> }) {
  const { me } = useAuth();
  const live = useDoctorLive();
  const zone = me?.clinicTimezone;
  const editable = visit.canEdit;
  const { intake, missing } = useMedicalIntake(visit.patient.id);
  const [refreshKey, setRefreshKey] = useState(0);
  const extras = useVisitExtras(visit, refreshKey);
  const [rxWanted, setRxWanted] = useState<boolean | null>(null);
  const [nextStep, setNextStep] = useState<'appointment' | 'referral' | 'none'>('none');
  const [confirming, setConfirming] = useState(false);
  const [error, setError] = useState<unknown>(null);
  const bump = () => setRefreshKey((k) => k + 1);

  // While this Visit is open and editable the Doctor is busy: new arrivals become a small notice, never an interruption.
  const setActiveVisit = live?.setActiveVisit;
  useEffect(() => {
    setActiveVisit?.(editable && visit.isOwn ? visit.id : null);
    return () => setActiveVisit?.(null);
  }, [setActiveVisit, editable, visit.isOwn, visit.id]);

  const suggestions = uniqueSuggestions(visit.treatments.flatMap((t) => nextVisitSuggestions(t.case.procedureCode, t.case.details)));
  const blockers = finalizeBlockers(visit, extras);
  const visibleSteps = steps.filter((s) => (!s.editOnly || editable) && (s.id !== 'step-next' || visit.isOwn));
  const activeStep = useActiveStep(visibleSteps.map((s) => s.id));
  const hasRx = (extras?.prescriptions.length ?? 0) > 0;

  async function finalize() {
    setConfirming(false);
    setError(null);
    try {
      setVisit(await api.post<VisitDetail>(`/api/doctor/visits/${visit.id}/finalize`, undefined, visit.version));
      bump();
      void live?.refresh();
    } catch (e) {
      setError(e);
      void reload();
    }
  }

  return (
    <div className="visit-page">
      <header className="visit-header">
        <div>
          <span className="eyebrow">{editable ? 'زيارة جارية' : 'زيارة'}</span>
          <h1>
            <Link to={`/patients/${visit.patient.id}`}>{visit.patient.fullName}</Link>
          </h1>
          <div className="chips">
            <span className="chip">ملف رقم {visit.patient.patientCode}</span>
            <span className="chip">{formatAge(visit.patient.ageDisplay)}</span>
            <span className="chip">{visit.doctor.name}</span>
            <span className="chip">بدأت {formatClinicDateTime(visit.startedAt, zone)}</span>
            {visit.finalizedAt && <span className="chip">انتهت {formatClinicDateTime(visit.finalizedAt, zone)}</span>}
          </div>
        </div>
        <Badge tone={visit.status === 'Finalized' ? 'success' : 'warning'}>{visitStatusLabels[visit.status]}</Badge>
      </header>
      <MedicalAlertStrip intake={intake} missing={missing} />

      <nav className="stepper" aria-label="خطوات الزيارة">
        {visibleSteps.map((s) => (
          <a key={s.id} href={`#${s.id}`} className={activeStep === s.id ? 'active' : ''} aria-current={activeStep === s.id ? 'step' : undefined}>
            <span className="step-no">{steps.indexOf(s) + 1}</span>
            {s.label}
          </a>
        ))}
      </nav>

      <section id="step-work" className="visit-step">
        <h2>
          العلاجات في هذه الزيارة {visit.treatments.length > 0 && <span className="count-pill">{visit.treatments.length}</span>}
        </h2>
        {visit.treatments.length === 0 && <p className="hint">لم يُضف أي علاج بعد. ابدأ باختيار نوع العلاج ثم السن أو المنطقة.</p>}
        <div className="stack">
          {visit.treatments.map((t) => (
            <TreatmentCard key={t.recordId} visit={visit} record={t} onChanged={(v) => { setVisit(v); bump(); }} reload={reload} onCaseDataSaved={bump} />
          ))}
        </div>
        {editable && <AddTreatmentPanel visit={visit} onChanged={(v) => { setVisit(v); bump(); }} reload={reload} />}
      </section>

      <section id="step-notes" className="visit-step">
        <h2>
          <span className="step-no">5</span> الملاحظات الإكلينيكية
        </h2>
        <NotesAndFee visit={visit} onSaved={setVisit} />
        {visit.consultationLine && editable && (
          <div className="card">
            <strong>خصم على الكشف</strong>
            <DiscountEditor url={`/api/doctor/pricing-lines/${visit.consultationLine.lineId}/discount`} current={visit.consultationLine.discount}
              entrySeq={visit.consultationLine.entrySeq} onSaved={() => void reload()} />
          </div>
        )}
      </section>

      <section id="step-rx" className="visit-step">
        <h2>
          <span className="step-no">6</span> روشتة العلاج
        </h2>
        <div className="card">
          {editable && !hasRx && (
            <div className="field">
              <span>روشتة العلاج مطلوبة؟</span>
              <div className="segmented" role="radiogroup" aria-label="روشتة العلاج مطلوبة؟">
                <button type="button" role="radio" aria-checked={rxWanted === true} className={rxWanted === true ? 'active' : ''} onClick={() => setRxWanted(true)}>
                  نعم
                </button>
                <button type="button" role="radio" aria-checked={rxWanted === false} className={rxWanted === false ? 'active' : ''} onClick={() => setRxWanted(false)}>
                  لا
                </button>
              </div>
            </div>
          )}
          {(hasRx || rxWanted === true || !editable) && <PrescriptionPanel visit={visit} startCreating={editable && rxWanted === true && !hasRx} onChanged={bump} />}
        </div>
      </section>

      {visit.isOwn && (
        <section id="step-next" className="visit-step">
          <h2>
            <span className="step-no">7</span> الموعد القادم / التحويل
          </h2>
          <div className="card">
            <div className="segmented" role="radiogroup" aria-label="الخطوة التالية">
              {([['appointment', 'موعد قادم'], ['referral', 'تحويل'], ['none', 'لا شيء']] as const).map(([key, text]) => (
                <button key={key} type="button" role="radio" aria-checked={nextStep === key} className={nextStep === key ? 'active' : ''} onClick={() => setNextStep(key)}>
                  {text}
                </button>
              ))}
            </div>
            {nextStep === 'appointment' && <FollowUpForm visitId={visit.id} suggestions={suggestions} onCreated={bump} />}
            {nextStep === 'referral' && <ReferralForm visitId={visit.id} onCreated={bump} />}
            {nextStep === 'none' && <p className="hint">لا موعد قادم ولا تحويل. يمكن للاستقبال حجز موعد لاحقاً عند الحاجة.</p>}
          </div>
        </section>
      )}

      <section id="step-finish" className="visit-step">
        <h2>
          <span className="step-no">8</span> {visit.status === 'Finalized' ? 'ملخص الزيارة' : 'المراجعة والإنهاء'}
        </h2>
        <div className="card">
          <VisitSummary visit={visit} extras={extras} />
          <ErrorBanner error={error} />
          {editable && visit.isOwn && blockers.map((b) => (
            <div key={b} className="error" role="alert">
              {b}
            </div>
          ))}
          {editable && visit.isOwn && (
            <div className="finalize-bar">
              <span className="hint">الإنهاء يثبّت مستحقات المريض ويغلق الموعد «مكتمل». لا تُعدَّل الزيارة بعدها إلا بالتصحيح المراقَب.</span>
              <button type="button" onClick={() => setConfirming(true)} disabled={blockers.length > 0}>
                إنهاء الزيارة
              </button>
            </div>
          )}
        </div>
        {visit.isOwn && visit.status === 'Finalized' && <NotesCorrection visit={visit} onCorrected={setVisit} />}
      </section>

      {confirming && (
        <ConfirmDialog
          title="إنهاء الزيارة"
          message="سيتم تثبيت المستحقات وإغلاق الموعد. لا يمكن تعديل الزيارة بعد ذلك إلا بالتصحيح المراقَب. هل تريد المتابعة؟"
          confirmLabel="تأكيد الإنهاء"
          cancelLabel="رجوع"
          onConfirm={() => void finalize()}
          onCancel={() => setConfirming(false)}
        />
      )}
    </div>
  );
}

function uniqueSuggestions(all: NextVisitSuggestion[]): NextVisitSuggestion[] {
  const seen = new Set<string>();
  return all.filter((s) => (seen.has(s.reason) ? false : (seen.add(s.reason), true)));
}

function NotesAndFee({ visit, onSaved }: { visit: VisitDetail; onSaved: (v: VisitDetail) => void }) {
  const [notes, setNotes] = useState(visit.clinicalNotes ?? '');
  const [fee, setFee] = useState(visit.consultationFee ?? '');
  const [error, setError] = useState<unknown>(null);
  const [saved, setSaved] = useState(false);

  useEffect(() => {
    setNotes(visit.clinicalNotes ?? '');
    setFee(visit.consultationFee ?? '');
  }, [visit.clinicalNotes, visit.consultationFee]);

  async function save(event: FormEvent) {
    event.preventDefault();
    setError(null);
    setSaved(false);
    if (fee.trim() && !isDecimalText(fee)) {
      setError(new ApiError(400, 'validation_failed'));
      return;
    }
    try {
      onSaved(await api.put<VisitDetail>(`/api/doctor/visits/${visit.id}`,
        { clinicalNotes: notes.trim() || null, consultationFee: fee.trim() ? toTwoDecimals(fee) : null }, visit.version));
      setSaved(true);
    } catch (e) {
      setError(e);
    }
  }

  if (!visit.canEdit) {
    return (
      <div className="card">
        <p className="prewrap">{visit.clinicalNotes ?? 'لا توجد ملاحظات.'}</p>
        <p className="hint">رسوم الكشف: {visit.consultationFee ? `${visit.consultationFee} ج.م` : 'لا يوجد'}</p>
      </div>
    );
  }

  return (
    <form className="card" onSubmit={(e) => void save(e)}>
      <Field label="الملاحظات السريرية (لا تظهر للاستقبال)" field="clinicalNotes" error={error}>
        <textarea rows={5} value={notes} onChange={(e) => setNotes(e.target.value)} placeholder="الفحص، التشخيص، ما تم في هذه الجلسة…" />
      </Field>
      <Field label="رسوم الكشف بالجنيه (اختياري)" field="consultationFee" error={error}>
        <input inputMode="decimal" value={fee} onChange={(e) => setFee(e.target.value)} placeholder="بدون رسوم كشف" className="short" />
      </Field>
      <ErrorBanner error={error} />
      {saved && <div className="ok">تم الحفظ.</div>}
      <button type="submit">حفظ الملاحظات</button>
    </form>
  );
}
