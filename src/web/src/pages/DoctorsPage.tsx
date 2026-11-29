import { useEffect, useState, type FormEvent } from 'react';
import { api } from '../api/client';
import type { WorkingHoursRange, WorkingSchedule } from '../api/task3';
import type { ManagerDoctor } from '../api/types';
import { ErrorBanner, Field, StatusBadge } from '../components/Form';
import { Loading, PageHeader } from '../components/ui';
import { WorkingHoursEditor, workingHoursProblem } from '../components/WorkingHoursEditor';
import { isDecimalText, toTwoDecimals } from '../lib/decimal';
import { useLoad } from '../lib/useLoad';

export function DoctorsPage() {
  const { data: doctors, error: loadError, reload } = useLoad<ManagerDoctor[]>('/api/manager/staff/doctors');
  const [error, setError] = useState<unknown>(null);
  const [scheduleOf, setScheduleOf] = useState<string | null>(null);

  async function run(action: () => Promise<unknown>) {
    setError(null);
    try {
      await action();
      await reload();
    } catch (e) {
      setError(e);
    }
  }

  return (
    <section>
      <PageHeader title="الأطباء" lead="الأطباء ونسبهم وساعات العمل الأسبوعية الثابتة وحسابات الدخول." />
      <ErrorBanner error={loadError ?? error} />
      <CreateDoctorForm onCreated={() => void reload()} />
      <table>
        <thead>
          <tr>
            <th>الاسم الكامل</th>
            <th>اسم المستخدم</th>
            <th>التخصص</th>
            <th>نسبة الطبيب (%)</th>
            <th>الحالة</th>
            <th>إجراءات</th>
          </tr>
        </thead>
        <tbody>
          {doctors?.map((doctor) => (
            <DoctorRows key={doctor.id} doctor={doctor} run={run} scheduleOpen={scheduleOf === doctor.id}
              onSchedule={() => setScheduleOf(scheduleOf === doctor.id ? null : doctor.id)} />
          ))}
        </tbody>
      </table>
    </section>
  );
}

function DoctorRows({ doctor, run, scheduleOpen, onSchedule }: {
  doctor: ManagerDoctor;
  run: (action: () => Promise<unknown>) => Promise<void>;
  scheduleOpen: boolean;
  onSchedule: () => void;
}) {
  const [percentage, setPercentage] = useState(doctor.currentPercentage);

  return (
    <>
      <tr>
        <td>{doctor.fullName}</td>
        <td>{doctor.userName}</td>
        <td>{doctor.specialty ?? '—'}</td>
        <td className="actions">
          <input className="short" value={percentage} onChange={(e) => setPercentage(e.target.value)} inputMode="decimal" />
          <button
            type="button"
            disabled={!isDecimalText(percentage) || toTwoDecimals(percentage) === doctor.currentPercentage}
            onClick={() => void run(() => api.put(`/api/manager/doctors/${doctor.id}/percentage`, { currentPercentage: toTwoDecimals(percentage) }))}
          >
            حفظ النسبة
          </button>
        </td>
        <td>
          <StatusBadge active={doctor.isActive} />
        </td>
        <td className="actions">
          <button type="button" className="secondary" aria-expanded={scheduleOpen} onClick={onSchedule}>
            جدول العمل
          </button>
          {doctor.isActive ? (
            <button type="button" onClick={() => void run(() => api.post(`/api/manager/staff/${doctor.id}/deactivate`))}>
              إيقاف
            </button>
          ) : (
            <button type="button" onClick={() => void run(() => api.post(`/api/manager/staff/${doctor.id}/reactivate`))}>
              إعادة تفعيل
            </button>
          )}
        </td>
      </tr>
      {scheduleOpen && (
        <tr className="expanded-row">
          <td colSpan={6}>
            <DoctorScheduleEditor doctorId={doctor.id} />
          </td>
        </tr>
      )}
    </>
  );
}

