import { useEffect, useState } from 'react';
import { api } from '../../api/client';
import {
  detailLabel, referralTypeLabels,
  type DoctorAppointment, type DoctorReferral, type FixedLab, type Prescription, type VisitDetail,
} from '../../api/task3';
import type { DoctorInstallmentPlan } from '../../api/task4';
import { useAuth } from '../../auth/AuthContext';
import { monthlyAmount, subtractMoney, sumMoney } from '../../lib/decimal';
import { costLabel, installmentProcedures } from '../../lib/procedures';
import { formatClinicDateTime } from '../../lib/time';
import { Badge } from '../ui';
import { caseWhere } from '../../lib/teeth';

interface Extras {
  labs: Record<string, FixedLab>;
  plans: Record<string, DoctorInstallmentPlan>;
  prescriptions: Prescription[];
  referrals: DoctorReferral[];
  nextAppointments: DoctorAppointment[];
}

/** Everything the Visit will finalize, in one place (work items, patient total, prescription, referral, next appointment). */
export function useVisitExtras(visit: VisitDetail, refreshKey: number): Extras | null {
  const [extras, setExtras] = useState<Extras | null>(null);
  useEffect(() => {
    let cancelled = false;
    const priced = visit.treatments.filter((t) => t.ownPricing);
    const fixed = priced.filter((t) => t.case.labModel === 'Fixed');
    const prosthetic = priced.filter((t) => installmentProcedures.includes(t.case.procedureCode));
    void (async () => {
      const [labs, plans, prescriptions, referrals, appointments] = await Promise.all([
        Promise.all(fixed.map((t) => api.get<FixedLab>(`/api/doctor/fixed-lab/${t.case.id}`).catch(() => null))),
        Promise.all(prosthetic.map((t) => api.get<DoctorInstallmentPlan>(`/api/doctor/installment-plans/${t.case.id}`).catch(() => null))),
        api.get<Prescription[]>(`/api/doctor/patients/${visit.patient.id}/prescriptions`).catch(() => []),
        api.get<DoctorReferral[]>(`/api/doctor/patients/${visit.patient.id}/referrals`).catch(() => []),
        api.get<DoctorAppointment[]>(`/api/doctor/appointments?from=${encodeURIComponent(visit.startedAt)}`).catch(() => []),
      ]);
      if (cancelled) {
        return;
      }
      setExtras({
        labs: Object.fromEntries(labs.filter((l): l is FixedLab => l !== null).map((l) => [l.treatmentCaseId, l])),
        plans: Object.fromEntries(plans.filter((p): p is DoctorInstallmentPlan => p !== null).map((p) => [p.treatmentCaseId, p])),
        prescriptions: prescriptions.filter((p) => p.visitId === visit.id),
        referrals: referrals.filter((r) => r.referringDoctor.id === visit.doctor.id && r.createdAt >= visit.startedAt),
        nextAppointments: appointments.filter((a) => a.patient.id === visit.patient.id && a.id !== visit.appointmentId
          && (a.status === 'Scheduled' || a.status === 'Confirmed') && a.startAt > visit.startedAt),
      });
    })();
    return () => {
      cancelled = true;
    };
  }, [visit, refreshKey]);
  return extras;
}

/** Problems that would stop the finalization (the server enforces them too), in plain Arabic. */
export function finalizeBlockers(visit: VisitDetail, extras: Extras | null): string[] {
  const blockers: string[] = [];
  for (const t of visit.treatments) {
    if (t.ownPricing && t.case.labModel === 'Fixed' && extras && !extras.labs[t.case.id]?.entered) {
      blockers.push(`أدخل ${costLabel(t.case.procedureCode)} لـ «${t.case.procedureName}» قبل الإنهاء (اكتب 0 إذا لم توجد تكلفة).`);
    }
  }
  return blockers;
}

/**
 * The review before finalization (Owner decision 2026-10-31). The patient total and the internal Lab Cost are shown apart: the lab
 * amount is internal accounting and is never added to what the patient pays.
 */
