import { useCallback, useEffect, useRef, useState } from 'react';
import { ApiError, request } from '../shared/api';

const KEY = 'lai.adminKey';

/** The host key arrives once in the URL fragment (#key=…) from the Local AI Server app; it is kept for this tab only. */
export function takeAdminKey(): string | null {
  const hash = new URLSearchParams(location.hash.replace(/^#/, ''));
  const k = hash.get('key');
  if (k) {
    sessionStorage.setItem(KEY, k);
    history.replaceState(null, '', location.pathname);
  }
  return sessionStorage.getItem(KEY);
}

export function adminHeaders(): Record<string, string> {
  return { 'X-Admin-Key': sessionStorage.getItem(KEY) ?? '' };
}

let onForbidden: (() => void) | null = null;
export function setForbiddenHandler(f: () => void) {
  onForbidden = f;
}

export async function api<T>(path: string, init: RequestInit = {}): Promise<T> {
  try {
    return await request<T>('/api/admin' + path, { ...init, headers: adminHeaders() });
  } catch (e) {
    if (e instanceof ApiError && e.status === 403 && e.code === 'ADMIN_ONLY') onForbidden?.();
    throw e;
  }
}

export const post = <T,>(path: string, body?: unknown) =>
  api<T>(path, { method: 'POST', body: body === undefined ? undefined : JSON.stringify(body) });

/** Polls an admin GET route. Returns data, the last error message and a reload function. */
export function usePoll<T>(path: string, intervalMs = 2000) {
  const [data, setData] = useState<T | null>(null);
  const [error, setError] = useState<string | null>(null);
  const alive = useRef(true);
  const load = useCallback(async () => {
    try {
      const d = await api<T>(path);
      if (alive.current) {
        setData(d);
        setError(null);
      }
    } catch (e) {
      if (alive.current) setError(e instanceof Error ? e.message : 'Request failed.');
    }
  }, [path]);
  useEffect(() => {
    alive.current = true;
    load();
    const t = intervalMs > 0 ? setInterval(load, intervalMs) : undefined;
    return () => {
      alive.current = false;
      if (t) clearInterval(t);
    };
  }, [load, intervalMs]);
  return { data, error, reload: load };
}

export function errorText(e: unknown) {
  return e instanceof Error ? e.message : 'Something went wrong.';
}
