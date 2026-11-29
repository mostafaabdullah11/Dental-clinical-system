import { useEffect, useState } from 'react';
import { Link, useSearchParams } from 'react-router-dom';
import { ApiError, api } from '../../api/client';
import {
  caseStatusLabels, detailLabel, referralStatusLabels, referralTypeLabels, visitStatusLabels,
  type CaseSummary, type DoctorReferral, type Prescription, type VisitListItem,
} from '../../api/task3';
import type { DoctorPatient, MedicalIntake } from '../../api/types';
import { useAuth } from '../../auth/AuthContext';
import { ErrorBanner } from '../../components/Form';
import { PatientTimeline } from '../../components/PatientTimeline';
import { AppointmentStatusBadge, Badge, EmptyState, LoadError, Loading, Section } from '../../components/ui';
import { formatAge, medicalAlerts, medicalQuestions, triStateLabel } from '../../lib/patients';
import { formatClinicDateTime, formatClinicTime, formatFullDate } from '../../lib/time';
import { useLoad } from '../../lib/useLoad';
import { useDoctorLive } from '../../live/DoctorLive';
import { useWorkspacePresence } from '../../live/DoctorPresence';
import { isLocalCode } from '../../lib/prescriptions';
import { caseWhere } from '../../lib/teeth';

const tabs = [
  { key: 'overview', label: 'نظرة عامة' },
  { key: 'medical', label: 'التاريخ الطبي' },
  { key: 'visits', label: 'الزيارات السابقة' },
  { key: 'treatments', label: 'العلاجات' },
  { key: 'prescriptions', label: 'روشتة العلاج' },
  { key: 'referrals', label: 'الإحالات' },
] as const;

type TabKey = (typeof tabs)[number]['key'];

/** Reads the Reception intake (read-only for the Doctor, FR-MED-003); a missing intake is a 404, never an empty «لا». */
export function useMedicalIntake(patientId: string) {
  const [intake, setIntake] = useState<MedicalIntake | null>(null);
  const [missing, setMissing] = useState(false);
  const [error, setError] = useState<unknown>(null);
  useEffect(() => {
    let cancelled = false;
    api.get<MedicalIntake>(`/api/doctor/patients/${patientId}/medical-history`).then(
      (v) => !cancelled && setIntake(v),
      (e: unknown) => {
        if (cancelled) {
          return;
        }
        if (e instanceof ApiError && e.status === 404) {
          setMissing(true);
        } else {
          setError(e);
        }
      },
    );
    return () => {
      cancelled = true;
    };
  }, [patientId]);
  return { intake, missing, error };
}

/** Positive intake answers as alerts near the top (or a clear «not recorded» notice). */
export function MedicalAlertStrip({ intake, missing }: { intake: MedicalIntake | null; missing: boolean }) {
  if (missing) {
    return (
      <div className="alert-strip neutral">
        <span>لم يسجّل الاستقبال التاريخ الطبي لهذا المريض بعد.</span>
      </div>
    );
  }
  if (!intake) {
    return null;
  }
  const alerts = medicalAlerts(intake);
  return (
    <div className={`alert-strip${alerts.length ? '' : ' clear'}`}>
      <strong>{alerts.length ? 'تنبيهات طبية:' : 'التاريخ الطبي:'}</strong>
      {alerts.length === 0 && <span>لا توجد إجابات «نعم» في الاستبيان.</span>}
      {alerts.map((a) => (
        <Badge key={a} tone="danger">
          {a}
        </Badge>
      ))}
    </div>
  );
}

/**
 * The Doctor's Patient Workspace (Owner decision 2026-10-31): identity, today's appointment context, medical alerts from the Reception
 * intake (read-only), and the clinical history in tabs. No contact data, CRM data or Original Sales exists in any DTO it reads.
 */
