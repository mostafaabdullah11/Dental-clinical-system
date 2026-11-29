import { useEffect, useMemo, useRef, useState, type FormEvent } from 'react';
import { Link } from 'react-router-dom';
import { api, ApiError, newIdempotencyKey } from '../../api/client';
import type { DailySheetRow } from '../../api/operations';
import { installmentStatusLabels, paymentMethodLabels, type OrthoCaseView, type PatientBalance, type PaymentConfirmation } from '../../api/task4';
import { useAuth } from '../../auth/AuthContext';
import { formatDisplayDate } from '../../lib/calendar';
import { formatMoney, subtractMoney } from '../../lib/decimal';
import { checkAmounts, initialAmounts, isPositiveMoney, paymentLines, paymentRequests, type PaymentLine, type PaymentRequests } from '../../lib/sheetPayment';
import { isoToClinicLocal } from '../../lib/time';
import { useLoad } from '../../lib/useLoad';
import { Dialog } from '../Dialog';
import { ErrorBanner } from '../Form';
import { LoadError, Loading } from '../ui';

export interface PaidSummary {
  patientName: string;
  amount: string;
  method: string;
  outstanding: string;
}

const statusTone: Record<string, string> = { Overdue: 'danger', Due: 'warning', PartiallyPaid: 'info', Upcoming: 'neutral' };

/**
 * «تسجيل دفعة» from a Daily Sheet row (Owner decision 2026-11-15). The patient is the row's; the open balances are the patient's own
 * charges (the row's Visit first, prefilled with what is still owed, then the older ones). An Orthodontic case shows its unpaid deposit
 * and open installments, each chosen by the user (FR-ORT-006: never an automatic oldest-first). Saving records ONE payment through the
 * existing API (explicit allocations, one Idempotency-Key for the dialog, so a retry or a double click never pays twice), then applies
 * the chosen Orthodontic amounts to their installments through the existing installment API. Nothing is stored anywhere else; the sheet,
 * the balances and the reports read the same ledger rows.
 */
