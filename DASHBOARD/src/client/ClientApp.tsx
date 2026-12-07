import { useCallback, useEffect, useMemo, useState } from 'react';
import { ApiError, request } from '../shared/api';
import { Chat, type ChatBackend } from '../shared/Chat';
import { clientHome, hostBase, inCloud, isHostId } from '../shared/cloud';
import { clearSession, guessDevice, loadSession, saveSession, type DeviceSession } from './session';
import { errorMessage } from '../shared/errors';
import { useI18n } from '../shared/i18n';
import { LangSwitch } from '../shared/LangSwitch';
import { SignOut } from '../shared/icons';

type ServerInfo = { name: string; model: { id: string; displayName: string; parameters: string } | null; runtime: string; ready: boolean; queue: { running: number; waiting: number } };

type LinkCode = { code: string; hostId: string | null };

/** Reads (and removes from the address bar) a pairing code (and, in the cloud, the AI computer's id) delivered in the URL fragment by the QR code. */
function takeCodeFromUrl(): LinkCode | null {
  const hash = new URLSearchParams(location.hash.replace(/^#/, ''));
  const code = hash.get('code');
  const host = hash.get('host');
  if (code) history.replaceState(null, '', location.pathname.startsWith('/pair') ? '/pair' : location.pathname);
  return code ? { code, hostId: isHostId(host) ? host : null } : null;
}

const KEY_CHARS = /[^23456789ABCDEFGHJKMNPQRSTUVWXYZ]/g;
/** "k7q4 mx2p" → "K7Q4-MX2P" while typing. */
function formatKey(raw: string): string {
  const k = raw.toUpperCase().replace(KEY_CHARS, '').slice(0, 8);
  return k.length > 4 ? k.slice(0, 4) + '-' + k.slice(4) : k;
}

export function ClientApp() {
  const [session, setSession] = useState<DeviceSession | null>(loadSession);
  const [notice, setNotice] = useState<string | null>(null);
  const [linkCode] = useState<LinkCode | null>(takeCodeFromUrl);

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
        <Pairing initialCode={linkCode} notice={notice} onPaired={(s) => { saveSession(s); setSession(s); setPairing(false); setNotice(null); history.replaceState(null, '', clientHome()); }} />
      </Shell>
    );
  }
  return <Paired session={session} onSignOut={signOut} />;
}

function Shell({ children, right }: { children: React.ReactNode; right?: React.ReactNode }) {
  const { t } = useI18n();
  return (
    <div className="client">
      <header className="client-header">
        <div className="brand">
          <span className="brand-mark" aria-hidden />
          <span lang="en">{t('app.name')}</span>
        </div>
        <div className="row" style={{ marginInlineStart: 'auto' }}>
          {right}
          <LangSwitch />
        </div>
      </header>
      <div className="client-body">{children}</div>
    </div>
  );
}

