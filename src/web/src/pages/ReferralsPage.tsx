import { Link, useNavigate } from 'react-router-dom';
import { appointmentStatusLabels, referralTypeLabels, type AppointmentStatus, type SalesReferral } from '../api/task3';
import { useAuth } from '../auth/AuthContext';
import { ErrorBanner } from '../components/Form';
import { EmptyState, Loading, PageHeader } from '../components/ui';
import { Icon } from '../components/ui/Icon';
import { referralBookingTarget } from '../lib/referrals';
import { formatClinicDateTime } from '../lib/time';
import { useLoad } from '../lib/useLoad';
import { useLiveReload } from '../live/LiveReload';

/**
 * FR-REF-003 / -004 (Sales / Reception and Manager): Doctor referrals with destination, reason and follow-up instructions. The Doctor's
 * notes are not part of this view at all. Owner decisions 2026-11-15: for Sales / Reception the page is simply «view and book» — every
 * referral (newest first, live: a new one shows when its notification arrives) with one «حجز موعد» that opens the normal booking form for
 * that patient; no status filter, column or dropdown, and opening or booking changes no referral status. The patient's next booking (if
 * any) is shown so a referral is not booked twice by mistake. Owner decision 2026-11-21 (Sales / Manager unification): the Manager sees
 * the very same page — the same seven columns, no status filter, column or dropdown (the statuses, the status API and the data are
 * unchanged; nothing in the UI changes a referral status).
 */
export function ReferralsPage() {
  const { me, can } = useAuth();
  const navigate = useNavigate();
  const zone = me?.clinicTimezone;
  const canBook = can('Scheduling.Appointments.Book');
  const { data, error, reload } = useLoad<SalesReferral[]>('/api/sales/referrals');
  useLiveReload(() => void reload());

  function book(r: SalesReferral) {
    const target = referralBookingTarget(r, referralTypeLabels[r.referralType]);
    navigate(target.to, { state: target.state });
  }

  return (
    <>
      <PageHeader title="تحويلات الأطباء" lead="تحويلات الأطباء تظهر هنا فور تسجيلها. احجز موعداً للمريض متى شئت؛ الحجز اختياري." />
      <ErrorBanner error={error} />
      {!data && !error && <Loading />}
      {data && data.length === 0 && <EmptyState title="لا توجد تحويلات" hint="تظهر تحويلات الأطباء هنا فور تسجيلها من الزيارة." icon="refer" />}
      {data && data.length > 0 && (
        <div className="card referrals-card">
          <div className="table-scroll">
            <table className="referrals-table no-status">
              <thead>
                <tr>
                  <th>التاريخ</th>
                  <th>المريض</th>
                  <th>الجهة</th>
                  <th>السبب</th>
                  <th>تعليمات المتابعة</th>
                  <th>الطبيب</th>
                  {canBook && <th>حجز موعد</th>}
                </tr>
              </thead>
              <tbody>
                {data.map((r) => (
                  <tr key={r.id}>
                    <td data-label="التاريخ" className="ref-date">{formatClinicDateTime(r.createdAt, zone)}</td>
                    <td data-label="المريض" className="ref-patient">
                      <Link to={`/patients/${r.patient.id}`}>
                        {r.patient.patientCode} — {r.patient.fullName}
                      </Link>
                      {r.patient.phone && <div className="hint">{r.patient.phone}</div>}
                    </td>
                    <td data-label="الجهة" className="ref-type">{referralTypeLabels[r.referralType]}</td>
                    <td data-label="السبب" className="ref-text">{r.reason}</td>
                    <td data-label="تعليمات المتابعة" className="ref-text">{r.followUpInstructions ?? '—'}</td>
                    <td data-label="الطبيب" className="ref-doctor">{r.referringDoctorName}</td>
                    {canBook && (
                      <td data-label="حجز موعد" className="ref-book">
                        {r.nextBooking && (
                          <span className="ref-next" title={appointmentStatusLabels[r.nextBooking.status as AppointmentStatus] ?? r.nextBooking.status}>
                            <Icon name="calendarCheck" size={14} /> موعد قادم: {formatClinicDateTime(r.nextBooking.startAt, zone)} — {r.nextBooking.doctorName}
                          </span>
                        )}
                        <button type="button" className="secondary ref-book-button" onClick={() => book(r)}
                          aria-label={`حجز موعد — ${r.patient.fullName}`}>
                          <Icon name="calendar" size={15} /> حجز موعد
                        </button>
                      </td>
                    )}
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </div>
      )}
    </>
  );
}
