import { useEffect, useState } from 'react';
import { ApiError, api } from '../../api/client';
import {
  caseStatusLabels, detailLabel, label, orthoAreasOf, stepLabels,
  type CaseSummary, type FixedLab, type NamedRef, type OrthoCase, type TreatmentRecord, type VisitDetail,
} from '../../api/task3';
import type { DoctorInstallmentPlan } from '../../api/task4';
import { useAuth } from '../../auth/AuthContext';
import { isDecimalText, monthlyAmount, subtractMoney, toTwoDecimals } from '../../lib/decimal';
import { costLabel, installmentProcedures, multiVisitProcedures } from '../../lib/procedures';
import { formatClinicDateTime } from '../../lib/time';
import { useLoad } from '../../lib/useLoad';
import { ErrorBanner } from '../Form';
import { Badge } from '../ui';
import { DatePicker } from '../ui/DatePicker';
import { ToggleChip } from './AddTreatmentPanel';
import { DiscountEditor } from './DiscountEditor';
import { caseWhere } from '../../lib/teeth';
import { formatDisplayDate } from '../../lib/calendar';
import { canalProblem, canalRequest, canalRows, type CanalRow } from '../../lib/canals';
import { emptyImplantCosts, implantCostBody, implantCostProblem, implantPartsText, rootCanalSteps } from '../../lib/treatmentDraft';
import { formatMoney } from '../../lib/decimal';
import { ImplantCostFields } from './ImplantCostFields';
import { CanalEditor } from './CanalEditor';

const invalid = () => new ApiError(400, 'validation_failed');

/** One treatment record of the Visit: case details, steps, canals, implant, own pricing and the Fixed Lab entry. */
export function TreatmentCard({ visit, record, onChanged, reload, onCaseDataSaved }: {
  visit: VisitDetail;
  record: TreatmentRecord;
  onChanged: (v: VisitDetail) => void;
  reload: () => Promise<void>;
  /** Lab cost or installment months saved (they live outside the Visit DTO): the Visit summary refreshes. */
  onCaseDataSaved?: () => void;
}) {
  const c = record.case;
  const editable = visit.canEdit && record.doctor.id === visit.doctor.id;
  const [error, setError] = useState<unknown>(null);

  async function run(action: () => Promise<VisitDetail>) {
    setError(null);
    try {
      onChanged(await action());
    } catch (e) {
      setError(e);
    }
  }

  const where = caseWhere(c.teeth, c.area);
  return (
    <article className="card treatment" id={`work-${record.recordId}`}>
      <header className="treatment-head">
        <div>
          <h3>{c.procedureName}</h3>
          <div className="chips">
            {where && <span className="chip strong">{where}</span>}
            {Object.entries(c.details ?? {}).map(([k, v]) => (
              <span key={k} className="chip" title={label(k)}>
                {detailLabel(v)}
              </span>
            ))}
            {!record.startedInThisVisit && <span className="chip info">متابعة حالة بدأت سابقاً</span>}
          </div>
        </div>
        <Badge tone={c.status === 'Completed' ? 'success' : c.status === 'Cancelled' ? 'neutral' : 'info'}>{caseStatusLabels[c.status]}</Badge>
      </header>
      <p className="hint">
        بدأها: {c.startedBy.name}
        {record.doctor.id !== visit.doctor.id && ` — سجّل هذا العمل: ${record.doctor.name}`}
      </p>
      <ErrorBanner error={error} />

      {editable && <CaseStatus visitId={visit.id} caseRow={c} onChanged={onChanged} />}

      {c.procedureCode === 'RootCanal' && (
        <RootCanal visit={visit} record={record} editable={editable} run={run} />
      )}
      {c.procedureCode === 'Implant' && (
        <ImplantForm visitId={visit.id} record={record} editable={editable} run={run} />
      )}
      {c.procedureCode === 'Orthodontics' && <OrthoTerms caseId={c.id} />}

      {editable && <Pricing record={record} onChanged={onChanged} reload={reload} />}
      {!editable && record.ownPricing && (
        <p>
          السعر: {record.ownPricing.price} ج.م — الخصم: {record.ownPricing.discount} ج.م — الإجمالي:{' '}
          {subtractMoney(record.ownPricing.price, record.ownPricing.discount)} ج.م
        </p>
      )}
      {installmentProcedures.includes(c.procedureCode) && record.ownPricing && (
        <InstallmentMonths caseId={c.id} editable={editable} total={subtractMoney(record.ownPricing.price, record.ownPricing.discount)} onSaved={onCaseDataSaved} />
      )}
      {c.labModel === 'Fixed' && record.ownPricing && (
        <FixedLabEntry caseId={c.id} title={costLabel(c.procedureCode)} implant={c.procedureCode === 'Implant'} editable={visit.canEdit} onSaved={onCaseDataSaved} />
      )}
      {multiVisitProcedures.includes(c.procedureCode) && <CaseJourney caseId={c.id} visitId={visit.id} />}
    </article>
  );
}