export function DoctorPatientWorkspace({ id }: { id: string }) {
  const { me } = useAuth();
  const live = useDoctorLive();
  const zone = me?.clinicTimezone;
  const [params, setParams] = useSearchParams();
  const tab = (tabs.find((t) => t.key === params.get('tab'))?.key ?? 'overview') as TabKey;
  const patient = useLoad<DoctorPatient>(`/api/doctor/patients/${id}`);
  const { intake, missing, error: intakeError } = useMedicalIntake(id);
  const visits = useLoad<VisitListItem[]>(`/api/doctor/patients/${id}/visits`);
  const cases = useLoad<CaseSummary[]>(`/api/doctor/patients/${id}/treatment-cases`);
  // «الملف مفتوح عند الطبيب» on the Daily Sheet while the Doctor has this file open.
  useWorkspacePresence(id);
  const [startError, setStartError] = useState<unknown>(null);

  if (!patient.data) {
    return patient.error ? <LoadError error={patient.error} /> : <Loading />;
  }
  const p = patient.data;
  const waiting = live?.today?.queue.find((q) => q.patient.id === id) ?? null;
  const todays = live?.today?.appointments.filter((a) => a.patient.id === id) ?? [];
  const bookable = todays.find((a) => a.status === 'Scheduled' || a.status === 'Confirmed') ?? null;
  const openVisit = visits.data?.find((v) => v.status !== 'Finalized') ?? null;
  const activeCases = (cases.data ?? []).filter((c) => c.status === 'Active' || c.status === 'Planned');

  async function start(appointmentId: string | null) {
    setStartError(null);
    try {
      if (live) {
        await live.startVisit(id, appointmentId);
      }
    } catch (e) {
      setStartError(e);
      void visits.reload();
    }
  }

  return (
    <>
      <header className="patient-header">
        <div className="patient-identity">
          <span className="avatar large" aria-hidden="true">
            {p.fullName.trim().charAt(0)}
          </span>
          <div>
            <h1>{p.fullName}</h1>
            <div className="chips">
              <span className="chip">ملف رقم {p.patientCode}</span>
              <span className="chip">{formatAge(p.ageDisplay)}</span>
              {p.dateOfBirth && <span className="chip">مواليد {formatFullDate(p.dateOfBirth)}</span>}
              {p.currentDoctor && <span className="chip">الطبيب المعالج: {p.currentDoctor.name}</span>}
            </div>
            {todays.length > 0 && (
              <div className="today-context">
                {todays.map((a) => (
                  <span key={a.id}>
                    موعد اليوم {formatClinicTime(a.startAt, zone)}
                    {a.reason ? ` — ${a.reason}` : ''} <AppointmentStatusBadge status={a.status} />
                    {a.arrivedAt && (a.status === 'Scheduled' || a.status === 'Confirmed') && <Badge tone="info">وصل {formatClinicTime(a.arrivedAt, zone)}</Badge>}
                  </span>
                ))}
              </div>
            )}
          </div>
        </div>
        <div className="actions">
          {openVisit ? (
            <Link className="button" to={`/visits/${openVisit.id}`}>
              {openVisit.doctor.name === me?.displayName ? 'متابعة الزيارة الجارية' : `فتح الزيارة الجارية (${openVisit.doctor.name})`}
            </Link>
          ) : waiting ? (
            <button type="button" onClick={() => void start(waiting.appointmentId)}>
              بدء الكشف
            </button>
          ) : bookable ? (
            <button type="button" onClick={() => void start(bookable.id)}>
              بدء الكشف (موعد {formatClinicTime(bookable.startAt, zone)})
            </button>
          ) : (
            <button type="button" className="secondary" onClick={() => void start(null)}>
              بدء زيارة بدون موعد
            </button>
          )}
        </div>
      </header>
      <ErrorBanner error={startError ?? intakeError} />
      <MedicalAlertStrip intake={intake} missing={missing} />

      <nav className="tabs" aria-label="أقسام ملف المريض">
        {tabs.map((t) => (
          <button key={t.key} type="button" className={`tab${tab === t.key ? ' active' : ''}`} aria-current={tab === t.key ? 'page' : undefined}
            onClick={() => setParams(t.key === 'overview' ? {} : { tab: t.key }, { replace: true })}>
            {t.label}
          </button>
        ))}
      </nav>

      {tab === 'overview' && (
        <div className="grid cols-2 align-start">
          <Section title="الشكوى الرئيسية" pad>
            <p className="prewrap">{p.chiefComplaint ?? 'لم تُسجَّل شكوى رئيسية.'}</p>
          </Section>
          <Section title="العلاجات الجارية" sub="حالات لم تكتمل بعد">
            {activeCases.length === 0 ? <EmptyState title="لا توجد حالات جارية" icon="tooth" /> : <CasesTable cases={activeCases} patientId={id} zone={zone} />}
          </Section>
          <Section title="آخر الزيارات">
            <VisitsTable visits={(visits.data ?? []).slice(0, 4)} zone={zone} />
          </Section>
          <Section title="ملخص التاريخ الطبي" actions={<button type="button" className="link" onClick={() => setParams({ tab: 'medical' })}>عرض كامل</button>} pad>
            {missing ? <p className="hint">غير مسجّل.</p> : intake ? (
              <p>{medicalAlerts(intake).join('، ') || 'لا توجد إجابات «نعم».'}{intake.lastDentalVisit ? ` — آخر زيارة لطبيب أسنان: ${intake.lastDentalVisit}` : ''}</p>
            ) : <Loading />}
          </Section>
        </div>
      )}

      {tab === 'medical' && (
        <Section title="التاريخ الطبي" sub="سجّله الاستقبال — للاطلاع فقط">
          {missing && <EmptyState title="لم يُسجَّل استبيان التاريخ الطبي بعد" icon="clipboard" />}
          {intake && (
            <table>
              <tbody>
                {medicalQuestions.map((q) => (
                  <tr key={q.key} className={intake[q.key] === true ? 'row-alert' : undefined}>
                    <th>
                      {q.label}
                      {q.femaleOnly ? <span className="hint"> (عند الانطباق)</span> : null}
                    </th>
                    <td>{intake[q.key] === true ? <Badge tone="danger">نعم</Badge> : triStateLabel(intake[q.key])}</td>
                  </tr>
                ))}
                <tr>
                  <th>آخر زيارة لطبيب الأسنان</th>
                  <td>{intake.lastDentalVisit ?? 'لم تتم الإجابة'}</td>
                </tr>
                <tr>
                  <th>آخر تحديث</th>
                  <td>{formatClinicDateTime(intake.updatedAt, zone)}</td>
                </tr>
              </tbody>
            </table>
          )}
        </Section>
      )}

      {tab === 'visits' && (
        <>
          <Section title="الزيارات">
            {visits.error ? <LoadError error={visits.error} /> : <VisitsTable visits={visits.data ?? []} zone={zone} />}
          </Section>
          <PatientTimeline url={`/api/doctor/patients/${id}/timeline`} />
        </>
      )}

      {tab === 'treatments' && (
        <Section title="الحالات العلاجية" sub="كل حالة تمتد عبر زيارة أو أكثر">
          {cases.error ? <LoadError error={cases.error} /> : (cases.data?.length ?? 0) === 0 ? <EmptyState title="لا توجد علاجات مسجلة" icon="tooth" /> : (
            <CasesTable cases={cases.data ?? []} patientId={id} zone={zone} />
          )}
        </Section>
      )}

      {tab === 'prescriptions' && <PrescriptionsTab patientId={id} />}
      {tab === 'referrals' && <ReferralsTab patientId={id} />}
    </>
  );
}