export function VisitSummary({ visit, extras }: { visit: VisitDetail; extras: Extras | null }) {
  const { me } = useAuth();
  const zone = me?.clinicTimezone;
  const lines = visit.treatments.map((t) => ({
    key: t.recordId,
    name: t.case.procedureName,
    where: caseWhere(t.case.teeth, t.case.area) || '—',
    details: Object.values(t.case.details ?? {}).map(detailLabel).join(' · '),
    price: t.ownPricing?.price ?? null,
    discount: t.ownPricing?.discount ?? null,
    total: t.ownPricing ? subtractMoney(t.ownPricing.price, t.ownPricing.discount) : null,
    caseId: t.case.id,
    code: t.case.procedureCode,
  }));
  const consultation = visit.consultationLine;
  const totals = [...lines.map((l) => l.total).filter((v): v is string => v !== null),
    ...(consultation ? [subtractMoney(consultation.fee, consultation.discount)] : [])];
  const fixed = visit.treatments.filter((t) => t.ownPricing && t.case.labModel === 'Fixed');

  return (
    <div className="visit-summary">
      <table className="summary-table">
        <thead>
          <tr>
            <th>العلاج</th>
            <th>السن / المنطقة</th>
            <th className="num">السعر</th>
            <th className="num">الخصم</th>
            <th className="num">إجمالي المريض</th>
          </tr>
        </thead>
        <tbody>
          {lines.map((l) => (
            <tr key={l.key}>
              <td>
                <strong>{l.name}</strong>
                {l.details && <div className="hint">{l.details}</div>}
                {installmentProcedures.includes(l.code) && extras?.plans[l.caseId]?.months && l.total && (
                  <div className="hint">
                    تقسيط على {extras.plans[l.caseId]!.months} شهر — قسط شهري ≈ {monthlyAmount(l.total, extras.plans[l.caseId]!.months!)} ج.م
                  </div>
                )}
              </td>
              <td>{l.where}</td>
              <td className="num">{l.price ?? <span className="muted">بدون سعر</span>}</td>
              <td className="num">{l.discount ?? '—'}</td>
              <td className="num">{l.total ?? '—'}</td>
            </tr>
          ))}
          {consultation && (
            <tr>
              <td>
                <strong>كشف</strong>
              </td>
              <td>—</td>
              <td className="num">{consultation.fee}</td>
              <td className="num">{consultation.discount}</td>
              <td className="num">{subtractMoney(consultation.fee, consultation.discount)}</td>
            </tr>
          )}
          {lines.length === 0 && !consultation && (
            <tr>
              <td colSpan={5} className="muted">
                لا توجد بنود في هذه الزيارة.
              </td>
            </tr>
          )}
        </tbody>
        <tfoot>
          <tr>
            <th colSpan={4}>إجمالي ما يدفعه المريض عن هذه الزيارة</th>
            <th className="num">{sumMoney(totals)} ج.م</th>
          </tr>
        </tfoot>
      </table>

      {fixed.length > 0 && (
        <div className="internal-box">
          <h4>
            مصاريف المعمل / الزراعة <Badge tone="warning">داخلية — لا تُضاف لإجمالي المريض</Badge>
          </h4>
          <ul className="list-plain">
            {fixed.map((t) => {
              const lab = extras?.labs[t.case.id];
              return (
                <li key={t.recordId}>
                  {t.case.procedureName} — {costLabel(t.case.procedureCode)}:{' '}
                  {lab?.entered ? <strong>{lab.currentAmount} ج.م</strong> : <Badge tone="danger">لم تُدخل — مطلوبة قبل الإنهاء</Badge>}
                </li>
              );
            })}
          </ul>
        </div>
      )}

      <dl className="summary-facts">
        <div>
          <dt>روشتة العلاج</dt>
          <dd>
            {extras?.prescriptions.length
              ? extras.prescriptions.map((p) => p.items.map((i) => i.medicationName).join('، ')).join(' | ')
              : 'لا توجد'}
          </dd>
        </div>
        <div>
          <dt>التحويل</dt>
          <dd>{extras?.referrals.length ? extras.referrals.map((r) => `${referralTypeLabels[r.referralType]} — ${r.reason}`).join(' | ') : 'لا يوجد'}</dd>
        </div>
        <div>
          <dt>الموعد القادم</dt>
          <dd>
            {extras?.nextAppointments.length
              ? extras.nextAppointments.map((a) => `${formatClinicDateTime(a.startAt, zone)} — ${a.reason}`).join(' | ')
              : 'لا يوجد'}
          </dd>
        </div>
      </dl>
    </div>
  );
}
