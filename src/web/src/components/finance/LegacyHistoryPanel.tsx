import { legacyRowTypeLabels, type PatientLegacyHistory } from '../../api/task4';
import { formatMoney } from '../../lib/decimal';
import { formatFullDate } from '../../lib/time';
import { useLoad } from '../../lib/useLoad';
import { ErrorBanner } from '../Form';

const amount = (value: string | null) => (value === null ? '—' : formatMoney(value));

/**
 * Owner decision O45 (2026-12-01): the patient's rows from the clinic's old daily sheet, exactly as written there, read-only. They are
 * history, not payments: only the verified opening balance (the «رصيد سابق (الشيت القديم)» charge above) is collected in the system.
 * Shown to the roles that see the patient's balance (Sales / Reception and the Manager) — never to a Doctor.
 */
export function LegacyHistoryPanel({ patientId }: { patientId: string }) {
  const history = useLoad<PatientLegacyHistory>(`/api/sales/patients/${patientId}/legacy-history`);
  const data = history.data;
  if (history.error) {
    return <ErrorBanner error={history.error} />;
  }

  if (!data || (data.entries.length === 0 && !data.openingBalance)) {
    return null;
  }

  return (
    <details className="legacy-history">
      <summary>
        سجل الشيت القديم ({data.entries.length} صف)
        {data.openingBalance && (
          <>
            {' '}
            — رصيد سابق {formatMoney(data.openingBalance.amount)} ج.م حتى {formatFullDate(data.openingBalance.asOf)}
          </>
        )}
      </summary>
      <p className="hint">صفوف للعرض فقط كما كُتبت في الشيت القديم؛ لا تُحسب كمدفوعات جديدة. الرصيد السابق المؤكد يظهر كبند في الحساب أعلاه ويُحصّل منه.</p>
      <div className="table-scroll">
        <table>
          <thead>
            <tr>
              <th>التاريخ</th>
              <th>النوع</th>
              <th>الإجراء</th>
              <th>الطبيب</th>
              <th>الكشف</th>
              <th>كاش</th>
              <th>إنستاباي / فيزا</th>
              <th>التكلفة</th>
              <th>الباقي</th>
            </tr>
          </thead>
          <tbody>
            {data.entries.map((e) => (
              <tr key={`${e.sourceSheet}:${e.sourceRow}`}>
                <td className="nowrap">{formatFullDate(e.occurredOn)}</td>
                <td>{legacyRowTypeLabels[e.rowType] ?? e.rowType}</td>
                <td>{e.procedureText ?? '—'}</td>
                <td>{e.doctorLabel ?? '—'}</td>
                <td className="num">{amount(e.examFee)}</td>
                <td className="num">{amount(e.cash)}</td>
                <td className="num">{amount(e.instapayCard)}</td>
                <td className="num">{amount(e.cost)}</td>
                <td className="num">{amount(e.remaining)}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
    </details>
  );
}
