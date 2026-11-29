import { useCallback, useEffect, useRef, useState } from 'react';
import { api } from '../api/client';

/**
 * Loads a resource; data lives only in component memory (no browser storage, no persistent cache). A null URL loads nothing (a
 * section the signed-in role does not have).
 *
 * Only the NEWEST request may set the data or the error: when the URL changes quickly (e.g. clicking day 8, then day 21), a slower answer
 * for the earlier URL is dropped instead of overwriting the newer one. `stale` is true while the data shown still belongs to a previous URL
 * (the new one is loading) — a page that must never show the previous filter's rows (the Leads list) hides them while `stale`.
 */
export function useLoad<T>(url: string | null) {
  const [loaded, setLoaded] = useState<{ url: string | null; data: T | null }>({ url: null, data: null });
  const [error, setError] = useState<unknown>(null);
  const latest = useRef(0);

  const reload = useCallback(async () => {
    if (url === null) {
      return;
    }
    const ticket = ++latest.current;
    try {
      setError(null);
      const data = await api.get<T>(url);
      if (ticket === latest.current) {
        setLoaded({ url, data });
      }
    } catch (e) {
      if (ticket === latest.current) {
        setError(e);
      }
    }
  }, [url]);

  useEffect(() => {
    void reload();
  }, [reload]);

  return { data: loaded.data, error, reload, stale: loaded.data !== null && loaded.url !== url };
}
