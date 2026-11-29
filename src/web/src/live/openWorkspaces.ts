import { api } from '../api/client';

// The patient files this tab has open at the Doctor (for «الملف مفتوح عند الطبيب»). Kept apart from the React hook so signing out can
// close them before the session ends (a close sent after logout would be refused and the row would stay red until it goes stale).

const open = new Map<string, string>();

export function trackOpen(patientId: string, path: string) {
  open.set(patientId, path);
}

export function untrack(patientId: string) {
  open.delete(patientId);
}

/** Signing out: tell the server every file of this tab is closed, while the session is still valid. */
export async function closeAllOpen(): Promise<void> {
  const paths = [...open.values()];
  open.clear();
  await Promise.allSettled(paths.map((path) => api.postKeepalive(`${path}/close`)));
}
