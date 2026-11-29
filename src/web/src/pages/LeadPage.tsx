import { useEffect, useState, type FormEvent } from 'react';
import { Link, useNavigate, useParams } from 'react-router-dom';
import { api } from '../api/client';
import { orNull, type Lead, type LeadConverted, type LeadStatus } from '../api/crm';
import { useAuth } from '../auth/AuthContext';
import { ErrorBanner, Field } from '../components/Form';
import { LeadPanel } from '../components/leads/LeadPanel';
import { LoadError, Loading, PageHeader } from '../components/ui';
import { DatePicker } from '../components/ui/DatePicker';
import { leadDisplayName } from '../lib/leads';
import { afterRegistration, type RegistrationEnd } from '../lib/salesPatients';
import { clinicToday } from '../lib/time';
import { useLoad } from '../lib/useLoad';
import { LeadFields } from './LeadsPage';

/**
 * The Lead's file (FR-CRM-004, Owner decision 2026-11-13): the same contact panel as the list, the attribution facts, the full edit
 * and the conversion to a patient — «تحويل إلى مريض» or «تحويل وحجز موعد», which opens the existing booking form for the new patient
 * (the same hand-off as patient registration). «مهتم وحجز» can then be recorded against that real appointment.
 */
export function LeadPage() {
  const { id } = useParams();
  const { data: loaded, error: loadError, reload } = useLoad<Lead>(`/api/sales/leads/${id}`);
  const [lead, setLead] = useState<Lead | null>(null);

  useEffect(() => setLead(loaded ?? null), [loaded]);

  if (!lead) {
    return loadError ? <LoadError error={loadError} /> : <Loading />;
  }

  return (
    <>
      <PageHeader title={leadDisplayName(lead)} crumbs={[{ label: 'العملاء المحتملون', to: '/leads' }, { label: 'ملف العميل' }]}
        lead={`موظف المبيعات الأصلي: ${lead.originalSalesEmployee.name} (ثابت) — المسؤول الحالي: ${lead.responsibleSalesEmployee?.name ?? 'غير مسند'}`} />
      <div className="lead-file">
        <div className="card">
          <LeadPanel lead={lead} onChanged={setLead} showOpenLink={false} />
          {lead.convertedPatientId && (
            <p className="hint">
              تم تحويله إلى مريض: <Link to={`/patients/${lead.convertedPatientId}`}>فتح ملف المريض</Link>
            </p>
          )}
        </div>
        <div className="lead-file-side">
          {!lead.convertedPatientId && <ConvertLead lead={lead} />}
          <details className="card collapsible">
            <summary>تعديل بيانات العميل الأخرى</summary>
            <EditLead key={lead.version} lead={lead} onSaved={() => void reload()} />
          </details>
        </div>
      </div>
    </>
  );
}

function EditLead({ lead, onSaved }: { lead: Lead; onSaved: () => void }) {
  const [form, setForm] = useState({
    name: lead.name ?? '',
    phone: lead.phone ?? '',
    source: lead.source ?? '',
    interestedService: lead.interestedService ?? '',
    notes: lead.notes ?? '',
    nextFollowUpDate: lead.nextFollowUpDate ?? '',
    status: lead.status as LeadStatus,
  });
  const [error, setError] = useState<unknown>(null);
  const [saved, setSaved] = useState(false);
  const set = (key: keyof typeof form) => (value: string) => setForm((f) => ({ ...f, [key]: value }));

  useEffect(() => setSaved(false), [form]);

  async function submit(event: FormEvent) {
    event.preventDefault();
    setError(null);
    try {
      // Original Sales, responsibility and conversion are never part of an edit.
      await api.put(`/api/sales/leads/${lead.id}`, {
        name: orNull(form.name),
        phone: orNull(form.phone),
        source: orNull(form.source),
        interestedService: orNull(form.interestedService),
        notes: orNull(form.notes),
        nextFollowUpDate: orNull(form.nextFollowUpDate),
        status: form.status,
      }, lead.version);
      setSaved(true);
      onSaved();
    } catch (e) {
      setError(e);
    }
  }

  return (
    <form className="stack" onSubmit={(e) => void submit(e)}>
      <ErrorBanner error={error} />
      {saved && <div className="ok">تم الحفظ.</div>}
      <LeadFields form={form} set={set} error={error} />
      <button type="submit">حفظ</button>
    </form>
  );
}

/**
 * Creates the Lead-sourced patient. The Original Sales Employee is taken from the Lead by the server and cannot be
 * chosen here. Medical History is a separate intake on the patient page, not part of conversion.
 */