function VisitsTable({ visits, zone }: { visits: VisitListItem[]; zone: string | null | undefined }) {
  if (visits.length === 0) {
    return <EmptyState title="لا توجد زيارات" icon="calendar" />;
  }
  return (
    <table className="compact">
      <tbody>
        {visits.map((v) => (
          <tr key={v.id}>
            <td className="time-cell">{formatClinicDateTime(v.startedAt, zone)}</td>
            <td>{v.doctor.name}</td>
            <td>
              <Badge tone={v.status === 'Finalized' ? 'neutral' : 'warning'}>{visitStatusLabels[v.status]}</Badge>
            </td>
            <td>{v.treatmentCount} علاج</td>
            <td>
              <Link to={`/visits/${v.id}`}>فتح</Link>
            </td>
          </tr>
        ))}
      </tbody>
    </table>
  );
}

function CasesTable({ cases, patientId, zone }: { cases: CaseSummary[]; patientId: string; zone: string | null | undefined }) {
  return (
    <table className="compact">
      <thead>
        <tr>
          <th>الإجراء</th>
          <th>السن / المنطقة</th>
          <th>الحالة</th>
          <th>بدأها</th>
        </tr>
      </thead>
      <tbody>
        {cases.map((c) => (
          <tr key={c.id}>
            <td>
              {c.procedureCode === 'Orthodontics' ? <Link to={`/ortho/${c.id}?patientId=${patientId}`}>{c.procedureName}</Link> : c.procedureName}
              {Object.values(c.details ?? {}).length > 0 && <div className="hint">{Object.values(c.details).map(detailLabel).join(' · ')}</div>}
            </td>
            <td>{caseWhere(c.teeth, c.area) || '—'}</td>
            <td>
              <Badge tone={c.status === 'Completed' ? 'success' : c.status === 'Cancelled' ? 'neutral' : 'info'}>{caseStatusLabels[c.status]}</Badge>
            </td>
            <td>
              {c.startedBy.name}
              <div className="hint">{formatClinicDateTime(c.startedAt, zone)}</div>
            </td>
          </tr>
        ))}
      </tbody>
    </table>
  );
}

