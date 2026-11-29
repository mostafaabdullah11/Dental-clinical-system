import type { OutstandingBalances, OutstandingSection } from '../api/task4';
import { Link } from 'react-router-dom';
import { useAuth } from '../auth/AuthContext';
import { EmptyState, LoadError, Loading, PageHeader, Section } from '../components/ui';
import { formatMoney } from '../lib/decimal';
import { formatClinicDateTime } from '../lib/time';
import { useLoad } from '../lib/useLoad';

/**
 * Sales / Manager: patients with Outstanding > 0 (FR-FIN-008), in two sections (owner decision 2026-11-03): the Orthodontic case
 * charges and every other charge. The server splits by charge, so each section shows only its own amount, count and oldest debt.
 */
export function OutstandingPage() {
  const { data, error } = useLoad<OutstandingBalances>('/api/sales/outstanding-balances');
  return (
    <>
      <PageHeader title="الأرصدة المتبقية" lead="متابعة مستحقات التقويم وباقي العلاجات بشكل منفصل." />
      {error ? (
        <LoadError error={error} />
      ) : !data ? (
        <Loading />
      ) : (
        <>
          <BalanceSection title="أرصدة التقويم المتبقية" section={data.orthodontics} empty="لا توجد أرصدة تقويم متبقية حالياً" icon="tooth" />
          <BalanceSection title="الأرصدة المتبقية لباقي العلاجات" section={data.otherTreatments} empty="لا توجد أرصدة متبقية لباقي العلاجات حالياً" icon="wallet" />
        </>
      )}
    </>
  );
}

function BalanceSection({ title, section, empty, icon }: { title: string; section: OutstandingSection; empty: string; icon: 'tooth' | 'wallet' }) {
  const { me } = useAuth();
  return (
    <Section
      title={title}
      actions={
        <dl className="section-summary">
          <div>
            <dt>عدد المرضى</dt>
            <dd>{section.patientCount}</dd>
          </div>
          <div>
            <dt>إجمالي المتبقي</dt>
            <dd>
              {formatMoney(section.total)} <small>ج.م</small>
            </dd>
          </div>
        </dl>
      }
    >
      {section.patients.length === 0 ? (
        <EmptyState title={empty} icon={icon} />
      ) : (
        <table>
          <thead>
            <tr>
              <th>المريض</th>
              <th>الهاتف</th>
              <th className="num">المتبقي (ج.م)</th>
              <th className="num">عدد المستحقات</th>
              <th>أقدم مستحق</th>
            </tr>
          </thead>
          <tbody>
            {section.patients.map((o) => (
              <tr key={o.patient.id}>
                <td>
                  <Link to={`/patients/${o.patient.id}`}>{o.patient.fullName}</Link>
                  <div className="hint">{o.patient.patientCode}</div>
                </td>
                <td>
                  <span className="ltr">{o.patient.phone ?? '—'}</span>
                </td>
                <td className="num">
                  <strong>{formatMoney(o.outstanding)}</strong>
                </td>
                <td className="num">{o.openCharges}</td>
                <td className="nowrap">{formatClinicDateTime(o.oldestChargeAt, me?.clinicTimezone)}</td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
    </Section>
  );
}
