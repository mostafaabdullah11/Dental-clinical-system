import { useState } from 'react';
import type { DailySheet } from '../../api/operations';
import type { SalesAppointment, SalesDoctorLookupItem } from '../../api/task3';
import { useAuth } from '../../auth/AuthContext';
import { shiftDays } from '../../lib/calendar';
import { clinicDayStartIso, clinicToday } from '../../lib/time';
import { useLoad } from '../../lib/useLoad';
import { useLiveReload } from '../../live/LiveReload';
import { LoadError, Loading } from '../ui';
import { Icon } from '../ui/Icon';
import { DailySheetPanel } from './DailySheetView';
import { DoctorDayTables } from './DoctorDayTables';

/**
 * The Sales / Reception home's working area (Owner decisions 2026-11-14): «الديلي شيت» full width under the home figures, then
 * «مواعيد الأطباء اليوم» — one table per Doctor. Both show the ONE day chosen in the sheet's toolbar and read the existing APIs (the
 * Daily Sheet, the appointments list, the Doctor lookup): the same records, never a second copy. Everything re-reads every 30 s, on
 * every notification, after any action here and when a Doctor opens or leaves a patient's file.
 */
export function HomeDailySheet() {
  const { me } = useAuth();
  const zone = me?.clinicTimezone;
  const today = clinicToday(zone);
  const [day, setDay] = useState(today);
  const sheet = useLoad<DailySheet>(`/api/sales/daily-sheet?date=${day}`);
  const from = encodeURIComponent(clinicDayStartIso(day, zone));
  const to = encodeURIComponent(clinicDayStartIso(shiftDays(day, 1), zone));
  const appointments = useLoad<SalesAppointment[]>(`/api/sales/appointments?from=${from}&to=${to}`);
  const doctors = useLoad<SalesDoctorLookupItem[]>('/api/sales/doctors');
  const reload = () => {
    void sheet.reload();
    void appointments.reload();
  };
  useLiveReload(reload);

  return (
    <>
      <section className="section sheet-section" id="daily-sheet" aria-labelledby="daily-sheet-title">
        <header>
          <div className="sheet-section-title">
            <span className="sheet-section-icon" aria-hidden="true">
              <Icon name="sheet" size={22} />
            </span>
            <div>
              <h2 id="daily-sheet-title">الديلي شيت</h2>
              <span className="sub">كشف يومي للمواعيد والإجراءات والمدفوعات — يُملأ تلقائياً من السجلات الفعلية.</span>
            </div>
          </div>
        </header>
        {sheet.error ? <LoadError error={sheet.error} /> : <DailySheetPanel sheet={sheet.data} day={day} onDay={setDay} onChanged={reload} />}
      </section>

      {appointments.error || doctors.error ? (
        <LoadError error={appointments.error ?? doctors.error} />
      ) : appointments.data && doctors.data ? (
        <DoctorDayTables day={day} isToday={day === today} appointments={appointments.data} doctors={doctors.data} onChanged={reload} />
      ) : (
        <Loading />
      )}
    </>
  );
}
