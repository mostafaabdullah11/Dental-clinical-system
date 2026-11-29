import { useEffect, useRef } from 'react';
import { useInboxChanges } from './InboxLive';

/** Reception works the day live: what others record (an arrival, a payment, a Visit) shows within this many seconds at most. */
const RefreshSeconds = 30;

/** Reloads every few seconds while the page is visible, and at once when a notification arrives. */
export function useLiveReload(reload: () => void) {
  const latest = useRef(reload);
  latest.current = reload;
  useInboxChanges(() => latest.current());
  useEffect(() => {
    const timer = window.setInterval(() => {
      if (document.visibilityState === 'visible') {
        latest.current();
      }
    }, RefreshSeconds * 1000);
    return () => window.clearInterval(timer);
  }, []);
}
