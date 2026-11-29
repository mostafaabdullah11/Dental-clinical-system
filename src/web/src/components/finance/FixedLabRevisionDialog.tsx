import { useState, type FormEvent } from 'react';
import { api } from '../../api/client';
import { roleLabelsAr, type ManagerFixedLab } from '../../api/task4';
import { formatMoney, isDecimalText, toTwoDecimals } from '../../lib/decimal';
import { formatClinicDateTime } from '../../lib/time';
import { emptyImplantCosts, implantCostBody, implantCostProblem, implantPartsText } from '../../lib/treatmentDraft';
import { useLoad } from '../../lib/useLoad';
import { Dialog } from '../Dialog';
import { ErrorBanner } from '../Form';
import { Loading } from '../ui';
import { ImplantCostFields } from '../visit/ImplantCostFields';

/**
 * The Manager's audited Fixed Lab revision (FR-LAB-007), shared by «المالية», «مصاريف المعمل» and «مصاريف الزراعة»: the revision history
 * (append-only, each with its role, time and reason) and a new revision with a required reason. An Implant is revised with its three
 * «مصاريف زراعة» parts — Crown / Abutment / Screw (Owner decision 2026-11-27; the server stores their sum), so a total and its breakdown can
 * never disagree; earlier revisions keep their own breakdown labels. A revision records no payment and no operating expense.
 */
export function FixedLabRevisionDialog({ caseId, onClose, onRevised }: { caseId: string; onClose: () => void; onRevised?: () => void }) {
  const { data, error, reload } = useLoad<ManagerFixedLab>(`/api/manager/fixed-lab/${caseId}`);
  const [amount, setAmount] = useState('');
  const [parts, setParts] = useState(emptyImplantCosts);
  const [reason, setReason] = useState('');
  const [problem, setProblem] = useState<string | null>(null);
  const [saveError, setSaveError] = useState<unknown>(null);
  const [busy, setBusy] = useState(false);
  const [saved, setSaved] = useState(false);
  const implant = data?.isImplant === true;

  async function submit(event: FormEvent) {
    event.preventDefault();
    setSaveError(null);
    setSaved(false);
    const found = implant ? implantCostProblem(parts) : !isDecimalText(amount) ? 'اكتب المبلغ الجديد (رقم موجب، بحد أقصى رقمين عشريين).' : null;
    setProblem(found ?? (!reason.trim() ? 'اكتب سبب المراجعة (يُحفظ في السجل).' : null));
    if (found || !reason.trim() || busy) {
      return;
    }
    setBusy(true);
    try {
      await api.put(`/api/manager/fixed-lab/${caseId}`, implant ? { ...implantCostBody(parts), reason: reason.trim() } : { amount: toTwoDecimals(amount), reason: reason.trim() });
      setAmount('');
      setParts(emptyImplantCosts());
      setReason('');
      setSaved(true);
      await reload();
      onRevised?.();
    } catch (e) {
      setSaveError(e);
    } finally {
      setBusy(false);
    }
  }

  return (
    <Dialog labelledBy="fixed-lab-title" onClose={onClose} className="fixed-lab-dialog" onSubmit={(e) => void submit(e)}>
      <h2 id="fixed-lab-title">مراجعة {implant ? 'مصاريف الزراعة' : 'مصاريف المعمل'}</h2>
      <ErrorBanner error={error} />
      {!data && !error && <Loading />}
      {data && (
        <>
          <p className="hint">
            <strong>{data.patient.fullName}</strong> ({data.patient.patientCode}) — {data.procedureName} — المبلغ الحالي:{' '}
            <strong>{data.currentAmount === null ? 'لم يُدخل' : `${formatMoney(data.currentAmount)} ج.م`}</strong> — المغطى من التحصيل حتى الآن:{' '}
            {formatMoney(data.labCoveredSoFar)} ج.م
          </p>
          <div className="table-scroll">
            <table className="compact-table">
              <thead>
                <tr>
                  <th>المراجعة</th>
                  <th className="num">المبلغ</th>
                  {implant && <th>التفصيل</th>}
                  <th>بواسطة</th>
                  <th>الوقت</th>
                  <th>السبب</th>
                </tr>
              </thead>
              <tbody>
                {data.revisions.map((r) => (
                  <tr key={r.revisionNumber}>
                    <td>{r.revisionNumber}</td>
                    <td className="num">{formatMoney(r.amount)}</td>
                    {implant && (
                      <td>
                        {implantPartsText(r.implantParts, r.legacyImplantParts) ?? 'إجمالي فقط (قبل التفصيل)'}
                      </td>
                    )}
                    <td>{roleLabelsAr[r.enteredByRole] ?? r.enteredByRole}</td>
                    <td className="nowrap">{formatClinicDateTime(r.enteredAt, undefined)}</td>
                    <td>{r.reason ?? '—'}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
          <h3>مراجعة جديدة</h3>
          {implant ? (
            <ImplantCostFields costs={parts} onChange={(next) => { setParts(next); setProblem(null); }} disabled={busy} />
          ) : (
            <label className="field">
              <span>مصاريف المعمل الجديدة (ج.م)</span>
              <input inputMode="decimal" value={amount} onChange={(e) => { setAmount(e.target.value); setProblem(null); }} placeholder="0.00" disabled={busy} />
            </label>
          )}
          <label className="field">
            <span>سبب المراجعة *</span>
            <input value={reason} maxLength={500} onChange={(e) => { setReason(e.target.value); setProblem(null); }} placeholder="مثال: فاتورة المعمل النهائية"
              disabled={busy} />
          </label>
          {problem && (
            <div className="error" role="alert">
              {problem}
            </div>
          )}
          <ErrorBanner error={saveError} />
          {saved && (
            <div className="ok" role="status">
              تم حفظ المراجعة — يُعاد احتساب حصة المعمل تلقائياً بأولوية المعمل.
            </div>
          )}
        </>
      )}
      <div className="actions">
        {data && (
          <button type="submit" disabled={busy}>
            {busy ? 'جارٍ الحفظ…' : 'حفظ المراجعة'}
          </button>
        )}
        <button type="button" className="secondary" onClick={onClose} disabled={busy}>
          إغلاق
        </button>
      </div>
    </Dialog>
  );
}