interface CaseDetail {
  visits: { visitId: string; recordId: string; doctor: NamedRef; startedAt: string; visitStatus: string }[];
}

/** Visit ≠ Case: the Visits this case has spanned so far (derived from the existing records; no stage is stored). */
function CaseJourney({ caseId, visitId }: { caseId: string; visitId: string }) {
  const { me } = useAuth();
  const { data } = useLoad<CaseDetail>(`/api/doctor/treatment-cases/${caseId}`);
  if (!data || data.visits.length === 0) {
    return null;
  }
  return (
    <div className="subsection case-journey">
      <h4>مسار الحالة</h4>
      <ol>
        {data.visits.map((v, i) => (
          <li key={v.recordId} className={v.visitId === visitId ? 'current' : undefined}>
            <span>زيارة {i + 1}</span>
            <span className="hint">
              {formatClinicDateTime(v.startedAt, me?.clinicTimezone)} — {v.doctor.name}
              {v.visitId === visitId ? ' (هذه الزيارة)' : ''}
            </span>
          </li>
        ))}
      </ol>
    </div>
  );
}

/**
 * Owner decision 2026-10-31: the Doctor enters the prosthetic case's installment months (optional) before the case's first charge.
 * Reception later sees the resulting monthly plan to collect; it is computed from the patient total, never from the lab cost.
 */
function InstallmentMonths({ caseId, editable, total, onSaved }: { caseId: string; editable: boolean; total: string; onSaved?: () => void }) {
  const [plan, setPlan] = useState<DoctorInstallmentPlan | null>(null);
  const [months, setMonths] = useState('');
  const [error, setError] = useState<unknown>(null);
  const [saved, setSaved] = useState(false);

  useEffect(() => {
    api.get<DoctorInstallmentPlan>(`/api/doctor/installment-plans/${caseId}`).then((p) => {
      setPlan(p);
      setMonths(p.months ? String(p.months) : '');
    }, setError);
  }, [caseId]);

  async function save(value: number | null) {
    setError(null);
    setSaved(false);
    try {
      const p = await api.put<DoctorInstallmentPlan>(`/api/doctor/installment-plans/${caseId}`, { months: value });
      setPlan(p);
      setMonths(p.months ? String(p.months) : '');
      setSaved(true);
      onSaved?.();
    } catch (e) {
      setError(e);
    }
  }

  const count = Number(months);
  const valid = /^\d{1,3}$/.test(months) && count >= 1 && count <= 120;
  const preview = valid ? monthlyAmount(total, count) : null;

  return (
    <div className="subsection installment-box">
      <h4>التقسيط للمريض</h4>
      {plan?.locked || !editable ? (
        <p>
          {plan?.months ? `عدد شهور التقسيط: ${plan.months} — القسط الشهري ≈ ${monthlyAmount(total, plan.months)} ج.م` : 'بدون تقسيط.'}
          {plan?.locked && <span className="hint"> (ثابتة بعد إنهاء الزيارة)</span>}
        </p>
      ) : (
        <div className="inline wrap">
          <label className="field">
            <span>عدد شهور التقسيط (اختياري)</span>
            <input type="number" min={1} max={120} value={months} onChange={(e) => setMonths(e.target.value)} placeholder="بدون تقسيط" className="short" />
          </label>
          <button type="button" className="secondary" disabled={!valid || count === plan?.months} onClick={() => void save(count)}>
            حفظ الشهور
          </button>
          {plan?.months && (
            <button type="button" className="link" onClick={() => void save(null)}>
              إلغاء التقسيط
            </button>
          )}
          {preview && (
            <span className="total-preview">
              القسط الشهري ≈ <strong>{preview}</strong> ج.م
            </span>
          )}
        </div>
      )}
      <p className="hint">يراه الاستقبال للتحصيل بعد إنهاء الزيارة. يُحسب من إجمالي المريض فقط ولا علاقة له بمصاريف المعمل.</p>
      {saved && <div className="ok">تم حفظ شهور التقسيط.</div>}
      <ErrorBanner error={error} />
    </div>
  );
}