function ConvertLead({ lead }: { lead: Lead }) {
  const navigate = useNavigate();
  const { me, can } = useAuth();
  const today = clinicToday(me?.clinicTimezone);
  const [mode, setMode] = useState<'dob' | 'age'>('dob');
  const [form, setForm] = useState({ fullName: lead.name ?? '', dateOfBirth: '', age: '', phone: lead.phone ?? '', whatsapp: '', email: '', address: '', crmNotes: '' });
  const [error, setError] = useState<unknown>(null);
  const [busy, setBusy] = useState(false);
  const set = (key: keyof typeof form) => (value: string) => setForm((f) => ({ ...f, [key]: value }));

  async function submit(event: FormEvent, end: RegistrationEnd) {
    event.preventDefault();
    setError(null);
    setBusy(true);
    try {
      const converted = await api.post<LeadConverted>(`/api/sales/leads/${lead.id}/convert`, {
        fullName: form.fullName,
        dateOfBirth: mode === 'dob' ? orNull(form.dateOfBirth) : null,
        ageYearsRecorded: mode === 'age' && form.age.trim() ? Number.parseInt(form.age, 10) : null,
        phone: orNull(form.phone),
        whatsapp: orNull(form.whatsapp),
        email: orNull(form.email),
        address: orNull(form.address),
        crmNotes: orNull(form.crmNotes),
      }, lead.version);
      const next = afterRegistration(end, { id: converted.patientId, patientCode: converted.patientCode, fullName: form.fullName.trim() });
      navigate(next.to, { state: next.state });
    } catch (e) {
      setError(e);
    } finally {
      setBusy(false);
    }
  }

  return (
    <form className="card stack" onSubmit={(e) => void submit(e, 'save')}>
      <h2>تحويل إلى مريض</h2>
      <p className="hint">
        يُنشأ ملف مريض مصدره «عميل محتمل» ويُنسب إلى موظف المبيعات الأصلي ({lead.originalSalesEmployee.name}) بشكل نهائي. لا تُستحق عمولة إلا بعد
        حضور المريض فعلياً إلى العيادة.
      </p>
      <ErrorBanner error={error} />
      <Field label="الاسم الكامل" field="fullName" error={error}>
        <input value={form.fullName} onChange={(e) => set('fullName')(e.target.value)} required />
      </Field>
      <div className="field">
        <span>العمر</span>
        <div className="segmented" role="radiogroup" aria-label="طريقة تسجيل العمر">
          <button type="button" role="radio" aria-checked={mode === 'dob'} className={mode === 'dob' ? 'active' : ''} onClick={() => setMode('dob')}>
            تاريخ الميلاد
          </button>
          <button type="button" role="radio" aria-checked={mode === 'age'} className={mode === 'age' ? 'active' : ''} onClick={() => setMode('age')}>
            العمر فقط
          </button>
        </div>
      </div>
      {mode === 'dob' ? (
        <Field label="تاريخ الميلاد" field="dateOfBirth" error={error}>
          <DatePicker value={form.dateOfBirth} onChange={set('dateOfBirth')} max={today} required ariaLabel="تاريخ الميلاد" />
        </Field>
      ) : (
        <Field label="العمر بالسنوات (0–120)" field="ageYearsRecorded" error={error}>
          <input inputMode="numeric" value={form.age} onChange={(e) => set('age')(e.target.value)} required />
        </Field>
      )}
      <div className="detail-grid">
        <Field label="الهاتف" field="phone" error={error}>
          <input className="ltr" value={form.phone} onChange={(e) => set('phone')(e.target.value)} inputMode="tel" autoComplete="off" />
        </Field>
        <Field label="واتساب" field="whatsapp" error={error}>
          <input className="ltr" value={form.whatsapp} onChange={(e) => set('whatsapp')(e.target.value)} inputMode="tel" autoComplete="off" />
        </Field>
        <Field label="البريد الإلكتروني" field="email" error={error}>
          <input value={form.email} onChange={(e) => set('email')(e.target.value)} autoComplete="off" />
        </Field>
        <Field label="العنوان" field="address" error={error}>
          <input value={form.address} onChange={(e) => set('address')(e.target.value)} autoComplete="off" />
        </Field>
      </div>
      <Field label="ملاحظات التواصل" field="crmNotes" error={error}>
        <input value={form.crmNotes} onChange={(e) => set('crmNotes')(e.target.value)} autoComplete="off" />
      </Field>
      <div className="actions">
        <button type="submit" className="secondary" disabled={busy}>
          تحويل إلى مريض فقط
        </button>
        {can('Scheduling.Appointments.Book') && (
          <button type="button" disabled={busy} onClick={(e) => void submit(e, 'saveAndBook')}>
            تحويل وحجز موعد
          </button>
        )}
      </div>
    </form>
  );
}
