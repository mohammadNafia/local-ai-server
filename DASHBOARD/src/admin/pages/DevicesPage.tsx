import { useCallback, useEffect, useState } from 'react';
import { api, errorText, post, usePoll } from '../adminApi';
import { useConfirm } from '../Confirm';
import type { DeviceDto } from '../types';
import { useI18n } from '../../shared/i18n';

type Session = { sessionId: string; url: string; manualCode: string; expiresAt: string; qrSvg: string; serverUrls: string[] };
type Pending = { requestId: string; deviceName: string; platform: string; address: string | null; createdAt: string; expiresAt: string };

function PairingPanel() {
  const { t } = useI18n();
  const [session, setSession] = useState<Session | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [now, setNow] = useState(Date.now());

  // Without forceNew the server returns the currently open session (the desktop app shows the same QR); "New code" forces a fresh one.
  const create = useCallback(async (forceNew = false) => {
    try {
      setSession(await post<Session>(forceNew ? '/pairing?forceNew=true' : '/pairing'));
      setError(null);
    } catch (e) {
      setError(errorText(e));
    }
  }, []);

  useEffect(() => {
    create();
  }, [create]);

  // countdown + automatic refresh when the code expires or has been used
  useEffect(() => {
    const t = setInterval(() => setNow(Date.now()), 1000);
    return () => clearInterval(t);
  }, []);
  useEffect(() => {
    if (!session) return;
    const t = setInterval(async () => {
      try {
        const r = await api<{ open: boolean }>(`/pairing/${session.sessionId}`);
        if (!r.open) create();
      } catch {
        /* transient */
      }
    }, 2000);
    return () => clearInterval(t);
  }, [session, create]);

  const left = session ? Math.max(0, Math.round((new Date(session.expiresAt).getTime() - now) / 1000)) : 0;
  useEffect(() => {
    if (session && left === 0) create();
  }, [left, session, create]);

  return (
    <div className="card">
      <h2>{t('dev.pair')}</h2>
      {error && <div className="alert error">{error}</div>}
      {session && (
        <div className="pair-layout" style={{ marginTop: 8 }}>
          <div className="qr-box">
            <img src={'data:image/svg+xml;utf8,' + encodeURIComponent(session.qrSvg)} alt={t('dev.qrAlt')} />
          </div>
          <div className="stack">
            <div>
              <p style={{ margin: 0 }}>
                <strong>1.</strong> {t('dev.step1')}
              </p>
              <p style={{ margin: 0 }}>
                <strong>2.</strong> {t('dev.step2')}
              </p>
              <p style={{ margin: 0 }}>
                <strong>3.</strong> {t('dev.step3')}
              </p>
            </div>
            <div>
              <div className="muted small">{t('dev.noCamera', { url: session.serverUrls[0] ?? t('dev.serverAddress') })}</div>
              <div className="manual-code" aria-label={t('dev.pairingKey')}>
                {session.manualCode.length === 8 ? session.manualCode.slice(0, 4) + '-' + session.manualCode.slice(4) : session.manualCode}
              </div>
              <div className="muted small">
                {t('dev.once', { t: `${Math.floor(left / 60)}:${String(left % 60).padStart(2, '0')}` })}
              </div>
            </div>
            <div className="row">
              <button className="btn" onClick={() => create(true)}>
                {t('dev.newCode')}
              </button>
            </div>
            <details>
              <summary>{t('common.advanced')}</summary>
              <dl className="kv">
                <dt>{t('dev.pairingLink')}</dt>
                <dd className="mono">{session.url.replace(/#code=.*/, '#code=…')}</dd>
                <dt>{t('dev.addresses')}</dt>
                <dd className="mono">{session.serverUrls.join(', ')}</dd>
              </dl>
            </details>
          </div>
        </div>
      )}
    </div>
  );
}

export function DevicesPage() {
  const { t, relative } = useI18n();
  const pending = usePoll<Pending[]>('/pairing-requests', 2000);
  const devices = usePoll<DeviceDto[]>('/devices', 5000);
  const [message, setMessage] = useState<{ tone: string; text: string } | null>(null);
  const [dialog, ask] = useConfirm();

  async function act(f: () => Promise<unknown>, ok?: string) {
    setMessage(null);
    try {
      await f();
      if (ok) setMessage({ tone: 'ok', text: ok });
    } catch (e) {
      setMessage({ tone: 'error', text: errorText(e) });
    } finally {
      pending.reload();
      devices.reload();
    }
  }

  async function rename(d: DeviceDto) {
    const name = prompt(t('dev.renamePrompt'), d.displayName);
    if (name == null || !name.trim()) return;
    act(() => api(`/devices/${d.id}`, { method: 'PATCH', body: JSON.stringify({ displayName: name }) }), t('dev.renamed'));
  }

  async function revoke(d: DeviceDto) {
    if (!(await ask({ title: t('dev.revokeTitle', { name: d.displayName }), body: t('dev.revokeBody'), ok: t('dev.revoke'), danger: true })))
      return;
    act(() => api(`/devices/${d.id}`, { method: 'DELETE' }), t('dev.revoked', { name: d.displayName }));
  }

  const list = devices.data ?? [];
  return (
    <div className="main-inner stack">
      {dialog}
      <div className="page-head" style={{ marginBottom: 0 }}>
        <div>
          <h1>{t('dev.title')}</h1>
          <p>{t('dev.sub')}</p>
        </div>
      </div>
      {message && <div className={'alert ' + message.tone}>{message.text}</div>}
      {(pending.data?.length ?? 0) > 0 && (
        <div className="stack">
          {pending.data!.map((p) => (
            <div key={p.requestId} className="request-card spread">
              <div>
                <strong>{t('dev.wants', { name: p.deviceName })}</strong>
                <div className="small muted">
                  {p.platform} · <span className="mono">{p.address ?? t('dev.unknownAddress')}</span> · {t('dev.asked', { when: relative(p.createdAt) })}
                </div>
              </div>
              <div className="row">
                <button className="btn" onClick={() => act(() => post(`/pairing-requests/${p.requestId}/deny`), t('dev.denied'))}>
                  {t('dev.deny')}
                </button>
                <button className="btn primary" onClick={() => act(() => post(`/pairing-requests/${p.requestId}/approve`), t('dev.approved', { name: p.deviceName }))}>
                  {t('dev.approve')}
                </button>
              </div>
            </div>
          ))}
        </div>
      )}
      <PairingPanel />
      <div className="card">
        <h2>{t('dev.paired')}</h2>
        {devices.error && <div className="alert error">{devices.error}</div>}
        {list.length === 0 ? (
          <p className="muted">{t('dev.none')}</p>
        ) : (
          <div className="table-wrap">
            <table>
              <thead>
                <tr>
                  <th>{t('dev.col.name')}</th>
                  <th>{t('dev.col.type')}</th>
                  <th>{t('dev.col.status')}</th>
                  <th>{t('dev.col.seen')}</th>
                  <th>{t('dev.col.address')}</th>
                  <th />
                </tr>
              </thead>
              <tbody>
                {list.map((d) => (
                  <tr key={d.id}>
                    <td>
                      <strong><bdi>{d.displayName}</bdi></strong>
                      <div className="small muted">{t('dev.pairedAgo', { when: relative(d.createdAt) })}</div>
                    </td>
                    <td>{d.platform}</td>
                    <td>{d.status === 'active' ? <span className="badge ok">{t('dev.active')}</span> : <span className="badge err">{t('dev.revokedAgo', { when: relative(d.revokedAt) })}</span>}</td>
                    <td>{relative(d.lastSeenAt)}</td>
                    <td className="mono">{d.lastAddress ?? '—'}</td>
                    <td>
                      <div className="row" style={{ justifyContent: 'flex-end' }}>
                        <button className="btn ghost small" onClick={() => rename(d)}>
                          {t('dev.rename')}
                        </button>
                        {d.status === 'active' && (
                          <button className="btn ghost small" style={{ color: 'var(--err)' }} onClick={() => revoke(d)}>
                            {t('dev.revoke')}
                          </button>
                        )}
                      </div>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </div>
    </div>
  );
}