function CaseStatus({ visitId, caseRow, onChanged }: { visitId: string; caseRow: CaseSummary; onChanged: (v: VisitDetail) => void }) {
  const [error, setError] = useState<unknown>(null);
  async function change(status: string) {
    setError(null);
    try {
      onChanged(await api.put<VisitDetail>(`/api/doctor/visits/${visitId}/cases/${caseRow.id}/status`, { status }, caseRow.version));
    } catch (e) {
      setError(e);
    }
  }
  return (
    <div className="inline">
      <label className="field">
        <span>حالة العلاج</span>
        <select value={caseRow.status} onChange={(e) => void change(e.target.value)}>
          {(['Planned', 'Active', 'Completed', 'Cancelled'] as const).map((s) => (
            <option key={s} value={s}>
              {caseStatusLabels[s]}
            </option>
          ))}
        </select>
      </label>
      <ErrorBanner error={error} />
    </div>
  );
}

function RootCanal({ visit, record, editable, run }: {
  visit: VisitDetail;
  record: TreatmentRecord;
  editable: boolean;
  run: (action: () => Promise<VisitDetail>) => Promise<void>;
}) {
  const caseId = record.case.id;
  const complete = (code: string) => run(() => api.post<VisitDetail>(`/api/doctor/visits/${visit.id}/cases/${caseId}/steps/${code}/complete`));

  return (
    <div className="subsection">
      <h4>خطوات علاج العصب</h4>
      <ul>
        {record.steps.map((s) => (
          <li key={s.id}>
            {stepLabels[s.stepCode] ?? s.stepCode}: {s.status === 'Completed' ? `تمت (${s.completedBy?.name ?? ''})` : 'لم تتم'}{' '}
            {editable && s.status === 'Pending' && rootCanalSteps.includes(s.stepCode) && (
              <button type="button" className="link" onClick={() => void complete(s.stepCode)}>
                إتمام
              </button>
            )}
          </li>
        ))}
      </ul>
      {!editable && visit.isOwn && visit.status === 'Finalized' && <RootCanalCorrections visit={visit} record={record} run={run} />}
      <CanalLengths visit={visit} record={record} editable={editable} run={run} />
    </div>
  );
}

/**
 * «قياسات القنوات» (Owner decision 2026-11-01): canals are just numbered قناة 1 … قناة 5, each with its working length in mm — no
 * anatomical names, no final file size. New canals can be added (up to five) and removed before saving; a saved canal stays as
 * clinical history and only its length can be changed.
 */
function CanalLengths({ visit, record, editable, run }: {
  visit: VisitDetail;
  record: TreatmentRecord;
  editable: boolean;
  run: (action: () => Promise<VisitDetail>) => Promise<void>;
}) {
  const [rows, setRows] = useState<CanalRow[]>(() => canalRows(record.measurements));
  const [problem, setProblem] = useState<string | null>(null);

  useEffect(() => {
    setRows(canalRows(record.measurements));
  }, [record.measurements]);

  function save() {
    const blocking = canalProblem(rows);
    setProblem(blocking);
    if (!blocking) {
      void run(() => api.put<VisitDetail>(`/api/doctor/visits/${visit.id}/cases/${record.case.id}/canal-measurements`, canalRequest(rows)));
    }
  }

  return (
    <>
      <CanalEditor rows={rows} onRows={setRows} editable={editable} />
      {problem && (
        <div className="error" role="alert">
          {problem}
        </div>
      )}
      {editable && (
        <div className="canal-actions">
          <button type="button" onClick={save} disabled={rows.length === 0}>
            حفظ القياسات
          </button>
        </div>
      )}
    </>
  );
}

