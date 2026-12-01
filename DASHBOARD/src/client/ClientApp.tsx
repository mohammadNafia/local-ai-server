import { useCallback, useEffect, useMemo, useState } from 'react';
import { ApiError, request } from '../shared/api';
import { Chat, type ChatBackend } from '../shared/Chat';
import { clearSession, guessDevice, loadSession, saveSession, type DeviceSession } from './session';

type ServerInfo = { name: string; model: { id: string; displayName: string; parameters: string } | null; runtime: string; ready: boolean; queue: { running: number; waiting: number } };

/** Reads (and removes from the address bar) a pairing code delivered in the URL fragment by the QR code. */
function takeCodeFromUrl(): string | null {
  const hash = new URLSearchParams(location.hash.replace(/^#/, ''));
  const code = hash.get('code');
  if (code) history.replaceState(null, '', location.pathname.startsWith('/pair') ? '/pair' : location.pathname);
  return code;
}

export function ClientApp() {
  const [session, setSession] = useState<DeviceSession | null>(loadSession);
  const [notice, setNotice] = useState<string | null>(null);
  const [linkCode] = useState<string | null>(takeCodeFromUrl);

  const signOut = useCallback((message: string | null) => {
    clearSession();
    setSession(null);
    setNotice(message);
  }, []);

  // A new QR scan on an already-paired browser pairs again (e.g. after the host revoked this device).
  const [pairing, setPairing] = useState<boolean>(() => !!linkCode);

  if (!session || pairing) {
    return (
      <Shell>
        <Pairing initialCode={linkCode} notice={notice} onPaired={(s) => { saveSession(s); setSession(s); setPairing(false); setNotice(null); history.replaceState(null, '', '/'); }} />
      </Shell>
    );
  }
  return <Paired session={session} onSignOut={signOut} />;
}

function Shell({ children, right }: { children: React.ReactNode; right?: React.ReactNode }) {
  return (
    <div className="client">
      <header className="client-header">
        <div className="brand">
          <span className="brand-mark" aria-hidden />
          <span>Local AI Server</span>
        </div>
        <div style={{ marginLeft: 'auto' }}>{right}</div>
      </header>
      <div className="client-body">{children}</div>
    </div>
  );
}

function Pairing({ initialCode, notice, onPaired }: { initialCode: string | null; notice: string | null; onPaired: (s: DeviceSession) => void }) {
  const guess = useMemo(() => guessDevice(), []);
  const [name, setName] = useState(guess.name);
  const [manual, setManual] = useState('');
  const [error, setError] = useState<string | null>(null);
  const [waiting, setWaiting] = useState<{ requestId: string; pollSecret: string } | null>(null);
  const [busy, setBusy] = useState(false);

  useEffect(() => {
    if (!waiting) return;
    let stopped = false;
    const tick = async () => {
      try {
        const r = await request<{ status: string; deviceId: string; token: string; deviceName: string; serverName: string }>('/api/pair/confirm', {
          method: 'POST',
          body: JSON.stringify(waiting),
        });
        if (stopped) return;
        if (r.status === 'paired') {
          onPaired({ token: r.token, deviceId: r.deviceId, deviceName: r.deviceName, serverName: r.serverName });
          return;
        }
      } catch (e) {
        if (stopped) return;
        if (e instanceof ApiError && e.code !== 'NETWORK' && e.status !== 429) {
          setWaiting(null);
          setError(e.message);
          return;
        }
      }
      if (!stopped) timer = window.setTimeout(tick, 2000);
    };
    let timer = window.setTimeout(tick, 600);
    return () => {
      stopped = true;
      clearTimeout(timer);
    };
  }, [waiting, onPaired]);

  async function submit(e: React.FormEvent) {
    e.preventDefault();
    const code = initialCode ?? manual.trim();
    if (!code) return setError('Enter the 6-digit code shown on the host computer.');
    setBusy(true);
    setError(null);
    try {
      const r = await request<{ requestId: string; pollSecret: string; status: string }>('/api/pair', {
        method: 'POST',
        body: JSON.stringify({ code, deviceName: name, platform: guess.platform }),
      });
      setWaiting({ requestId: r.requestId, pollSecret: r.pollSecret });
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Pairing failed.');
    } finally {
      setBusy(false);
    }
  }

  if (waiting) {
    return (
      <div className="center-page">
        <div className="card panel" style={{ textAlign: 'center' }}>
          <div className="spinner" aria-hidden />
          <h2>Waiting for the host to approve…</h2>
          <p className="muted">On the host computer, press <strong>Approve</strong> next to “{name}”.</p>
          <button className="btn ghost" onClick={() => setWaiting(null)}>Cancel</button>
        </div>
      </div>
    );
  }

  return (
    <div className="center-page">
      <form className="card panel stack" onSubmit={submit}>
        <div>
          <h1>Connect to the AI server</h1>
          <p className="muted">
            {initialCode
              ? 'Your pairing code was read from the QR code. Give this device a name the host will recognise.'
              : 'Scan the QR code shown on the host computer, or type its 6-digit code.'}
          </p>
        </div>
        {notice && <div className="alert warn">{notice}</div>}
        {!initialCode && (
          <label className="field">
            <span>Pairing code</span>
            <input
              type="text"
              className="code-input"
              inputMode="numeric"
              autoComplete="one-time-code"
              maxLength={6}
              value={manual}
              onChange={(e) => setManual(e.target.value.replace(/\D/g, ''))}
              placeholder="000000"
              aria-label="6-digit pairing code"
            />
          </label>
        )}
        <label className="field">
          <span>Device name</span>
          <input type="text" value={name} maxLength={60} onChange={(e) => setName(e.target.value)} required />
          <small>Shown to the host so they know who is asking.</small>
        </label>
        {error && <div className="alert error">{error}</div>}
        <button className="btn primary block" type="submit" disabled={busy || !name.trim() || (!initialCode && manual.length !== 6)}>
          {busy ? 'Connecting…' : 'Pair this device'}
        </button>
      </form>
    </div>
  );
}

function Paired({ session, onSignOut }: { session: DeviceSession; onSignOut: (msg: string | null) => void }) {
  const [server, setServer] = useState<ServerInfo | null>(null);
  const [offline, setOffline] = useState(false);
  const headers = useCallback(() => ({ Authorization: `Bearer ${session.token}` }), [session.token]);

  const onAuthError = useCallback(
    (e: ApiError) => {
      if (e.code === 'UNAUTHORIZED' || e.code === 'DEVICE_REVOKED') onSignOut(e.message);
    },
    [onSignOut],
  );

  useEffect(() => {
    let stopped = false;
    const load = async () => {
      try {
        const s = await request<ServerInfo>('/api/server', { headers: headers() });
        if (!stopped) {
          setServer(s);
          setOffline(false);
        }
      } catch (e) {
        if (stopped) return;
        if (e instanceof ApiError && e.status === 401) onAuthError(e);
        else setOffline(true);
      }
    };
    load();
    const t = setInterval(load, 5000);
    return () => {
      stopped = true;
      clearInterval(t);
    };
  }, [headers, onAuthError]);

  const backend = useMemo<ChatBackend>(
    () => ({
      headers,
      listUrl: '/api/conversations',
      conversationUrl: (id) => `/api/conversations/${encodeURIComponent(id)}`,
      clearUrl: (id) => `/api/conversations/${encodeURIComponent(id)}/clear`,
      streamUrl: '/api/chat/stream',
      cancelUrl: (r) => `/api/chat/${encodeURIComponent(r)}/cancel`,
      onAuthError,
    }),
    [headers, onAuthError],
  );

  const status = offline ? (
    <span className="badge err"><span className="dot" /> Server unreachable</span>
  ) : !server ? null : server.ready ? (
    <span className="badge ok"><span className="dot" /> {server.model?.displayName ?? 'AI'} ready</span>
  ) : server.model ? (
    <span className="badge warn"><span className="dot" /> {server.model.displayName}: {server.runtime === 'starting' ? 'starting' : 'loads on first question'}</span>
  ) : (
    <span className="badge err"><span className="dot" /> No model installed</span>
  );

  const disabledReason = server && !server.model ? 'The host has not installed an AI model yet.' : null;

  return (
    <Shell
      right={
        <div className="row">
          {status}
          <button className="btn ghost small" title={`Paired as ${session.deviceName}`} onClick={() => confirm('Forget this pairing on this device?') && onSignOut(null)}>
            {session.serverName ?? 'Server'} ⏏
          </button>
        </div>
      }
    >
      <Chat backend={backend} disabledReason={disabledReason} />
    </Shell>
  );
}
