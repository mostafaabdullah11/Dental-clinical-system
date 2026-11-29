// The in-app inbox (FR-NOTIF-007, Owner decision 2026-11-13): what the live stream says, when it means "something new arrived",
// and where a notification opens. Pure functions so the behaviour is unit-tested.

/** GET /api/me/notifications/live and the stream's `inbox` event: counts and ids only, never content. */
export interface InboxLive {
  unread: number;
  latestId: string | null;
  latestType: string | null;
  latestAt: string | null;
}

/** A new notification arrived since the previous figure (the first figure of a page is never "new"). */
export function inboxChanged(previous: InboxLive | null, next: InboxLive): boolean {
  return previous !== null && next.latestId !== null && next.latestId !== previous.latestId;
}

export interface InboxTarget {
  relatedEntityType: string;
  relatedEntityId: string;
  patient: { id: string } | null;
}

export interface InboxSubject extends InboxTarget {
  patient: { id: string; patientCode: string; fullName: string } | null;
}

/**
 * The line under a notification's title: the patient it concerns, or for a Doctor's schedule change the Doctor's name (from the
 * booking list Sales and the Manager already load). Nothing when neither is known — never a name stored in the notification itself.
 */
export function notificationSubject(n: InboxSubject, doctorNames: ReadonlyMap<string, string>): string | null {
  if (n.patient) {
    return `${n.patient.patientCode} — ${n.patient.fullName}`;
  }
  return n.relatedEntityType === 'Doctor' ? doctorNames.get(n.relatedEntityId) ?? null : null;
}

/** Where opening a notification leads: the Lead itself, the patient's file, or the list the event belongs to. */
export function notificationTarget(n: InboxTarget): string | null {
  switch (n.relatedEntityType) {
    case 'Lead':
      return `/leads?lead=${encodeURIComponent(n.relatedEntityId)}`;
    case 'Patient':
    case 'Visit':
      return n.patient ? `/patients/${encodeURIComponent(n.patient.id)}` : null;
    case 'Appointment':
      return n.patient ? `/patients/${encodeURIComponent(n.patient.id)}` : '/appointments';
    case 'Doctor':
      return '/today#doctors';
    case 'Referral':
      return '/referrals';
    case 'FeedbackRequest':
      return '/feedback';
    case 'FollowUp':
      return '/leads?filter=due';
    case 'OrthoInstallment':
      return n.patient ? `/patients/${encodeURIComponent(n.patient.id)}` : null;
    default:
      return null;
  }
}