/** FR-CLN-014: the own Doctor's audited correction of a step or canal recorded in this finalized Visit. */
function RootCanalCorrections({ visit, record, run }: {
  visit: VisitDetail;
  record: TreatmentRecord;
  run: (action: () => Promise<VisitDetail>) => Promise<void>;
}) {
  const [lengths, setLengths] = useState<Record<string, string>>({});
  const [reason, setReason] = useState('');
  const correct = (body: object) => run(() => api.post<VisitDetail>(`/api/doctor/visits/${visit.id}/corrections`, { ...body, reason: reason.trim() || null }));
  const steps = record.steps.filter((s) => s.status === 'Completed' && s.completedInVisitId === visit.id);
  const canals = record.measurements.filter((m) => m.recordedInVisitId === visit.id);
  if (steps.length === 0 && canals.length === 0) {
    return null;
  }
  return (
    <div className="subsection">
      <h4>تصحيح (زيارة منتهية)</h4>
      <label className="field">
        <span>سبب التصحيح</span>
        <input value={reason} onChange={(e) => setReason(e.target.value)} />
      </label>
      {steps.map((s) => (
        <div key={s.id} className="inline">
          <span>{stepLabels[s.stepCode] ?? s.stepCode}</span>
          <button type="button" className="link" onClick={() => void correct({ recordType: 'TreatmentStep', recordId: s.id, stepStatus: 'Pending' })}>
            إرجاع إلى «لم تتم»
          </button>
        </div>
      ))}
      {canals.map((m) => (
        <div key={m.id} className="inline">
          <span>قناة {m.canalNumber}: {m.lengthMm} مم</span>
          <input inputMode="decimal" value={lengths[m.id] ?? ''} onChange={(e) => setLengths({ ...lengths, [m.id]: e.target.value })} placeholder="الطول الصحيح" />
          <button
            type="button"
            className="link"
            disabled={!isDecimalText(lengths[m.id] ?? '')}
            onClick={() => void correct({ recordType: 'RootCanalMeasurement', recordId: m.id, lengthMm: toTwoDecimals(lengths[m.id] ?? '') })}
          >
            تصحيح القياس
          </button>
        </div>
      ))}
    </div>
  );
}

function ImplantForm({ visitId, record, editable, run }: {
  visitId: string;
  record: TreatmentRecord;
  editable: boolean;
  run: (action: () => Promise<VisitDetail>) => Promise<void>;
}) {
  const current = record.implant;
  const [boneGraft, setBoneGraft] = useState(current?.hasBoneGraft ?? false);
  const [membrane, setMembrane] = useState(current?.hasMembrane ?? false);
  const [procedureDate, setProcedureDate] = useState(current?.procedureDate ?? '');
  const [healing, setHealing] = useState(String(current?.healingMonths ?? 3));

  if (!editable) {
    return current ? (
      <p>
        زرعة عظم: {current.hasBoneGraft ? 'نعم' : 'لا'} — غشاء: {current.hasMembrane ? 'نعم' : 'لا'}
        {current.procedureDate ? ` — تاريخ الإجراء: ${formatDisplayDate(current.procedureDate)}` : ''} — مدة الالتئام: {current.healingMonths} شهر
      </p>
    ) : null;
  }

  return (
    <div className="subsection detail-grid implant-grid">
      <div className="field">
        <span>إضافات الزراعة</span>
        <div className="toggle-row">
          <ToggleChip label="زرعة عظم" checked={boneGraft} onChange={setBoneGraft} />
          <ToggleChip label="غشاء" checked={membrane} onChange={setMembrane} />
        </div>
      </div>
      <div className="field">
        <span>تاريخ الإجراء</span>
        <DatePicker value={procedureDate} onChange={setProcedureDate} ariaLabel="تاريخ الإجراء" />
      </div>
      <label className="field">
        <span>مدة الالتئام (1–6 أشهر)</span>
        <input type="number" min={1} max={6} value={healing} onChange={(e) => setHealing(e.target.value)} />
      </label>
      <button
        type="button"
        className="secondary align-end"
        onClick={() => void run(() => api.put<VisitDetail>(`/api/doctor/visits/${visitId}/cases/${record.case.id}/implant`, {
          hasBoneGraft: boneGraft, hasMembrane: membrane, procedureDate: procedureDate || null, healingMonths: Number(healing),
        }))}
      >
        حفظ بيانات الزراعة
      </button>
    </div>
  );
}

/** FR-CLN-007: the performing Doctor's own price (entered once per work item; frozen at finalization). */
function Pricing({ record, onChanged, reload }: { record: TreatmentRecord; onChanged: (v: VisitDetail) => void; reload: () => Promise<void> }) {
  const own = record.ownPricing;
  const [price, setPrice] = useState(own?.price ?? '');
  const [error, setError] = useState<unknown>(null);
  const isOrtho = record.case.procedureCode === 'Orthodontics';

  useEffect(() => setPrice(own?.price ?? ''), [own?.price]);

  async function save() {
    setError(null);
    if (!isDecimalText(price)) {
      setError(invalid());
      return;
    }
    try {
      onChanged(await api.put<VisitDetail>(`/api/doctor/treatment-records/${record.recordId}/pricing`, { price: toTwoDecimals(price) }, own?.version));
    } catch (e) {
      setError(e);
    }
  }

  return (
    <div className="subsection">
      {!isOrtho && (
        <div className="inline">
          <label className="field">
            <span>السعر (ج.م)</span>
            <input inputMode="decimal" value={price} onChange={(e) => setPrice(e.target.value)} />
          </label>
          <button type="button" className="secondary" onClick={() => void save()}>
            حفظ السعر
          </button>
        </div>
      )}
      {isOrtho && own && <p>إجمالي التقويم: {own.price} ج.م</p>}
      <ErrorBanner error={error} />
      {own && (
        <DiscountEditor url={`/api/doctor/pricing-lines/${own.lineId}/discount`} current={own.discount} entrySeq={own.entrySeq} onSaved={() => void reload()} />
      )}
    </div>
  );
}

