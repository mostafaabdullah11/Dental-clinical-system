import { useState } from 'react';
import { Link } from 'react-router-dom';
import { appointmentStatusLabels, type AppointmentStatus } from '../../api/task3';
import type { DashboardAppointment, SalesDashboard } from '../../api/task4';
import { useAuth } from '../../auth/AuthContext';
import { AddFeedbackDialog } from '../../components/feedback/FeedbackDialogs';
import { HomeDailySheet } from '../../components/operations/HomeDailySheet';
import type { PickedPatient } from '../../components/Pickers';
import { appointmentTone, Badge, EmptyState, LoadError, Loading, PageHeader, Section, ShowMoreList, StatCard } from '../../components/ui';
import { formatMoney } from '../../lib/decimal';
import { formatClinicDateTime, formatClinicTime, formatDate } from '../../lib/time';
import { useLoad } from '../../lib/useLoad';

/**
 * FR-REPORT-009: the seven numbered Sales dashboard items, in the frozen order (owner decisions of 2026-11-03). Patient arrival is shown
 * only as `arrivedAt` inside Today's Appointments — never as a status. Owner decision 2026-11-14: «الديلي شيت» (the same Daily Sheet
 * component and API as «إدارة اليوم») sits full width directly under the figures, before the dashboard lists. No attendance,
 * overtime, Doctor finance or Manager report data. Owner decision 2026-11-15: «إضافة تقييم» on each row of «مرضى بدون تقييم مسجل»
 * records the patient's words through the same dialog and feedback API as «التقييمات», then the list and its count refresh in place.
 */
