import { createContext, useCallback, useContext, useEffect, useMemo, useRef, useState, type ReactNode } from 'react';
import { Link, useNavigate } from 'react-router-dom';
import { api, signalUnauthenticated } from '../api/client';
import type { DoctorQueueItem, DoctorToday, VisitDetail } from '../api/task3';
import { useAuth } from '../auth/AuthContext';
import { ErrorBanner } from '../components/Form';
import { Icon } from '../components/ui/Icon';
import { isBusy, newArrivals, parseServerSentEvents } from '../lib/doctorDay';
import { formatClinicTime } from '../lib/time';

interface DoctorLive {
  /** Today's queue and appointments, kept current by the live stream. */
  today: DoctorToday | null;
  /** The live stream is connected. */
  connected: boolean;
  /** The Doctor is inside an active Visit (an editable own Visit is open on screen). */
  busy: boolean;
  /** Arrivals announced since the page opened and not dismissed yet. */
  arrivals: DoctorQueueItem[];
  dismiss: (appointmentId: string) => void;
  setActiveVisit: (visitId: string | null) => void;
  /** Starts the Visit linked to the appointment (or a walk-in Visit) and opens it. */
  startVisit: (patientId: string, appointmentId: string | null) => Promise<void>;
  refresh: () => Promise<void>;
}

const LiveContext = createContext<DoctorLive | null>(null);

/** Null outside the Doctor's shell (Sales / Manager never open the Doctor stream). */
export function useDoctorLive(): DoctorLive | null {
  return useContext(LiveContext);
}

/**
 * Reception → Doctor handoff (Owner decision 2026-10-31). One Server-Sent Events stream per Doctor tab pushes the Doctor's day
 * whenever it changes (an arrival is recorded within a second). The stream is read with fetch so a 401 ends the session and a 403
 * stops it; any other interruption reconnects with a back-off. The stream does not extend the idle session.
 */
export function DoctorLiveProvider({ children }: { children: ReactNode }) {
  const navigate = useNavigate();
  const [today, setToday] = useState<DoctorToday | null>(null);
  const [connected, setConnected] = useState(false);
  const [arrivals, setArrivals] = useState<DoctorQueueItem[]>([]);
  const [activeVisitId, setActiveVisitId] = useState<string | null>(null);
  const known = useRef<Set<string> | null>(null);

  const apply = useCallback((snapshot: DoctorToday) => {
    const fresh = newArrivals(known.current, snapshot.queue);
    const waiting = new Set(snapshot.queue.map((q) => q.appointmentId));
    known.current = waiting;
    setToday(snapshot);
    setArrivals((current) => [...current.filter((a) => waiting.has(a.appointmentId)), ...fresh]);
  }, []);

  const refresh = useCallback(async () => {
    apply(await api.get<DoctorToday>('/api/doctor/today'));
  }, [apply]);

  useEffect(() => {
    void refresh().catch(() => undefined);
    const controller = new AbortController();
    let stopped = false;
    let failures = 0;

    async function run() {
      while (!stopped) {
        try {
          const response = await fetch('/api/doctor/today/stream', {
            credentials: 'same-origin', cache: 'no-store', headers: { Accept: 'text/event-stream' }, signal: controller.signal,
          });
          if (response.status === 401) {
            signalUnauthenticated();
            return;
          }
          if (response.status === 403 || response.status === 404) {
            return;
          }
          if (!response.ok || !response.body) {
            throw new Error(`stream ${response.status}`);
          }
          setConnected(true);
          failures = 0;
          const reader = response.body.pipeThrough(new TextDecoderStream()).getReader();
          let buffer = '';
          for (;;) {
            const { value, done } = await reader.read();
            if (done) {
              break;
            }
            const parsed = parseServerSentEvents(buffer + value);
            buffer = parsed.rest;
            parsed.events.filter((e) => e.event === 'today').forEach((e) => apply(JSON.parse(e.data) as DoctorToday));
          }
        } catch {
          if (stopped) {
            return;
          }
          failures += 1;
        }
        setConnected(false);
        await new Promise((resolve) => window.setTimeout(resolve, failures === 0 ? 1000 : Math.min(30_000, 2000 * failures)));
      }
    }

    void run();
    return () => {
      stopped = true;
      controller.abort();
    };
  }, [apply, refresh]);

  const startVisit = useCallback(async (patientId: string, appointmentId: string | null) => {
    const visit = await api.post<VisitDetail>('/api/doctor/visits', { patientId, appointmentId });
    navigate(`/visits/${visit.id}`);
  }, [navigate]);

  const value = useMemo<DoctorLive>(() => ({
    today,
    connected,
    busy: isBusy(activeVisitId),
    arrivals,
    dismiss: (id) => setArrivals((current) => current.filter((a) => a.appointmentId !== id)),
    setActiveVisit: setActiveVisitId,
    startVisit,
    refresh,
  }), [today, connected, activeVisitId, arrivals, startVisit, refresh]);

  return <LiveContext.Provider value={value}>{children}</LiveContext.Provider>;
}