function PrescriptionsTab({ patientId }: { patientId: string }) {
  const { me } = useAuth();
  const { data, error } = useLoad<Prescription[]>(`/api/doctor/patients/${patientId}/prescriptions`);
  return (
    <Section title="روشتة العلاج">
      {error ? <LoadError error={error} /> : null}
      {data?.length === 0 && <EmptyState title="لم تُكتب روشتة العلاج لهذا المريض بعد" icon="clipboard" />}
      <div className="stack">
        {data?.map((p) => (
          <article key={p.id} className="rx-card">
            <header>
              <strong>{formatClinicDateTime(p.createdAt, me?.clinicTimezone)}</strong>
              <span className="hint">{p.doctor.name}</span>
              <Link to={`/prescriptions/${p.id}/print`}>طباعة</Link>
            </header>
            <ul>
              {p.items.map((i) => (
                <li key={i.id}>
                  <strong>{i.medicationName}</strong>
                  {i.isCustom && <> <Badge tone="warning">مخصص</Badge></>}
                  {isLocalCode(i.catalogCode) && <> <Badge tone="info">مضاف محلياً</Badge></>}
                  {[i.dosage, i.frequency, i.duration].filter(Boolean).length > 0 && <span> — {[i.dosage, i.frequency, i.duration].filter(Boolean).join(' · ')}</span>}
                  {i.instructions && <div className="hint">{i.instructions}</div>}
                </li>
              ))}
            </ul>
            {p.generalNotes && <p className="hint">{p.generalNotes}</p>}
          </article>
        ))}
      </div>
    </Section>
  );
}

function ReferralsTab({ patientId }: { patientId: string }) {
  const { me } = useAuth();
  const { data, error } = useLoad<DoctorReferral[]>(`/api/doctor/patients/${patientId}/referrals`);
  return (
    <Section title="الإحالات">
      {error ? <LoadError error={error} /> : null}
      {data?.length === 0 && <EmptyState title="لا توجد إحالات" icon="refer" />}
      <div className="stack">
        {data?.map((r) => (
          <article key={r.id} className="rx-card">
            <header>
              <strong>{referralTypeLabels[r.referralType]}</strong>
              <Badge tone="info">{referralStatusLabels[r.status]}</Badge>
              <span className="hint">
                {r.referringDoctor.name} — {formatClinicDateTime(r.createdAt, me?.clinicTimezone)}
              </span>
            </header>
            <p>{r.reason}</p>
            {r.followUpInstructions && <p className="hint">تعليمات المتابعة: {r.followUpInstructions}</p>}
            {r.notes && <p className="hint">ملاحظات الطبيب: {r.notes}</p>}
          </article>
        ))}
      </div>
    </Section>
  );
}