function Pairing({ initialCode, notice, onPaired }: { initialCode: LinkCode | null; notice: string | null; onPaired: (s: DeviceSession) => void }) {
  const { t } = useI18n();
  const guess = useMemo(() => guessDevice(), []);
  const [name, setName] = useState(guess.name);
  const [manual, setManual] = useState('');
  const [error, setError] = useState<string | null>(null);
  const [waiting, setWaiting] = useState<{ requestId: string; pollSecret: string; hostId: string | null } | null>(null);
  const [busy, setBusy] = useState(false);

  useEffect(() => {
    if (!waiting) return;
    let stopped = false;
    const tick = async () => {
      try {
        const r = await request<{ status: string; deviceId: string; token: string; deviceName: string; serverName: string }>(hostBase(waiting.hostId) + '/api/pair/confirm', {
          method: 'POST',
          body: JSON.stringify({ requestId: waiting.requestId, pollSecret: waiting.pollSecret }),
        });
        if (stopped) return;
        if (r.status === 'paired') {
          onPaired({ token: r.token, deviceId: r.deviceId, deviceName: r.deviceName, serverName: r.serverName, hostId: waiting.hostId });
          return;
        }
      } catch (e) {
        if (stopped) return;
        if (e instanceof ApiError && e.code !== 'NETWORK' && e.status !== 429) {
          setWaiting(null);
          setError(errorMessage(t, e));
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
  }, [waiting, onPaired, t]);

  async function submit(e: React.FormEvent) {
    e.preventDefault();
    const code = initialCode?.code ?? manual.replace('-', '');
    if (!code) return setError(t('client.enterKey'));
    setBusy(true);
    setError(null);
    try {
      // in the cloud a typed key first finds its AI computer; a QR code already names it
      let hostId = initialCode?.hostId ?? null;
      if (inCloud() && !hostId) hostId = (await request<{ hostId: string }>('/api/resolve', { method: 'POST', body: JSON.stringify({ code }) })).hostId;
      const r = await request<{ requestId: string; pollSecret: string; status: string }>(hostBase(hostId) + '/api/pair', {
        method: 'POST',
        body: JSON.stringify({ code, deviceName: name, platform: guess.platform }),
      });
      setWaiting({ requestId: r.requestId, pollSecret: r.pollSecret, hostId });
    } catch (err) {
      setError(errorMessage(t, err) || t('client.pairFailed'));
    } finally {
      setBusy(false);
    }
  }

  if (waiting) {
    return (
      <div className="center-page">
        <div className="card panel" style={{ textAlign: 'center' }}>
          <div className="spinner" aria-hidden />
          <h2>{t('client.waiting')}</h2>
          <p className="muted">{t('client.waitingBody', { name })}</p>
          <button className="btn ghost" onClick={() => setWaiting(null)}>{t('common.cancel')}</button>
        </div>
      </div>
    );
  }

  return (
    <div className="center-page">
      <form className="card panel stack" onSubmit={submit}>
        <div>
          <h1 style={{ fontSize: 28 }}>{t('client.connect')}</h1>
          <p className="muted">
            {initialCode ? t('client.fromQr') : t('client.typeKey')}
          </p>
        </div>
        {notice && <div className="alert warn">{notice}</div>}
        {!initialCode && (
          <label className="field">
            <span>{t('client.key')}</span>
            <input
              type="text"
              className="code-input"
              autoCapitalize="characters"
              autoComplete="one-time-code"
              spellCheck={false}
              maxLength={9}
              value={manual}
              onChange={(e) => setManual(formatKey(e.target.value))}
              placeholder="K7Q4-MX2P"
              aria-label={t('client.keyAria')}
            />
          </label>
        )}
        <label className="field">
          <span>{t('client.name')}</span>
          <input type="text" dir="auto" value={name} maxLength={60} onChange={(e) => setName(e.target.value)} required />
          <small>{t('client.nameHint')}</small>
        </label>
        {error && <div className="alert error">{error}</div>}
        <button className="btn primary block" type="submit" disabled={busy || !name.trim() || (!initialCode && manual.replace('-', '').length !== 8)}>
          {busy ? t('client.connecting') : t('client.pair')}
        </button>
      </form>
      {inCloud() && (
        <p className="muted small" style={{ textAlign: 'center', marginTop: 16 }}>
          {t('client.noComputer')} <a href="/#start">{t('client.getMiles')}</a> · <a href="/admin">{t('client.dashboardLink')}</a>
        </p>
      )}
    </div>
  );
}

function Paired({ session, onSignOut }: { session: DeviceSession; onSignOut: (msg: string | null) => void }) {
  const { t } = useI18n();
  const [server, setServer] = useState<ServerInfo | null>(null);
  const [offline, setOffline] = useState(false);
  const headers = useCallback(() => ({ Authorization: `Bearer ${session.token}` }), [session.token]);
  const base = hostBase(session.hostId);

  const onAuthError = useCallback(
    (e: ApiError) => {
      if (e.code === 'UNAUTHORIZED' || e.code === 'DEVICE_REVOKED') onSignOut(errorMessage(t, e));
    },
    [onSignOut, t],
  );

  useEffect(() => {
    let stopped = false;
    const load = async () => {
      try {
        const s = await request<ServerInfo>(base + '/api/server', { headers: headers() });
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
  }, [headers, onAuthError, base]);

  const backend = useMemo<ChatBackend>(
    () => ({
      headers,
      listUrl: base + '/api/conversations',
      conversationUrl: (id) => `${base}/api/conversations/${encodeURIComponent(id)}`,
      clearUrl: (id) => `${base}/api/conversations/${encodeURIComponent(id)}/clear`,
      streamUrl: base + '/api/chat/stream',
      cancelUrl: (r) => `${base}/api/chat/${encodeURIComponent(r)}/cancel`,
      onAuthError,
    }),
    [headers, onAuthError, base],
  );

  const status = offline ? (
    <span className="badge err"><span className="dot" /> {t('client.offline')}</span>
  ) : !server ? null : server.ready ? (
    <span className="badge ok"><span className="dot" /> {server.model ? <bdi>{t('client.ready', { model: server.model.displayName })}</bdi> : t('client.aiReady')}</span>
  ) : server.model ? (
    <span className="badge warn"><span className="dot" /> <bdi>{server.model.displayName}</bdi>: {server.runtime === 'starting' ? t('client.starting') : t('client.firstQuestion')}</span>
  ) : (
    <span className="badge err"><span className="dot" /> {t('client.noModel')}</span>
  );

  const disabledReason = server && !server.model ? t('client.noModelReason') : null;

  return (
    <Shell
      right={
        <div className="row">
          {status}
          <button className="btn ghost small" title={t('client.pairedAs', { name: session.deviceName })} onClick={() => confirm(t('client.forget')) && onSignOut(null)}>
            <bdi>{session.serverName ?? t('client.server')}</bdi> <SignOut weight="bold" className="fwd" />
          </button>
        </div>
      }
    >
      <Chat backend={backend} disabledReason={disabledReason} />
    </Shell>
  );
}