/**
 * FR-LAB-001 and Owner decisions 2026-11-13 / 2026-11-21: the internal cost of a Fixed-Lab case, shown to the Doctor as «مصاريف معمل» /
 * «مصاريف زراعة». Entered once and explicitly — required before the Visit can be finalized; 0 is typed when there is no cost.
 */
/**
 * The case's internal cost on its treatment card: «مصاريف معمل» (one amount) for prosthetics; Owner decision 2026-11-21: «مصاريف زراعة» as
 * its three parts for an Implant. Entered once by the Doctor; the Manager revises it later (audited revisions).
 */
function FixedLabEntry({ caseId, title, implant, editable, onSaved }: { caseId: string; title: string; implant: boolean; editable: boolean; onSaved?: () => void }) {
  const [lab, setLab] = useState<FixedLab | null>(null);
  const [amount, setAmount] = useState('');
  const [parts, setParts] = useState(emptyImplantCosts);
  const [problem, setProblem] = useState<string | null>(null);
  const [error, setError] = useState<unknown>(null);

  useEffect(() => {
    api.get<FixedLab>(`/api/doctor/fixed-lab/${caseId}`).then(setLab, setError);
  }, [caseId]);

  async function save() {
    setError(null);
    setProblem(null);
    if (implant) {
      const found = implantCostProblem(parts);
      if (found) {
        setProblem(found);
        return;
      }
    } else if (!isDecimalText(amount)) {
      setError(invalid());
      return;
    }
    try {
      setLab(await api.post<FixedLab>(`/api/doctor/fixed-lab/${caseId}`, implant ? implantCostBody(parts) : { amount: toTwoDecimals(amount) }));
      onSaved?.();
    } catch (e) {
      setError(e);
    }
  }

  return (
    <div className="subsection internal-box">
      <h4>
        {title} <span className="badge tone-warning">داخلية — لا تظهر للمريض</span>
      </h4>
      {lab?.entered ? (
        <p>
          تم الإدخال: {formatMoney(lab.currentAmount)} ج.م
          {implantPartsText(lab.implantParts, lab.legacyImplantParts) && (
            <span className="muted"> — {implantPartsText(lab.implantParts, lab.legacyImplantParts)}</span>
          )}
        </p>
      ) : editable && implant ? (
        <div>
          <ImplantCostFields costs={parts} onChange={(next) => { setParts(next); setProblem(null); }} />
          {problem && <small className="field-error">{problem}</small>}
          <button type="button" className="secondary" onClick={() => void save()}>
            حفظ {title}
          </button>
        </div>
      ) : editable ? (
        <div className="inline">
          <input inputMode="decimal" value={amount} onChange={(e) => setAmount(e.target.value)} placeholder="اكتب التكلفة" aria-label={title} aria-required="true" />
          <button type="button" className="secondary" onClick={() => void save()}>
            حفظ {title}
          </button>
          <span className="hint">مطلوبة قبل إنهاء الزيارة — اكتب 0 إذا لم توجد تكلفة. يعدّلها المدير لاحقاً عند الحاجة.</span>
        </div>
      ) : (
        <p className="hint">لم تُدخل بعد — مطلوبة قبل إنهاء الزيارة.</p>
      )}
      <ErrorBanner error={error} />
    </div>
  );
}

function OrthoTerms({ caseId }: { caseId: string }) {
  const [ortho, setOrtho] = useState<OrthoCase | null>(null);
  useEffect(() => {
    api.get<OrthoCase>(`/api/doctor/orthodontic-cases/${caseId}`).then(setOrtho, () => setOrtho(null));
  }, [caseId]);
  if (!ortho) {
    return null;
  }
  return (
    <p>
      {orthoAreasOf(ortho).map(label).join(' + ')}
      {ortho.applianceType ? ` (${ortho.applianceType})` : ''} — الإجمالي: {ortho.terms.grossTotalPrice} ج.م — المقدم: {ortho.terms.depositAmount} ج.م — عدد الأشهر:{' '}
      {ortho.terms.numberOfMonths}
      <span className="hint"> — حالة واحدة بإجمالي واحد؛ تُنشأ الأقساط عند إنهاء الزيارة.</span>
    </p>
  );
}
