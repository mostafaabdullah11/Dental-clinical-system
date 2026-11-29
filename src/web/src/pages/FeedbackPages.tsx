import { useState } from 'react';
import { Link } from 'react-router-dom';
import { feedbackSourceLabels, type FeedbackResult, type PatientWithoutFeedback, type RecordedFeedback } from '../api/task3';
import { useAuth } from '../auth/AuthContext';
import { AddFeedbackDialog, FeedbackReadDialog, feedbackText } from '../components/feedback/FeedbackDialogs';
import { ErrorBanner } from '../components/Form';
import { DoctorSelect, type PickedPatient } from '../components/Pickers';
import { EmptyState, LoadError, Loading, PageHeader, Section } from '../components/ui';
import { addDays, clinicToday, formatClinicDateTime } from '../lib/time';
import { useLoad } from '../lib/useLoad';

/**
 * «التقييمات» (owner decision 2026-11-03, Sales / Reception and Manager): the employee talks to the patient, then records what the patient
 * said about a Doctor — patient, Doctor, the patient's words. No links, no sending, no request states. A patient leaves «مرضى بدون تقييم
 * مسجل» as soon as any feedback of theirs is recorded; the recorded feedback is listed newest first and is read-only.
 */
export function FeedbackPage() {
  const { me, can } = useAuth();
  const zone = me?.clinicTimezone;
  const pending = useLoad<PatientWithoutFeedback[]>('/api/sales/feedback/patients-without-feedback');
  const recorded = useLoad<RecordedFeedback[]>('/api/sales/feedback/entries');
  const [adding, setAdding] = useState<{ patient: PickedPatient | null; doctorId: string } | null>(null);
  const [reading, setReading] = useState<RecordedFeedback | null>(null);
  const [saved, setSaved] = useState(false);
  const canRecord = can('Feedback.Entries.Record');

  async function afterSave() {
    setAdding(null);
    setSaved(true);
    await Promise.all([pending.reload(), recorded.reload()]);
  }

  return (
    <>
      <PageHeader
        title="التقييمات"
        lead="سجّل رأي المريض في الطبيب كما قاله لك."
        actions={
          canRecord && (
            <button type="button" onClick={() => { setSaved(false); setAdding({ patient: null, doctorId: '' }); }}>
              + إضافة تقييم
            </button>
          )
        }
      />
      {saved && <div className="ok feedback-saved">تم حفظ التقييم.</div>}

      <Section title="مرضى بدون تقييم مسجل" sub={pending.data ? `${pending.data.length} مريض` : undefined}>
        {pending.error ? (
          <div className="body-pad">
            <LoadError error={pending.error} />
          </div>
        ) : !pending.data ? (
          <Loading />
        ) : pending.data.length === 0 ? (
          <EmptyState title="لا يوجد مرضى بدون تقييم مسجل" icon="star" />
        ) : (
          <ul className="list-plain feedback-patients">
            {pending.data.map((p) => (
              <li key={p.patient.id}>
                <span className="feedback-who">
                  <Link to={`/patients/${p.patient.id}`}>{p.patient.fullName}</Link>
                  <span className="hint">
                    {p.patient.patientCode} · آخر زيارة {formatClinicDateTime(p.lastVisitAt, zone)}
                  </span>
                </span>
                <span className="feedback-doctor">{p.doctor.name}</span>
                {canRecord && (
                  <button
                    type="button"
                    className="secondary"
                    onClick={() => {
                      setSaved(false);
                      setAdding({ patient: { id: p.patient.id, patientCode: p.patient.patientCode, fullName: p.patient.fullName }, doctorId: p.doctor.id });
                    }}
                  >
                    إضافة تقييم
                  </button>
                )}
              </li>
            ))}
          </ul>
        )}
      </Section>

      <Section title="التقييمات المسجلة" sub="الأحدث أولاً">
        {recorded.error ? (
          <div className="body-pad">
            <LoadError error={recorded.error} />
          </div>
        ) : !recorded.data ? (
          <Loading />
        ) : recorded.data.length === 0 ? (
          <EmptyState title="لا توجد تقييمات مسجلة بعد" icon="feedback" />
        ) : (
          <ul className="feedback-entries">
            {recorded.data.map((f) => (
              <li key={f.id}>
                <button type="button" className="feedback-entry" onClick={() => setReading(f)} aria-label={`عرض تقييم ${f.patient.fullName}`}>
                  <span className="feedback-entry-head">
                    <strong>{f.patient.fullName}</strong>
                    <span className="feedback-doctor">{f.doctor.name}</span>
                    <span className="hint">{formatClinicDateTime(f.recordedAt, zone)}</span>
                  </span>
                  <span className="feedback-text">{feedbackText(f)}</span>
                </button>
              </li>
            ))}
          </ul>
        )}
      </Section>

      {adding && <AddFeedbackDialog initial={adding} onClose={() => setAdding(null)} onSaved={afterSave} />}
      {reading && <FeedbackReadDialog feedback={reading} onClose={() => setReading(null)} />}
    </>
  );
}

/** FR-FDB-011 (Manager only): ratings and comments of both sources, filtered by Doctor, date range and source. */
export function FeedbackResultsPage() {
  const { me } = useAuth();
  const zone = me?.clinicTimezone;
  const [doctorId, setDoctorId] = useState('');
  const [from, setFrom] = useState(() => addDays(clinicToday(zone), -30));
  const [to, setTo] = useState(() => clinicToday(zone));
  const [source, setSource] = useState('');
  const query = new URLSearchParams({ from, to, ...(doctorId ? { doctorId } : {}), ...(source ? { source } : {}) });
  const { data, error } = useLoad<FeedbackResult[]>(`/api/manager/feedback?${query.toString()}`);

  return (
    <section>
      <h1>نتائج تقييمات المرضى</h1>
      <div className="card inline wrap">
        <label className="field">
          <span>الطبيب</span>
          <DoctorSelect value={doctorId} onChange={setDoctorId} required={false} />
        </label>
        <label className="field">
          <span>من</span>
          <input type="date" value={from} onChange={(e) => setFrom(e.target.value)} />
        </label>
        <label className="field">
          <span>إلى</span>
          <input type="date" value={to} onChange={(e) => setTo(e.target.value)} />
        </label>
        <label className="field">
          <span>المصدر</span>
          <select value={source} onChange={(e) => setSource(e.target.value)}>
            <option value="">الكل</option>
            <option value="PatientWeb">{feedbackSourceLabels.PatientWeb}</option>
            <option value="SalesEntered">{feedbackSourceLabels.SalesEntered}</option>
          </select>
        </label>
      </div>
      <ErrorBanner error={error} />
      <table>
        <thead>
          <tr>
            <th>التاريخ</th>
            <th>الطبيب</th>
            <th>المريض</th>
            <th>التقييم</th>
            <th>التعليق</th>
            <th>المصدر</th>
          </tr>
        </thead>
        <tbody>
          {data?.map((f) => (
            <tr key={f.id}>
              <td>{formatClinicDateTime(f.recordedAt, zone)}</td>
              <td>{f.doctor.name}</td>
              <td>
                {f.patient.patientCode} — {f.patient.fullName}
              </td>
              {f.rating !== null ? <td aria-label={`${f.rating} من 5`}>{'★'.repeat(f.rating)}</td> : <td>—</td>}
              <td className="prewrap">{f.comment ?? '—'}</td>
              <td>{feedbackSourceLabels[f.source]}</td>
            </tr>
          ))}
        </tbody>
      </table>
      {data && data.length === 0 && <p className="hint">لا توجد تقييمات في هذه الفترة.</p>}
    </section>
  );
}
