import { useEffect, useState } from 'react';
import { Link } from 'react-router-dom';
import { api } from '../../api/client';
import { appointmentStatusLabels, type SalesAppointment } from '../../api/task3';
import type { PagedResult, PatientListItem } from '../../api/types';
import { useAuth } from '../../auth/AuthContext';
import { shiftDays } from '../../lib/calendar';
import { checkInOptions } from '../../lib/dailySheet';
import { clinicDayStartIso, clinicToday, formatClinicTime } from '../../lib/time';
import type { RegisteredPatientRef } from '../../lib/salesPatients';
import { ErrorBanner } from '../Form';
import { appointmentTone, Badge, Loading } from '../ui';
import { Icon } from '../ui/Icon';
import { AddToToday, SheetRegisterDialog } from './SheetPatientActions';

/** Typing pauses this long before the registered patients are searched (the search API allows 60 calls a minute per user). */
const SearchDelayMs = 400;

/**
 * The sheet search's patient check-in (Owner decision 2026-11-14): the registered patients matching name, code or phone, each with
 * their appointments of the clinic's today. «تسجيل حضور» is an explicit click on one appointment and goes through the existing
 * arrival workflow (POST …/arrival: today only, open appointments only, one live arrival — the server refuses a duplicate), which
 * also puts the patient in the Doctor's waiting queue. Typing or opening a result never records anything.
 * Owner decision 2026-11-15: when the search finds nobody, «لم يتم العثور على المريض» offers «تسجيل مريض جديد» (the shared registration in a
 * dialog, started with what was typed; it registers the patient only), and the new patient is searched at once by code. A registered
 * patient with no appointment today can be «إضافة لليوم»: a regular appointment now + the arrival (both existing APIs, explicit clicks).
 */
