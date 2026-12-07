import { useCallback, useEffect, useRef, useState } from 'react';
import { ApiError, request } from '../shared/api';
import { hostBase, inCloud, isHostId } from '../shared/cloud';
import { errorMessage } from '../shared/errors';
import { getLang, translate, useI18n, type Key, type Vars } from '../shared/i18n';

const KEY = 'lai.adminKey';
const HOST = 'lai.adminHost';
const MODE = 'lai.adminMode'; // 'account': a signed-in owner's saved computer (the cloud adds the key); otherwise the key from the link

/**
 * The host key arrives once in the URL fragment (#key=…, and in the cloud #host=…&key=…) from the Local AI Server app; it is kept for
 * this tab only. The fragment is never sent to any server.
 */
export function takeAdminKey(): string | null {
  applyAdminLink(location.hash);
  if (isAccountMode()) return 'account';
  const key = sessionStorage.getItem(KEY);
  if (!key || (inCloud() && !isHostId(sessionStorage.getItem(HOST)))) return null;
  return key;
}

/** Accepts "#host=…&key=…" or a whole pasted dashboard link. Returns true when it carried a key. */
export function applyAdminLink(text: string): boolean {
  const hash = new URLSearchParams(text.slice(text.indexOf('#') + 1));
  const k = hash.get('key');
  const h = hash.get('host');
  if (!k || (inCloud() && !isHostId(h))) return false;
  sessionStorage.setItem(KEY, k);
  sessionStorage.removeItem(MODE);
  if (isHostId(h)) sessionStorage.setItem(HOST, h);
  if (location.hash.includes('key=')) history.replaceState(null, '', location.pathname);
  return true;
}

export function signOutAdmin() {
  sessionStorage.removeItem(KEY);
  sessionStorage.removeItem(HOST);
  sessionStorage.removeItem(MODE);
}

/** Cloud accounts: manage one of the signed-in owner's saved computers. */
export function openAccountComputer(hostId: string) {
  sessionStorage.removeItem(KEY);
  sessionStorage.setItem(HOST, hostId);
  sessionStorage.setItem(MODE, 'account');
}

export const isAccountMode = (): boolean => inCloud() && sessionStorage.getItem(MODE) === 'account' && isHostId(sessionStorage.getItem(HOST));

/** The computer and key from a pasted or opened dashboard link (key mode), so a signed-in owner can save it to the account. */
export function linkedComputer(): { hostId: string; key: string } | null {
  const hostId = sessionStorage.getItem(HOST);
  const key = sessionStorage.getItem(KEY);
  return !isAccountMode() && isHostId(hostId) && key ? { hostId, key } : null;
}

/** '' on the AI computer, '/h/<hostId>' in the cloud. */
export const adminBase = (): string => hostBase(sessionStorage.getItem(HOST));

export function adminHeaders(): Record<string, string> {
  return isAccountMode() ? { 'X-Miles-Account': '1' } : { 'X-Admin-Key': sessionStorage.getItem(KEY) ?? '' };
}

let onForbidden: (() => void) | null = null;
export function setForbiddenHandler(f: () => void) {
  onForbidden = f;
}

export async function api<T>(path: string, init: RequestInit = {}): Promise<T> {
  try {
    return await request<T>(adminBase() + '/api/admin' + path, { ...init, headers: adminHeaders() });
  } catch (e) {
    if (e instanceof ApiError && e.status === 403 && e.code === 'ADMIN_ONLY') onForbidden?.();
    throw e;
  }
}

export const post = <T,>(path: string, body?: unknown) =>
  api<T>(path, { method: 'POST', body: body === undefined ? undefined : JSON.stringify(body) });

/** Polls an admin GET route. Returns data, the last error (as a sentence in the current language) and a reload function. */
export function usePoll<T>(path: string, intervalMs = 2000) {
  const { t } = useI18n();
  const [data, setData] = useState<T | null>(null);
  const [failure, setError] = useState<unknown>(null);
  const alive = useRef(true);
  const load = useCallback(async () => {
    try {
      const d = await api<T>(path);
      if (alive.current) {
        setData(d);
        setError(null);
      }
    } catch (e) {
      if (alive.current) setError(e);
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
  const error = failure == null ? null : errorMessage(t, failure);
  return { data, error, reload: load };
}

/** Any error as a sentence in the current language. */
export function errorText(e: unknown) {
  return errorMessage((k: Key, v?: Vars) => translate(getLang(), k, v), e);
}
