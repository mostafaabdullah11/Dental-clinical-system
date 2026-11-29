import { useState } from 'react';
import { api } from '../../api/client';
import { isOpenAppointment, type SalesAppointment } from '../../api/task3';
import { useAuth } from '../../auth/AuthContext';
import { ErrorBanner } from '../Form';
import { RescheduleDialog } from './RescheduleDialog';

// The Sales / Reception appointment actions, shared by «المواعيد» and the Sales home's per-Doctor tables (Owner decision 2026-11-14):
// the same existing endpoints and permission keys everywhere; the server still decides every transition (today-only arrival, open
// appointments only, If-Match on status changes).

export type AppointmentPanel = 'none' | 'cancel' | 'reschedule';

export interface AppointmentActions {
  error: unknown;
  panel: AppointmentPanel;
  setPanel: (panel: AppointmentPanel) => void;
  busy: boolean;
  status: (status: string, reason?: string | null) => Promise<void>;
  arrive: () => Promise<void>;
  voidArrival: () => Promise<void>;
  reschedule: (body: object) => Promise<void>;
}

export function useAppointmentActions(a: SalesAppointment, onChanged: () => void): AppointmentActions {
  const [error, setError] = useState<unknown>(null);
  const [panel, setPanel] = useState<AppointmentPanel>('none');
  const [busy, setBusy] = useState(false);

  async function run(action: () => Promise<unknown>) {
    setError(null);
    setBusy(true);
    try {
      await action();
      setPanel('none');
      onChanged();
    } catch (e) {
      setError(e);
    } finally {
      setBusy(false);
    }
  }

  return {
    error,
    panel,
    setPanel,
    busy,
    status: (s, reason = null) => run(() => api.post(`/api/sales/appointments/${a.id}/status`, { status: s, reason }, a.version)),
    arrive: () => run(() => api.post(`/api/sales/appointments/${a.id}/arrival`)),
    voidArrival: () => run(() => api.post(`/api/sales/appointments/${a.id}/arrival/void`)),
    reschedule: (body) => run(() => api.post(`/api/sales/appointments/${a.id}/reschedule`, body, a.version)),
  };
}

/**
 * The buttons a row offers, by status and permission: arrival / undo arrival, confirm, no-show, cancel, reschedule. A closed
 * appointment (in treatment, completed, cancelled, no-show, rescheduled) offers nothing. `arrivalToday` hides arrival on other days
 * (the server only accepts today's appointments).
 */
export function AppointmentActionButtons({ appointment: a, actions, arrivalToday = true, compact = false }: {
  appointment: SalesAppointment;
  actions: AppointmentActions;
  arrivalToday?: boolean;
  compact?: boolean;
}) {
  const { can } = useAuth();
  const open = isOpenAppointment(a.status);
  const secondary = compact ? 'link' : 'secondary';
  return (
    <>
      {open && arrivalToday && can('Scheduling.Arrival.Record') && !a.arrivedAt && (
        <button type="button" disabled={actions.busy} onClick={() => void actions.arrive()}>
          تسجيل الحضور
        </button>
      )}
      {open && can('Scheduling.Arrival.Void') && a.arrivedAt && (
        <button type="button" className={secondary} disabled={actions.busy} onClick={() => void actions.voidArrival()}>
          إلغاء تسجيل الحضور
        </button>
      )}
      {a.status === 'Scheduled' && can('Scheduling.Appointments.UpdateStatus') && (
        <button type="button" className="secondary" disabled={actions.busy} onClick={() => void actions.status('Confirmed')}>
          تأكيد
        </button>
      )}
      {open && can('Scheduling.Appointments.Reschedule') && (
        <button type="button" className={secondary} onClick={() => actions.setPanel('reschedule')}>
          إعادة جدولة
        </button>
      )}
      {actions.panel === 'reschedule' && (
        <RescheduleDialog appointment={a} busy={actions.busy} error={actions.error}
          onSubmit={(body) => void actions.reschedule(body)} onClose={() => actions.setPanel('none')} />
      )}
      {open && can('Scheduling.Appointments.UpdateStatus') && (
        <>
          <button type="button" className={secondary} onClick={() => actions.setPanel('cancel')}>
            إلغاء
          </button>
          <button type="button" className={secondary} disabled={actions.busy} onClick={() => void actions.status('NoShow')}>
            لم يحضر
          </button>
        </>
      )}
    </>
  );
}

/**
 * The error and the open cancel form of a row, shown under it. Owner decision 2026-11-21: «إعادة جدولة» opens a dialog with the booking
 * form's controls (no inline form in the table any more); its error stays inside the dialog.
 */
export function AppointmentActionPanel({ actions }: { appointment: SalesAppointment; actions: AppointmentActions }) {
  return (
    <>
      <ErrorBanner error={actions.error} />
      {actions.panel === 'cancel' && (
        <CancelForm onSubmit={(reason) => void actions.status('Cancelled', reason)} onClose={() => actions.setPanel('none')} />
      )}
    </>
  );
}

/** Whether a row needs its panel row under it: the cancel form, or an error of an action other than the reschedule dialog's. */
export const hasRowPanel = (actions: AppointmentActions) => actions.panel === 'cancel' || (actions.panel === 'none' && actions.error !== null);

function CancelForm({ onSubmit, onClose }: { onSubmit: (reason: string) => void; onClose: () => void }) {
  const [reason, setReason] = useState('');
  return (
    <div className="inline">
      <input value={reason} onChange={(e) => setReason(e.target.value)} placeholder="سبب الإلغاء" />
      <button type="button" onClick={() => onSubmit(reason)} disabled={!reason.trim()}>
        تأكيد الإلغاء
      </button>
      <button type="button" className="link" onClick={onClose}>
        رجوع
      </button>
    </div>
  );
}