export function PatientCheckIn({ query, onChanged, onQuery }: { query: string; onChanged: () => void; onQuery?: (query: string) => void }) {
  const { me, can } = useAuth();
  const zone = me?.clinicTimezone;
  const today = clinicToday(zone);
  const term = query.trim();
  const [found, setFound] = useState<PatientListItem[] | null>(null);
  const [appointments, setAppointments] = useState<SalesAppointment[]>([]);
  const [error, setError] = useState<unknown>(null);
  const [busy, setBusy] = useState<string | null>(null);
  const [done, setDone] = useState<string | null>(null);
  const [round, setRound] = useState(0);
  const [registering, setRegistering] = useState(false);
  const [justRegistered, setJustRegistered] = useState<RegisteredPatientRef | null>(null);
  const [addingFor, setAddingFor] = useState<string | null>(null);
  const canRegister = can('Patients.Register');
  const canWalkIn = can('Scheduling.Appointments.Book') && can('Scheduling.Arrival.Record');

  useEffect(() => {
    setFound(null);
    setError(null);
    setDone(null);
    if (term.length < 2) {
      return;
    }
    let current = true;
    const timer = window.setTimeout(() => {
      const from = encodeURIComponent(clinicDayStartIso(today, zone));
      const to = encodeURIComponent(clinicDayStartIso(shiftDays(today, 1), zone));
      Promise.all([
        api.post<PagedResult<PatientListItem>>('/api/sales/patients/search', { query: term, page: 1, pageSize: 8 }),
        api.get<SalesAppointment[]>(`/api/sales/appointments?from=${from}&to=${to}`),
      ]).then(
        ([patients, todays]) => {
          if (current) {
            setFound(patients.items);
            setAppointments(todays);
          }
        },
        (e) => current && setError(e),
      );
    }, SearchDelayMs);
    return () => {
      current = false;
      window.clearTimeout(timer);
    };
  }, [term, today, zone]);

  // After an arrival only today's appointments are re-read (the found patients are the same).
  useEffect(() => {
    if (round === 0) {
      return;
    }
    const from = encodeURIComponent(clinicDayStartIso(today, zone));
    const to = encodeURIComponent(clinicDayStartIso(shiftDays(today, 1), zone));
    api.get<SalesAppointment[]>(`/api/sales/appointments?from=${from}&to=${to}`).then(setAppointments, setError);
  }, [round, today, zone]);

  if (term.length < 2) {
    return null;
  }

  function registered(patient: RegisteredPatientRef) {
    setRegistering(false);
    setJustRegistered(patient);
    onQuery?.(patient.patientCode);
  }

  async function arrive(appointment: SalesAppointment, patient: PatientListItem) {
    setBusy(appointment.id);
    setError(null);
    setDone(null);
    try {
      await api.post(`/api/sales/appointments/${appointment.id}/arrival`);
      setDone(`تم تسجيل حضور ${patient.fullName} — أصبح في قائمة انتظار ${appointment.doctor.name}.`);
      onChanged();
    } catch (e) {
      setError(e);
    } finally {
      setBusy(null);
      setRound((r) => r + 1);
    }
  }

  return (
    <div className="checkin-panel" aria-live="polite">
      <div className="checkin-head">
        <Icon name="userCheck" size={18} />
        <strong>المرضى المسجلون المطابقون</strong>
        <span className="muted">تسجيل الحضور لمواعيد اليوم</span>
      </div>
      <ErrorBanner error={error} />
      {done && (
        <p className="ok" role="status">
          {done}
        </p>
      )}
      {justRegistered && term === justRegistered.patientCode && !done && (
        <p className="ok" role="status">
          تم تسجيل المريض {justRegistered.fullName} برقم الملف {justRegistered.patientCode}. لم يُحجز له موعد؛ إذا كان
          في العيادة الآن اضغط «إضافة لليوم».
        </p>
      )}
      {!found && !error && <Loading label="جارٍ البحث عن المريض…" />}
      {found && found.length === 0 && (
        <div className="checkin-none">
          <div>
            <strong>لم يتم العثور على المريض</strong>
            <span className="muted">لا يوجد مريض مسجل بهذا الاسم أو الكود أو الرقم.</span>
          </div>
          {canRegister && (
            <button type="button" onClick={() => setRegistering(true)}>
              <Icon name="plus" size={16} /> تسجيل مريض جديد
            </button>
          )}
        </div>
      )}
      {found && found.length > 0 && (
        <ul className="checkin-list">
          {found.map((p) => {
            const options = checkInOptions(appointments, p.id);
            return (
              <li key={p.id}>
                <div className="checkin-patient">
                  <Link to={`/patients/${p.id}`} className="sheet-name">{p.fullName}</Link>
                  <span className="checkin-code ltr">{p.patientCode}</span>
                  {p.phone && <span className="ltr phone-number">{p.phone}</span>}
                </div>
                <div className="checkin-appointments">
                  {options.length === 0 && addingFor !== p.id && (
                    <>
                      <span className="muted">لا يوجد موعد اليوم</span>
                      <div className="checkin-actions">
                      {canWalkIn && (
                        <button type="button" onClick={() => { setDone(null); setAddingFor(p.id); }}>
                          <Icon name="userCheck" size={16} /> إضافة لليوم
                        </button>
                      )}
                      {can('Scheduling.Appointments.Book') && (
                        <Link className="button secondary" to={`/appointments?patientId=${encodeURIComponent(p.id)}`}>
                          <Icon name="calendar" size={15} /> حجز موعد
                        </Link>
                      )}
                      </div>
                    </>
                  )}
                  {options.length === 0 && addingFor === p.id && (
                    <AddToToday patient={p} onCancel={() => setAddingFor(null)}
                      onDone={(message) => {
                        setAddingFor(null);
                        setDone(message);
                        onChanged();
                        setRound((r) => r + 1);
                      }} />
                  )}
                  {options.map(({ appointment: a, action }) => (
                    <div key={a.id} className="checkin-appointment">
                      <span className="checkin-when">
                        {formatClinicTime(a.startAt, zone)} · {a.doctor.name}
                      </span>
                      <Badge tone={appointmentTone(a.status)}>{appointmentStatusLabels[a.status] ?? a.status}</Badge>
                      {action === 'arrived' && a.arrivedAt && <Badge tone="success">وصل {formatClinicTime(a.arrivedAt, zone)}</Badge>}
                      {action === 'arrive' && can('Scheduling.Arrival.Record') && (
                        <button type="button" disabled={busy === a.id} onClick={() => void arrive(a, p)}>
                          <Icon name="userCheck" size={16} /> {busy === a.id ? 'جارٍ التسجيل…' : 'تسجيل حضور'}
                        </button>
                      )}
                    </div>
                  ))}
                </div>
              </li>
            );
          })}
        </ul>
      )}
      {registering && (
        <SheetRegisterDialog term={term} onClose={() => setRegistering(false)} onRegistered={registered}
          onUseExisting={(existing) => {
            setRegistering(false);
            onQuery?.(existing.patientCode);
          }} />
      )}
    </div>
  );
}
