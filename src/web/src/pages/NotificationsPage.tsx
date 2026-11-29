import { useMemo } from 'react';
import { Link } from 'react-router-dom';
import { api } from '../api/client';
import { notificationTypeLabels, type InboxItem, type SalesDoctorLookupItem } from '../api/task3';
import type { PagedResult } from '../api/types';
import { useAuth } from '../auth/AuthContext';
import { ErrorBanner } from '../components/Form';
import { EmptyState, PageHeader } from '../components/ui';
import { Icon } from '../components/ui/Icon';
import { notificationSubject, notificationTarget } from '../lib/notifications';
import { formatClinicDateTime } from '../lib/time';
import { useLoad } from '../lib/useLoad';
import { useInboxChanges, useInboxLive } from '../live/InboxLive';

/**
 * FR-NOTIF-007 (Sales / Reception and Manager): the in-app inbox. Doctors have no inbox in V1. Owner decision 2026-11-13: new
 * notifications appear without a refresh; opening one marks it read and goes to the Lead, the patient or the list it concerns.
 */
export function NotificationsPage() {
  const { me } = useAuth();
  const inbox = useInboxLive();
  const { data, error, reload } = useLoad<PagedResult<InboxItem>>('/api/me/notifications?pageSize=100');
  useInboxChanges(() => void reload());
  // Doctor names for «تغيير في مواعيد عمل طبيب», only when such a notification is listed.
  const needsDoctors = data?.items.some((n) => n.relatedEntityType === 'Doctor') ?? false;
  const doctors = useLoad<SalesDoctorLookupItem[]>(needsDoctors ? '/api/sales/doctors' : null);
  const doctorNames = useMemo(() => new Map((doctors.data ?? []).map((d) => [d.id, d.name])), [doctors.data]);

  async function markRead(id: string) {
    await api.patch(`/api/me/notifications/${id}/read`, undefined);
    void reload();
    void inbox?.refresh();
  }

  async function markAll() {
    await api.post('/api/me/notifications/read-all');
    void reload();
    void inbox?.refresh();
  }

  const unread = data?.items.filter((n) => !n.readAt).length ?? 0;
  return (
    <>
      <PageHeader title="الإشعارات" lead="ما يخصك من تعيينات ومواعيد وتحويلات، فور حدوثه."
        actions={unread > 0 ? <button type="button" className="secondary" onClick={() => void markAll()}>تعليم الكل كمقروء</button> : undefined} />
      <ErrorBanner error={error} />
      {data && data.items.length === 0 && <EmptyState title="لا توجد إشعارات" icon="bell" />}
      <ul className="inbox-list">
        {data?.items.map((n) => {
          const target = notificationTarget(n);
          const subject = notificationSubject(n, doctorNames);
          return (
            <li key={n.id} className={n.readAt ? '' : 'unread'}>
              <span className="inbox-dot" aria-hidden="true" />
              <div className="inbox-body">
                <strong>{notificationTypeLabels[n.notificationType] ?? n.notificationType}</strong>
                <span className="muted">
                  {subject ? `${subject} · ` : ''}
                  {formatClinicDateTime(n.sentAt, me?.clinicTimezone)}
                </span>
              </div>
              <div className="actions">
                {target && (
                  <Link className="button secondary" to={target} onClick={() => !n.readAt && void markRead(n.id)}>
                    فتح <Icon name="chevronLeft" size={14} />
                  </Link>
                )}
                {!n.readAt && (
                  <button type="button" className="link" onClick={() => void markRead(n.id)}>
                    تعليم كمقروء
                  </button>
                )}
              </div>
            </li>
          );
        })}
      </ul>
    </>
  );
}