export function SalesHome() {
  const { me, can } = useAuth();
  const zone = me?.clinicTimezone;
  const { data: d, error, reload } = useLoad<SalesDashboard>('/api/sales/dashboard');
  const [adding, setAdding] = useState<{ patient: PickedPatient; doctorId: string } | null>(null);
  const [savedFor, setSavedFor] = useState<string | null>(null);
  const canRecordFeedback = can('Feedback.Entries.Record');

  async function feedbackSaved() {
    setSavedFor(adding?.patient.fullName ?? null);
    setAdding(null);
    await reload();
  }

  const appointments = (rows: DashboardAppointment[]) =>
    rows.length === 0 ? (
      <EmptyState title="لا توجد مواعيد" icon="calendar" />
    ) : (
      <table>
        <thead>
          <tr>
            <th>الوقت</th>
            <th>المريض</th>
            <th>الطبيب</th>
            <th>الحالة</th>
            <th>الحضور</th>
          </tr>
        </thead>
        <tbody>
          {rows.map((a) => (
            <tr key={a.id}>
              <td className="time-cell">{formatClinicTime(a.startAt, zone)}</td>
              <td>
                <Link to={`/patients/${a.patient.id}`}>{a.patient.fullName}</Link>
              </td>
              <td>{a.doctorName}</td>
              <td>
                <Badge tone={appointmentTone(a.status)}>{appointmentStatusLabels[a.status as AppointmentStatus] ?? a.status}</Badge>
              </td>
              <td>{a.arrivedAt ? <Badge tone="success">وصل {formatClinicTime(a.arrivedAt, zone)}</Badge> : <span className="muted">—</span>}</td>
            </tr>
          ))}
        </tbody>
      </table>
    );

  return (
    <>
      <PageHeader title="الرئيسية" lead={d ? `لوحة المبيعات / الاستقبال — ${formatDate(d.today)}` : 'لوحة المبيعات / الاستقبال'} />
      {error ? <LoadError error={error} /> : null}
      {!d && !error && <Loading />}
      {d && (
        <>
          <div className="grid cols-4 home-figures">
            <StatCard label="1. مواعيد اليوم" value={d.todaysAppointments.length} icon="calendar" to="#today" />
            <StatCard label="2. عملاء محتملون جدد" value={d.newLeads.length} icon="phone" to="#leads" />
            <StatCard label="3. تحويلات جديدة" value={d.newReferrals.length} icon="refer" to="#referrals" />
            <StatCard label="4. مواعيد الغد" value={d.tomorrowsAppointments.length} icon="calendar" to="#tomorrow" />
          </div>
          <div className="grid cols-3 home-figures">
            <StatCard label="5. أقساط تقويم مستحقة غداً" value={d.tomorrowsOrthoInstallments.length} icon="money" to="#ortho" />
            <StatCard label="6. أرصدة متبقية" value={d.outstandingBalances.length} icon="wallet" tone="warning" to="#balances" />
            <StatCard label="7. مرضى بدون تقييم مسجل" value={d.patientsWithoutFeedback.length} icon="star" to="#feedback" />
          </div>
        </>
      )}

      {/* The Daily Sheet loads on its own: a dashboard failure never hides it. */}
      {can('Reports.DailySheet.Read') && <HomeDailySheet />}

      {d && (
        <>
          {/* «1. مواعيد اليوم» is shown as «مواعيد الأطباء اليوم» — one table per Doctor under the Daily Sheet (Owner decision 2026-11-14). */}
          <div className="grid cols-2">
            <div id="leads">
              <Section title="2. عملاء محتملون جدد">
                {d.newLeads.length === 0 ? (
                  <EmptyState title="لا يوجد عملاء جدد" icon="phone" />
                ) : (
                  <ShowMoreList
                    items={d.newLeads}
                    keyOf={(l) => l.id}
                    render={(l) => (
                      <>
                        <Link to={`/leads/${l.id}`}>{l.name}</Link>
                        <span className="muted">{formatClinicDateTime(l.createdAt, zone)}</span>
                      </>
                    )}
                  />
                )}
              </Section>
            </div>
            <div id="referrals">
              <Section title="3. تحويلات جديدة" sub="تحويلات لم يُحجز لمرضاها موعد بعد كتابتها — تختفي من هنا تلقائياً عند الحجز.">
                {d.newReferrals.length === 0 ? (
                  <EmptyState title="لا توجد تحويلات جديدة" hint="كل التحويلات حُجز لمرضاها موعد." icon="refer" />
                ) : (
                  <ShowMoreList
                    items={d.newReferrals}
                    keyOf={(r) => r.id}
                    render={(r) => (
                      <>
                        <Link to={`/patients/${r.patient.id}`}>{r.patient.fullName}</Link>
                        <Badge tone="info">{r.referralType}</Badge>
                      </>
                    )}
                  />
                )}
              </Section>
            </div>
          </div>

          <div id="tomorrow">
            <Section title="4. مواعيد الغد">{appointments(d.tomorrowsAppointments)}</Section>
          </div>

          <div className="grid cols-2">
            <div id="ortho">
              <Section title="5. أقساط تقويم مستحقة غداً">
                {d.tomorrowsOrthoInstallments.length === 0 ? (
                  <EmptyState title="لا توجد أقساط مستحقة غداً" icon="money" />
                ) : (
                  <ShowMoreList
                    items={d.tomorrowsOrthoInstallments}
                    keyOf={(i) => i.installmentId}
                    render={(i) => (
                      <>
                        <Link to={`/ortho/${i.caseId}?patientId=${i.patient.id}`}>{i.patient.fullName}</Link>
                        <span className="muted">
                          القسط {i.installmentNumber} — المتبقي {formatMoney(i.remaining)} ج.م
                        </span>
                      </>
                    )}
                  />
                )}
              </Section>
            </div>
            <div id="balances">
              <Section title="6. أرصدة متبقية">
                {d.outstandingBalances.length === 0 ? (
                  <EmptyState title="لا توجد أرصدة متبقية" icon="wallet" />
                ) : (
                  <ShowMoreList
                    items={d.outstandingBalances}
                    keyOf={(o) => o.patient.id}
                    render={(o) => (
                      <>
                        <Link to={`/patients/${o.patient.id}`}>{o.patient.fullName}</Link>
                        <strong>{formatMoney(o.outstanding)} ج.م</strong>
                      </>
                    )}
                  />
                )}
              </Section>
            </div>
          </div>

          <div id="feedback">
            <Section title="7. مرضى بدون تقييم مسجل" sub={`${d.patientsWithoutFeedback.length} مريض`} actions={<Link to="/feedback">التقييمات</Link>}>
              {savedFor && (
                <div className="ok home-feedback-saved" role="status">
                  تم حفظ تقييم {savedFor}، ويظهر الآن في «التقييمات المسجلة».
                </div>
              )}
              {d.patientsWithoutFeedback.length === 0 ? (
                <EmptyState title="لا يوجد مرضى بدون تقييم مسجل" icon="star" />
              ) : (
                <ShowMoreList
                  items={d.patientsWithoutFeedback}
                  keyOf={(f) => f.patient.id}
                  render={(f) => (
                    <>
                      <Link to={`/patients/${f.patient.id}`}>{f.patient.fullName}</Link>
                      <span className="home-feedback-end">
                        <span className="muted">
                          {f.doctorName} — آخر زيارة {formatClinicDateTime(f.lastVisitAt, zone)}
                        </span>
                        {canRecordFeedback && (
                          <button
                            type="button"
                            className="secondary home-feedback-add"
                            aria-label={`إضافة تقييم ${f.patient.fullName}`}
                            onClick={() => {
                              setSavedFor(null);
                              setAdding({ patient: { id: f.patient.id, patientCode: f.patient.patientCode, fullName: f.patient.fullName }, doctorId: f.doctorId });
                            }}
                          >
                            إضافة تقييم
                          </button>
                        )}
                      </span>
                    </>
                  )}
                />
              )}
            </Section>
          </div>
        </>
      )}
      {adding && <AddFeedbackDialog initial={adding} onClose={() => setAdding(null)} onSaved={feedbackSaved} />}
    </>
  );
}
