import { useState } from 'react';
import { Link } from 'react-router-dom';
import { api } from '../api/client';
import { followUpStatusLabels, followUpTypeLabels, type FollowUp } from '../api/crm';
import type { PagedResult } from '../api/types';
import { ErrorBanner } from '../components/Form';
import { SalesEmployeePicker } from '../components/SalesEmployeePicker';
import { useLoad } from '../lib/useLoad';
import { PageHeader } from '../components/ui';

/**
 * Sales: own Follow-Ups only (FR-CRM-008). Manager: all Follow-Ups with the Unassigned filter and assignment
 * (FR-CRM-009). Open = anything but «تمت المتابعة».
 */
/**
 * The Manager's view of the follow-ups recorded before the owner decision of 2026-11-03 (manual follow-ups are no longer created and
 * Sales / Reception no longer has them): read, update and reassign the historical ones.
 */
export function FollowUpsPage() {
  const [unassigned, setUnassigned] = useState(false);
  const [openOnly, setOpenOnly] = useState(true);
  const query = `pageSize=100${openOnly ? '&open=true' : ''}`;
  const { data, error, reload } = useLoad<PagedResult<FollowUp>>(`/api/manager/follow-ups?${query}${unassigned ? '&unassigned=true' : ''}`);

  return (
    <section>
      <PageHeader title="كل المتابعات" lead="المتابعات اليدوية السابقة — قراءة وإسناد فقط." />
      <div className="card inline">
        <label className="checkbox">
          <input type="checkbox" checked={unassigned} onChange={(e) => setUnassigned(e.target.checked)} /> غير المسندة فقط
        </label>
        <label className="checkbox">
          <input type="checkbox" checked={openOnly} onChange={(e) => setOpenOnly(e.target.checked)} /> المفتوحة فقط
        </label>
      </div>
      <ErrorBanner error={error} />
      <p className="hint">العدد: {data?.totalCount ?? 0}</p>
      <table>
        <thead>
          <tr>
            <th>النوع</th>
            <th>المريض / العميل المحتمل</th>
            <th>تاريخ الاستحقاق</th>
            <th>الحالة</th>
            <th>المسؤول</th>
            <th></th>
          </tr>
        </thead>
        <tbody>
          {data?.items.map((f) => (
            <tr key={f.id}>
              <td>{followUpTypeLabels[f.followUpType]}</td>
              <td>{f.patient ? `${f.patient.patientCode} — ${f.patient.fullName}` : f.leadId ? <Link to={`/leads/${f.leadId}`}>عميل محتمل</Link> : '—'}</td>
              <td>{f.dueDate}</td>
              <td>{followUpStatusLabels[f.status]}</td>
              <td>{f.assignedSalesEmployee?.name ?? 'غير مسندة'}</td>
              <td className="actions">
                <Link to={`/follow-ups/${f.id}`}>فتح</Link>
                <AssignFollowUp followUp={f} onDone={() => void reload()} />
              </td>
            </tr>
          ))}
        </tbody>
      </table>
    </section>
  );
}

function AssignFollowUp({ followUp, onDone }: { followUp: FollowUp; onDone: () => void }) {
  const [target, setTarget] = useState('');
  const [error, setError] = useState<unknown>(null);

  async function assign() {
    setError(null);
    try {
      await api.post(`/api/manager/follow-ups/${followUp.id}/assign`, { salesEmployeeId: target }, followUp.version);
      setTarget('');
      onDone();
    } catch (e) {
      setError(e);
    }
  }

  return (
    <>
      <SalesEmployeePicker value={target} onChange={setTarget} excludeId={followUp.assignedSalesEmployee?.id} />
      <button type="button" disabled={!target} onClick={() => void assign()}>
        {followUp.assignedSalesEmployee ? 'إعادة الإسناد' : 'إسناد'}
      </button>
      <ErrorBanner error={error} />
    </>
  );
}
