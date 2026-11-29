import { createContext, useContext, useEffect, useMemo, useRef, useState, type ReactNode } from 'react';
import { Link } from 'react-router-dom';
import { api, signalUnauthenticated } from '../api/client';
import { notificationTypeLabels } from '../api/task3';
import { Icon } from '../components/ui/Icon';
import { parseServerSentEvents } from '../lib/doctorDay';
import { inboxChanged, type InboxLive } from '../lib/notifications';

interface InboxLiveContext {
  /** The newest figure from the server (null until the first answer). */
  live: InboxLive | null;
  /** Increments whenever a new notification is delivered while the page is open. */
  changes: number;
  refresh: () => Promise<void>;
}

const Context = createContext<InboxLiveContext | null>(null);

/** The live inbox figure, or null outside a Sales / Manager shell. */
export function useInboxLive(): InboxLiveContext | null {
  return useContext(Context);
}

/** Runs `onChange` every time a new notification arrives (a Lead assigned, an appointment changed …), never on the first paint. */
export function useInboxChanges(onChange: () => void) {
  const changes = useInboxLive()?.changes ?? 0;
  const callback = useRef(onChange);
  callback.current = onChange;
  useEffect(() => {
    if (changes > 0) {
      callback.current();
    }
  }, [changes]);
}

/**
 * Owner decision 2026-11-13: notifications arrive without a refresh. One Server-Sent Events stream per Sales / Manager tab pushes the
 * unread count and the newest notification's id; the page then loads the content under its own permission. The stream is read with
 * fetch (a 401 ends the session, a 403 stops it), reconnects with a back-off, and never extends the idle session. An offline user finds
 * everything at the next sign-in: the notifications are stored, the stream only says that something changed.
 */
export function InboxLiveProvider({ children }: { children: ReactNode }) {
  const [live, setLive] = useState<InboxLive | null>(null);
  const [changes, setChanges] = useState(0);
  const [toasts, setToasts] = useState<InboxLive[]>([]);
  const previous = useRef<InboxLive | null>(null);

  function apply(next: InboxLive) {
    if (inboxChanged(previous.current, next)) {
      setChanges((n) => n + 1);
      setToasts((current) => [...current.slice(-2), next]);
    }
    previous.current = next;
    setLive(next);
  }

  const refresh = async () => apply(await api.get<InboxLive>('/api/me/notifications/live'));

  useEffect(() => {
    const controller = new AbortController();
    let stopped = false;
    let failures = 0;

    async function run() {
      while (!stopped) {
        try {
          const response = await fetch('/api/me/notifications/stream', {
            credentials: 'same-origin', cache: 'no-store', headers: { Accept: 'text/event-stream' }, signal: controller.signal,
          });
          if (response.status === 401) {
            signalUnauthenticated();
            return;
          }
          if (response.status === 403 || response.status === 404) {
            return;
          }
          if (!response.ok || !response.body) {
            throw new Error(`stream ${response.status}`);
          }
          failures = 0;
          const reader = response.body.pipeThrough(new TextDecoderStream()).getReader();
          let buffer = '';
          for (;;) {
            const { value, done } = await reader.read();
            if (done) {
              break;
            }
            const parsed = parseServerSentEvents(buffer + value);
            buffer = parsed.rest;
            parsed.events.filter((e) => e.event === 'inbox').forEach((e) => apply(JSON.parse(e.data) as InboxLive));
          }
        } catch {
          if (stopped) {
            return;
          }
          failures += 1;
          // While the stream is down the figure is still read now and then, so the badge never goes stale.
          await refresh().catch(() => undefined);
        }
        await new Promise((resolve) => window.setTimeout(resolve, failures === 0 ? 1000 : Math.min(30_000, 2000 * failures)));
      }
    }

    void run();
    return () => {
      stopped = true;
      controller.abort();
    };
  }, []);

  const value = useMemo<InboxLiveContext>(() => ({ live, changes, refresh }), [live, changes]);

  return (
    <Context.Provider value={value}>
      {children}
      {toasts.length > 0 && (
        <div className="toast-stack" role="status" aria-live="polite">
          {toasts.map((t) => (
            <div key={t.latestId} className="toast">
              <Icon name="bell" size={18} />
              <span>
                إشعار جديد: <strong>{(t.latestType && notificationTypeLabels[t.latestType]) ?? 'تحديث'}</strong>
              </span>
              <Link to="/notifications" onClick={() => setToasts((c) => c.filter((x) => x.latestId !== t.latestId))}>
                عرض
              </Link>
              <button type="button" className="icon-button" aria-label="إغلاق" onClick={() => setToasts((c) => c.filter((x) => x.latestId !== t.latestId))}>
                <Icon name="close" size={16} />
              </button>
            </div>
          ))}
        </div>
      )}
    </Context.Provider>
  );
}
