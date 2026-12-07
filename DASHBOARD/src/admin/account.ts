import { request } from '../shared/api';

/** Owner accounts of the Miles cloud (RELAY/accounts.js). Only the online dashboard uses them; phones pair with a key as before. */
export type Account = { email: string; name: string };
export type SavedComputer = { hostId: string; name: string; online: boolean };
export type Me = { user: Account; computers: SavedComputer[] };

// every account call carries this header: the cloud refuses account requests without it (a cross-site page cannot add it)
const H = { 'X-Miles-Account': '1' };
const call = <T,>(method: string, path: string, body?: unknown) =>
  request<T>('/api/account' + path, { method, headers: H, body: body === undefined ? undefined : JSON.stringify(body) });

export const me = () => call<Me>('GET', '/me');
export const login = (email: string, password: string) => call<{ user: Account }>('POST', '/login', { email, password });
export const register = (name: string, email: string, password: string) => call<{ user: Account }>('POST', '/register', { name, email, password });
export const logout = () => call<{ ok: true }>('POST', '/logout');
export const saveComputer = (hostId: string, key: string, name?: string) => call<{ computers: SavedComputer[] }>('POST', '/computers', { hostId, key, name });
export const renameComputer = (hostId: string, name: string) => call<{ computers: SavedComputer[] }>('PATCH', '/computers/' + hostId, { name });
export const removeComputer = (hostId: string) => call<{ computers: SavedComputer[] }>('DELETE', '/computers/' + hostId);