export function SheetPaymentDialog({ row, onClose, onPaid }: { row: DailySheetRow; onClose: () => void; onPaid: (paid: PaidSummary) => void }) {
  const { me } = useAuth();
  const zone = me?.clinicTimezone;
  const balance = useLoad<PatientBalance>(`/api/sales/patients/${row.patient.id}/balance`);
  const ortho = useLoad<OrthoCaseView[]>(`/api/sales/orthodontic-cases?patientId=${row.patient.id}`);
  const lines = useMemo(
    () => (balance.data && ortho.data
      ? paymentLines(balance.data, ortho.data, row.visitId, (iso) => formatDisplayDate(iso.length > 10 ? isoToClinicLocal(iso, zone).slice(0, 10) : iso))
      : null),
    [balance.data, ortho.data, row.visitId, zone],
  );
  const [amounts, setAmounts] = useState<Record<string, string> | null>(null);
  const [method, setMethod] = useState('Cash');
  const [key] = useState(newIdempotencyKey);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<unknown>(null);
  const [problems, setProblems] = useState<Record<string, string>>({});
  // A payment recorded whose installment application did not go through yet (it can be retried without paying again).
  const [unapplied, setUnapplied] = useState<{ confirmation: PaymentConfirmation; requests: PaymentRequests } | null>(null);
  const sending = useRef(false);

  useEffect(() => {
    if (lines && amounts === null) {
      setAmounts(initialAmounts(lines));
    }
  }, [lines, amounts]);

  const values = amounts ?? {};
  const check = lines ? checkAmounts(lines, values) : { problems: {}, total: '0.00' };
  // Money collected on a case beyond its deposit and not applied to any installment yet (the deposit itself is unapplied by design).
  const unappliedCollections = (ortho.data ?? []).filter((o) => o.chargeEstablished && isPositiveMoney(subtractMoney(o.unappliedCollections, o.terms.depositAmount)));

  function set(line: PaymentLine, value: string) {
    setAmounts({ ...values, [line.key]: value });
    setProblems((p) => ({ ...p, [line.key]: '' }));
  }

  async function apply(confirmation: PaymentConfirmation, requests: PaymentRequests) {
    for (const application of requests.applications) {
      const allocation = confirmation.allocations.find((a) => a.chargeId === application.chargeId);
      if (!allocation) {
        continue;
      }
      try {
        await api.post(`/api/sales/orthodontic-cases/${application.caseId}/installment-payments`, {
          applications: application.items.map((i) => ({ allocationId: allocation.allocationId, installmentId: i.installmentId, amount: i.amount })),
        });
      } catch (e) {
        // Applied by an earlier attempt whose answer was lost: nothing to do again.
        if (!(e instanceof ApiError && e.code === 'ortho.application_exists')) {
          throw e;
        }
      }
    }
  }

  async function finish(confirmation: PaymentConfirmation) {
    onPaid({ patientName: row.patient.fullName, amount: confirmation.amount, method: confirmation.method, outstanding: confirmation.resultingOutstanding });
  }

  async function submit(event: FormEvent) {
    event.preventDefault();
    if (sending.current || !lines) {
      return;
    }
    setProblems(check.problems);
    if (Object.keys(check.problems).length > 0) {
      return;
    }
    if (!isPositiveMoney(check.total)) {
      setError('اختر الرصيد الذي يدفعه المريض واكتب المبلغ.');
      return;
    }
    sending.current = true;
    setBusy(true);
    setError(null);
    let confirmation: PaymentConfirmation | null = unapplied?.confirmation ?? null;
    const requests = unapplied?.requests ?? paymentRequests(row.patient.id, method, lines, values);
    try {
      confirmation ??= await api.postKeyed<PaymentConfirmation>('/api/sales/payments', requests.payment, key);
      await apply(confirmation, requests);
      setUnapplied(null);
      await finish(confirmation);
    } catch (e) {
      if (confirmation) {
        setUnapplied({ confirmation, requests });
      }
      setError(e);
    } finally {
      sending.current = false;
      setBusy(false);
    }
  }

  const loadError = balance.error ?? ortho.error;
  return (
    <Dialog labelledBy="sheet-pay-title" onClose={onClose} className="sheet-pay-dialog" onSubmit={(e) => void submit(e)}>
      <h2 id="sheet-pay-title">تسجيل دفعة</h2>
      <div className="sheet-pay-patient">
        <strong>{row.patient.fullName}</strong>
        <span className="hint">{row.patient.patientCode}</span>
        {balance.data && (
          <span className="sheet-pay-owed">
            إجمالي المتبقي على المريض <strong>{formatMoney(balance.data.outstanding)} ج.م</strong>
          </span>
        )}
      </div>
      {unapplied && (
        <div className="error" role="alert">
          تم تسجيل الدفعة ({formatMoney(unapplied.confirmation.amount)} ج.م) لكن لم تُطبق بعد على قسط التقويم. اضغط «حفظ الدفعة» لإعادة التطبيق فقط
          (لن تُسجل الدفعة مرة ثانية)، أو طبّقها من صفحة حالة التقويم.
        </div>
      )}
      <ErrorBanner error={error} />
      {loadError ? (
        <LoadError error={loadError} />
      ) : !lines || amounts === null ? (
        <Loading />
      ) : lines.length === 0 ? (
        <p className="hint">لا يوجد على المريض أي مبلغ متبقٍ. الدفعة المقدمة (رصيد دائن) تُسجل من صفحة المريض.</p>
      ) : (
        <fieldset className="sheet-pay-lines" disabled={busy || unapplied !== null}>
          <legend>الرصيد الذي يدفعه المريض</legend>
          {lines.map((line) => (
            <div key={line.key} className={`sheet-pay-line${(values[line.key] ?? '').trim() ? ' chosen' : ''}${line.fromThisVisit ? ' this-visit' : ''}`}>
              <div className="sheet-pay-what">
                <strong>{line.title}</strong>
                <span className="hint">
                  {line.detail}
                  {line.fromThisVisit && line.kind === 'charge' ? ' · زيارة اليوم' : ''}
                </span>
                {line.installmentStatus && (
                  <span className={`badge tone-${statusTone[line.installmentStatus] ?? 'neutral'}`}>{installmentStatusLabels[line.installmentStatus]}</span>
                )}
              </div>
              <span className="sheet-pay-max">
                المتبقي <strong>{formatMoney(line.max)}</strong>
              </span>
              <div className="sheet-pay-input">
                <input value={values[line.key] ?? ''} onChange={(e) => set(line, e.target.value)} inputMode="decimal" placeholder="0.00"
                  aria-label={`المبلغ المدفوع على ${line.title}`} aria-invalid={problems[line.key] ? true : undefined} />
                <button type="button" className="link" onClick={() => set(line, line.max)}>
                  {line.kind === 'installment' ? 'القسط كاملاً' : 'كامل المتبقي'}
                </button>
                {line.suggested && line.suggested !== line.max && (
                  <button type="button" className="link" onClick={() => set(line, line.suggested!)}>
                    القسط الشهري {formatMoney(line.suggested)}
                  </button>
                )}
              </div>
              {problems[line.key] && <small className="field-error">{problems[line.key]}</small>}
            </div>
          ))}
          {unappliedCollections.length > 0 && (
            <p className="hint">
              يوجد مبلغ محصّل لم يُطبق على أقساط التقويم بعد —{' '}
              <Link to={`/ortho/${unappliedCollections[0]!.treatmentCaseId}?patientId=${row.patient.id}`}>تطبيقه من صفحة حالة التقويم</Link>.
            </p>
          )}
        </fieldset>
      )}
      <div className="sheet-pay-foot">
        <div className="sheet-pay-methods" role="radiogroup" aria-label="وسيلة الدفع">
          {Object.entries(paymentMethodLabels).map(([code, label]) => (
            <button key={code} type="button" role="radio" aria-checked={method === code} className={`chip${method === code ? ' selected' : ''}`}
              disabled={busy || unapplied !== null} onClick={() => setMethod(code)}>
              {label}
            </button>
          ))}
        </div>
        <div className="sheet-pay-total" aria-live="polite">
          الإجمالي <strong>{formatMoney(check.total)} ج.م</strong>
        </div>
      </div>
      <div className="actions">
        <button type="submit" disabled={busy || !lines || lines.length === 0}>
          {busy ? 'جارٍ الحفظ…' : 'حفظ الدفعة'}
        </button>
        <button type="button" className="secondary" onClick={onClose} disabled={busy}>
          إلغاء
        </button>
      </div>
    </Dialog>
  );
}
