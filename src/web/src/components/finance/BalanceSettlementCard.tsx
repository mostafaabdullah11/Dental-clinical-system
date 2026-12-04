import { useState } from 'react';
import { api } from '../../api/client';
import { useAuth } from '../../auth/AuthContext';
import { formatMoney } from '../../lib/decimal';
import { formatClinicDateTime } from '../../lib/time';
import { useLoad } from '../../lib/useLoad';
import { ErrorBanner } from '../Form';

interface SettlementItem {
  chargeId: string;
  group: 'Imported' | 'New';
  kind: string;
  patient: { id: string; patientCode: string; fullName: string };
  procedureName: string;
  chargedAt: string;
  outstanding: string;
}

interface SettlementPreview {
  groups: { group: 'Imported' | 'New'; charges: number; patients: number; total: string }[];
  items: SettlementItem[];
  orthodonticExcluded: number;
  orthodonticExcludedTotal: string;
}

const groupLabels: Record<SettlementItem['group'], string> = {
  Imported: 'أرصدة سابقة مستوردة من الشيت القديم',
  New: 'ديون مسجلة في النظام',
};

/**
 * Owner decision O47 (2026-12-04): the Manager settles balances that were already settled outside the system. It is NOT a payment: no
 * cash, no revenue, no Doctor share, no commission — the charge keeps its original price and history. Each group is settled only after
 * an explicit confirmation of the exact list and total shown here; if anything changed meanwhile the server refuses and nothing happens.
 */
export function BalanceSettlementCard() {
  const { can, me } = useAuth();
  const preview = useLoad<SettlementPreview>(can('Finance.Charges.Adjust') ? '/api/manager/finance/settlement-preview' : null);
  const [reason, setReason] = useState('أرصدة مسددة قبل بدء العمل بالنظام');
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<unknown>(null);
  const [done, setDone] = useState<string | null>(null);
  const [pending, setPending] = useState<SettlementItem['group'] | null>(null);
  const data = preview.data;

  if (!can('Finance.Charges.Adjust') || !data || (data.items.length === 0 && !done)) {
    return null;
  }

  const settle = async (group: SettlementItem['group']) => {
    const items = data.items.filter((i) => i.group === group);
    const total = data.groups.find((g) => g.group === group)?.total ?? '0';
    if (!reason.trim() || items.length === 0) {
      return;
    }

    setPending(null);
    setBusy(true);
    setError(null);
    try {
      const result = await api.post<{ chargesSettled: number; totalSettled: string }>('/api/manager/finance/settlements', {
        chargeIds: items.map((i) => i.chargeId),
        expectedTotal: total,
        reason: reason.trim(),
      });
      setDone(`تمت تسوية ${result.chargesSettled} بند بإجمالي ${formatMoney(result.totalSettled)} ج.م.`);
      await preview.reload();
    } catch (e) {
      setError(e);
      await preview.reload();
    } finally {
      setBusy(false);
    }
  };

  return (
    <div className="card" aria-label="تسوية الأرصدة القائمة">
      <h2>تسوية الأرصدة القائمة</h2>
      <p className="hint">
        للأرصدة التي سُددت فعلًا خارج النظام. التسوية ليست دفعة: لا نقدية ولا إيراد ولا حصة طبيب ولا عمولة، ويبقى السعر الأصلي وتاريخ المريض كما هما.
        راجع القائمة قبل التأكيد — الديون غير المسددة فعلًا لا تُسوّى.
      </p>
      <ErrorBanner error={error ?? preview.error} />
      {done && <p className="notice">{done}</p>}
      <label>
        سبب التسوية
        <input value={reason} onChange={(e) => setReason(e.target.value)} maxLength={500} required />
      </label>
      {data.groups.map((g) => (
        <details key={g.group}>
          <summary>
            {groupLabels[g.group]}: {g.charges} بند — {g.patients} مريض — {formatMoney(g.total)} ج.م
          </summary>
          <table>
            <thead>
              <tr>
                <th>كود المريض</th>
                <th>المريض</th>
                <th>البند</th>
                <th>التاريخ</th>
                <th className="num">المتبقي</th>
              </tr>
            </thead>
            <tbody>
              {data.items
                .filter((i) => i.group === g.group)
                .map((i) => (
                  <tr key={i.chargeId}>
                    <td>{i.patient.patientCode}</td>
                    <td>{i.patient.fullName}</td>
                    <td>{i.procedureName}</td>
                    <td className="nowrap">{formatClinicDateTime(i.chargedAt, me?.clinicTimezone)}</td>
                    <td className="num">{formatMoney(i.outstanding)}</td>
                  </tr>
                ))}
            </tbody>
          </table>
          <button type="button" className="danger" disabled={busy || !reason.trim()} onClick={() => setPending(g.group)}>
            تسوية {groupLabels[g.group]} ({formatMoney(g.total)} ج.م)
          </button>
        </details>
      ))}
      {pending && (
        <div className="card" role="alertdialog" aria-label="تأكيد التسوية">
          <p>
            تأكيد تسوية {data.items.filter((i) => i.group === pending).length} بند لـ{' '}
            {new Set(data.items.filter((i) => i.group === pending).map((i) => i.patient.id)).size} مريض بإجمالي{' '}
            {formatMoney(data.groups.find((g) => g.group === pending)?.total ?? '0')} ج.م ({groupLabels[pending]}).
          </p>
          <p className="hint">ليست دفعة: لا نقدية ولا إيراد اليوم ولا حصة طبيب ولا عمولة. لا يمكن التراجع عنها.</p>
          <button type="button" className="danger" disabled={busy} onClick={() => void settle(pending)}>
            تأكيد التسوية
          </button>{' '}
          <button type="button" onClick={() => setPending(null)}>
            إلغاء
          </button>
        </div>
      )}
      {data.orthodonticExcluded > 0 && (
        <p className="hint">
          {data.orthodonticExcluded} بند تقويم ({formatMoney(data.orthodonticExcludedTotal)} ج.م) غير مشمول — يُعدَّل من شروط حالة التقويم.
        </p>
      )}
    </div>
  );
}