/** Owner decision 2026-10-31: the Manager changes a Doctor's standing week later (versioned; the Doctor cannot). */
function DoctorScheduleEditor({ doctorId }: { doctorId: string }) {
  const url = `/api/manager/doctors/${doctorId}/working-hours`;
  const [ranges, setRanges] = useState<WorkingHoursRange[] | null>(null);
  const [etag, setEtag] = useState<string | null>(null);
  const [error, setError] = useState<unknown>(null);
  const [saved, setSaved] = useState(false);

  useEffect(() => {
    api.getVersioned<WorkingSchedule>(url).then((r) => {
      setRanges(r.data.ranges);
      setEtag(r.etag);
    }, setError);
  }, [url]);

  async function save() {
    if (!ranges) {
      return;
    }
    const problem = workingHoursProblem(ranges);
    if (problem) {
      setError(problem);
      return;
    }
    setError(null);
    setSaved(false);
    try {
      const result = await api.putVersioned<WorkingSchedule>(url, { ranges }, etag);
      setRanges(result.data.ranges);
      setEtag(result.etag);
      setSaved(true);
    } catch (e) {
      setError(e);
    }
  }

  return (
    <div className="schedule-editor">
      <h3>جدول العمل الأسبوعي</h3>
      <p className="hint">يُطبَّق على كل أسبوع تلقائياً. لاستثناء أسبوع بعينه استخدم صفحة «جداول الأطباء». الطبيب يطّلع عليه فقط.</p>
      {ranges === null && !error ? <Loading /> : ranges && <WorkingHoursEditor value={ranges} onChange={setRanges} />}
      <ErrorBanner error={error} />
      {saved && <div className="ok">تم حفظ جدول العمل.</div>}
      <button type="button" onClick={() => void save()} disabled={!ranges}>
        حفظ الجدول
      </button>
    </div>
  );
}

function CreateDoctorForm({ onCreated }: { onCreated: () => void }) {
  const [form, setForm] = useState({ fullName: '', specialty: '', currentPercentage: '', userName: '', initialPassword: '' });
  const [ranges, setRanges] = useState<WorkingHoursRange[]>([]);
  const [error, setError] = useState<unknown>(null);
  const [done, setDone] = useState<string | null>(null);
  const set = (key: keyof typeof form) => (value: string) => setForm((f) => ({ ...f, [key]: value }));

  async function submit(event: FormEvent) {
    event.preventDefault();
    setError(null);
    setDone(null);
    const problem = workingHoursProblem(ranges);
    if (problem) {
      setError(problem);
      return;
    }
    let created: { id: string } | null = null;
    try {
      created = await api.post<{ id: string }>('/api/manager/staff/doctors', {
        fullName: form.fullName,
        specialty: form.specialty || null,
        currentPercentage: isDecimalText(form.currentPercentage) ? toTwoDecimals(form.currentPercentage) : null,
        userName: form.userName,
        initialPassword: form.initialPassword,
      });
      await api.put(`/api/manager/doctors/${created.id}/working-hours`, { ranges });
      setForm({ fullName: '', specialty: '', currentPercentage: '', userName: '', initialPassword: '' });
      setRanges([]);
      setDone('تمت إضافة الطبيب وحفظ جدول عمله.');
      onCreated();
    } catch (e) {
      if (created) {
        setError('تمت إضافة الطبيب لكن تعذّر حفظ جدول العمل. افتح «جدول العمل» من القائمة وأعد الحفظ.');
        onCreated();
      } else {
        setError(e);
      }
    }
  }

  return (
    <form className="card" onSubmit={(e) => void submit(e)}>
      <h2>إضافة طبيب (مع حساب دخول)</h2>
      <div className="inline wrap">
        <Field label="الاسم الكامل" field="fullName" error={error}>
          <input value={form.fullName} onChange={(e) => set('fullName')(e.target.value)} required />
        </Field>
        <Field label="التخصص (اختياري)" field="specialty" error={error}>
          <input value={form.specialty} onChange={(e) => set('specialty')(e.target.value)} />
        </Field>
        <Field label="نسبة الطبيب (%)" field="currentPercentage" error={error}>
          <input value={form.currentPercentage} onChange={(e) => set('currentPercentage')(e.target.value)} inputMode="decimal" required className="short" />
        </Field>
        <Field label="اسم المستخدم" field="userName" error={error}>
          <input value={form.userName} onChange={(e) => set('userName')(e.target.value)} autoComplete="off" required />
        </Field>
        <Field label="كلمة المرور الأولية" field="password" error={error}>
          <input type="password" value={form.initialPassword} onChange={(e) => set('initialPassword')(e.target.value)} autoComplete="new-password" required />
        </Field>
      </div>
      <h3>جدول العمل الأسبوعي</h3>
      <p className="hint">أيام وساعات عمل الطبيب. يراها الطبيب في «جدولي» ويستخدمها الاستقبال عند الحجز. يمكن تعديلها لاحقاً من القائمة.</p>
      <WorkingHoursEditor value={ranges} onChange={setRanges} />
      <ErrorBanner error={error} />
      {done && <div className="ok">{done}</div>}
      <button type="submit">إضافة الطبيب</button>
    </form>
  );
}