/**
 * New arrivals. Idle Doctor: a prominent banner with «بدء الكشف» / «فتح ملف المريض» (one click; the record is never opened
 * automatically, so record access stays the Doctor's own action). Busy Doctor: a small notice only — the active Visit is never
 * replaced or interrupted and its unsaved work stays as it is.
 */
export function ArrivalNotices() {
  const live = useDoctorLive();
  const { me } = useAuth();
  const [error, setError] = useState<unknown>(null);
  const zone = me?.clinicTimezone;

  const arrivals = live?.arrivals ?? [];
  const busy = live?.busy ?? false;
  const dismiss = live?.dismiss;

  // A busy Doctor's notices fade after a short while; the patient stays in the queue.
  useEffect(() => {
    if (!busy || arrivals.length === 0 || !dismiss) {
      return;
    }
    const timer = window.setTimeout(() => arrivals.forEach((a) => dismiss(a.appointmentId)), 12_000);
    return () => window.clearTimeout(timer);
  }, [busy, arrivals, dismiss]);

  if (!live || arrivals.length === 0) {
    return null;
  }

  const text = (a: DoctorQueueItem) => `وصل ${a.patient.fullName} — موعد ${formatClinicTime(a.startAt, zone)}`;

  if (busy) {
    return (
      <div className="toast-stack" role="status" aria-live="polite">
        {arrivals.map((a) => (
          <div key={a.appointmentId} className="toast">
            <Icon name="bell" size={18} />
            <span>{text(a)}</span>
            <Link to="/queue">القائمة</Link>
            <button type="button" className="icon-button" aria-label="إغلاق" onClick={() => live.dismiss(a.appointmentId)}>
              ×
            </button>
          </div>
        ))}
      </div>
    );
  }

  return (
    <div className="arrival-stack" role="status" aria-live="assertive">
      <ErrorBanner error={error} />
      {arrivals.map((a) => (
        <div key={a.appointmentId} className="arrival-banner">
          <span className="arrival-icon" aria-hidden="true">
            <Icon name="bell" />
          </span>
          <div className="arrival-text">
            <strong>{text(a)}</strong>
            <span>
              وصل الساعة {formatClinicTime(a.arrivedAt, zone)}
              {a.reason ? ` — ${a.reason}` : ''}
            </span>
          </div>
          <div className="actions">
            <button
              type="button"
              onClick={() => {
                setError(null);
                live.startVisit(a.patient.id, a.appointmentId).catch((e: unknown) => {
                  setError(e);
                  void live.refresh();
                });
              }}
            >
              بدء الكشف
            </button>
            <Link className="button secondary" to={`/patients/${a.patient.id}`} onClick={() => live.dismiss(a.appointmentId)}>
              فتح ملف المريض
            </Link>
            <button type="button" className="ghost" onClick={() => live.dismiss(a.appointmentId)}>
              لاحقاً
            </button>
          </div>
        </div>
      ))}
    </div>
  );
}

/** The live connection state, shown discreetly in the Doctor's top bar. */
export function LiveIndicator() {
  const live = useDoctorLive();
  if (!live) {
    return null;
  }
  return (
    <span className={`live-dot${live.connected ? ' on' : ''}`} title={live.connected ? 'متصل — التحديث فوري' : 'جارٍ إعادة الاتصال…'}>
      {live.connected ? 'مباشر' : 'غير متصل'}
    </span>
  );
}
