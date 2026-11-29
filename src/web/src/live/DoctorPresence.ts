import { useEffect, useState } from 'react';
import { api } from '../api/client';
import type { DoctorPresence } from '../api/operations';
import { useAuth } from '../auth/AuthContext';
import { openFiles } from '../lib/dailySheet';
import { trackOpen, untrack } from './openWorkspaces';

// «الملف مفتوح عند الطبيب» (Owner decision 2026-11-14): the Doctor's open patient file keeps a presence row alive on the server; the
// Daily Sheet re-reads the live rows. Presence only — it never changes an appointment, an Arrival, a Visit or any money.

/** The Daily Sheet re-reads presence this often while visible (a Doctor's open / close shows within a few seconds). */
const PollSeconds = 4;
/** The open file refreshes its row this often; the server drops a row not refreshed for 90 s (a closed browser, a lost network). */
const HeartbeatSeconds = 20;
/** Leaving the file for another page of the same patient (file → Visit) must not flash the row off and on. */
const CloseDelayMs = 1500;

/** Daily Sheet readers (Sales / Manager): the patients whose file a Doctor has open now. */
export function useDoctorPresence(): ReadonlySet<string> {
  const [open, setOpen] = useState<ReadonlySet<string>>(() => new Set());
  useEffect(() => {
    let alive = true;
    const read = () => {
      if (document.visibilityState !== 'visible') {
        return;
      }
      api.get<DoctorPresence[]>('/api/sales/doctor-presence').then(
        (list) => {
          if (!alive) {
            return;
          }
          const next = openFiles(list);
          setOpen((current) => (current.size === next.size && [...next].every((id) => current.has(id)) ? current : next));
        },
        () => undefined, // the next round tries again
      );
    };
    read();
    const timer = window.setInterval(read, PollSeconds * 1000);
    document.addEventListener('visibilitychange', read);
    return () => {
      alive = false;
      window.clearInterval(timer);
      document.removeEventListener('visibilitychange', read);
    };
  }, []);
  return open;
}

const pendingClose = new Map<string, number>();

/**
 * The Doctor's patient file / Visit page: marks the file open while the page is shown and closes it when the Doctor leaves (another
 * page, another patient, a closed tab). Only a Doctor does this; the Manager reading a file is not «عند الطبيب».
 */
export function useWorkspacePresence(patientId: string | null | undefined, visitId: string | null = null) {
  const { me } = useAuth();
  const doctor = me?.role === 'DOCTOR';
  useEffect(() => {
    if (!doctor || !patientId) {
      return;
    }
    const path = `/api/doctor/workspace-presence/${encodeURIComponent(patientId)}`;
    const waiting = pendingClose.get(patientId);
    if (waiting !== undefined) {
      window.clearTimeout(waiting);
      pendingClose.delete(patientId);
    }
    const beat = () => void api.put(path, { visitId }).catch(() => undefined);
    const closeNow = () => void api.postKeepalive(`${path}/close`).catch(() => undefined);
    const onShow = (e: PageTransitionEvent) => e.persisted && beat();
    trackOpen(patientId, path);
    beat();
    const timer = window.setInterval(beat, HeartbeatSeconds * 1000);
    window.addEventListener('pagehide', closeNow);
    window.addEventListener('pageshow', onShow);
    return () => {
      window.clearInterval(timer);
      window.removeEventListener('pagehide', closeNow);
      window.removeEventListener('pageshow', onShow);
      pendingClose.set(patientId, window.setTimeout(() => {
        pendingClose.delete(patientId);
        untrack(patientId);
        closeNow();
      }, CloseDelayMs));
    };
  }, [doctor, patientId, visitId]);
}
