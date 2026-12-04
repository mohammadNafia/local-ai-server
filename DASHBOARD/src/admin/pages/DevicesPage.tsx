import { useCallback, useEffect, useState } from 'react';
import { api, errorText, post, usePoll } from '../adminApi';
import { useConfirm } from '../Confirm';
import type { DeviceDto } from '../types';
import { relative } from '../../shared/util';

type Session = { sessionId: string; url: string; manualCode: string; expiresAt: string; qrSvg: string; serverUrls: string[] };
type Pending = { requestId: string; deviceName: string; platform: string; address: string | null; createdAt: string; expiresAt: string };

function PairingPanel() {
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
      <h2>Pair a device</h2>
      {error && <div className="alert error">{error}</div>}
      {session && (
        <div className="pair-layout" style={{ marginTop: 8 }}>
          <div className="qr-box">
            <img src={'data:image/svg+xml;utf8,' + encodeURIComponent(session.qrSvg)} alt="Pairing QR code" />
          </div>
          <div className="stack">
            <div>
              <p style={{ margin: 0 }}>
                <strong>1.</strong> Connect the phone, tablet or computer to the internet (or to the same Wi-Fi as this computer when internet access is off in Settings).
              </p>
              <p style={{ margin: 0 }}>
                <strong>2.</strong> Scan the QR code with its camera.
              </p>
              <p style={{ margin: 0 }}>
                <strong>3.</strong> Approve it here when it asks to join.
              </p>
            </div>
            <div>
              <div className="muted small">No camera? Open {session.serverUrls[0] ?? 'the server address'} on the device and type this pairing key:</div>
              <div className="manual-code" aria-label="Pairing key">
                {session.manualCode.length === 8 ? session.manualCode.slice(0, 4) + '-' + session.manualCode.slice(4) : session.manualCode}
              </div>
              <div className="muted small">
                Works once · new code in {Math.floor(left / 60)}:{String(left % 60).padStart(2, '0')}
              </div>
            </div>
            <div className="row">
              <button className="btn" onClick={() => create(true)}>
                New code
              </button>
            </div>
            <details>
              <summary>Advanced</summary>
              <dl className="kv">
                <dt>Pairing link</dt>
                <dd className="mono">{session.url.replace(/#code=.*/, '#code=…')}</dd>
                <dt>Server addresses</dt>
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
    const name = prompt('New name for this device', d.displayName);
    if (name == null || !name.trim()) return;
    act(() => api(`/devices/${d.id}`, { method: 'PATCH', body: JSON.stringify({ displayName: name }) }), 'Device renamed.');
  }

  async function revoke(d: DeviceDto) {
    if (!(await ask({ title: `Remove “${d.displayName}”?`, body: 'It immediately loses access and must scan a new QR code to come back. Other devices are not affected.', ok: 'Revoke access', danger: true })))
      return;
    act(() => api(`/devices/${d.id}`, { method: 'DELETE' }), `“${d.displayName}” can no longer use this server.`);
  }

  const list = devices.data ?? [];
  return (
    <div className="main-inner stack">
      {dialog}
      <div className="page-head" style={{ marginBottom: 0 }}>
        <div>
          <h1>Devices</h1>
          <p>Every device gets its own key. Removing one never affects the others.</p>
        </div>
      </div>
      {message && <div className={'alert ' + message.tone}>{message.text}</div>}
      {(pending.data?.length ?? 0) > 0 && (
        <div className="stack">
          {pending.data!.map((p) => (
            <div key={p.requestId} className="request-card spread">
              <div>
                <strong>“{p.deviceName}” wants to use this AI server</strong>
                <div className="small muted">
                  {p.platform} · {p.address ?? 'unknown address'} · asked {relative(p.createdAt)}
                </div>
              </div>
              <div className="row">
                <button className="btn" onClick={() => act(() => post(`/pairing-requests/${p.requestId}/deny`), 'Request declined.')}>
                  Deny
                </button>
                <button className="btn primary" onClick={() => act(() => post(`/pairing-requests/${p.requestId}/approve`), `“${p.deviceName}” is now paired.`)}>
                  Approve
                </button>
              </div>
            </div>
          ))}
        </div>
      )}
      <PairingPanel />
      <div className="card">
        <h2>Paired devices</h2>
        {devices.error && <div className="alert error">{devices.error}</div>}
        {list.length === 0 ? (
          <p className="muted">No devices yet. Scan the QR code above from a phone.</p>
        ) : (
          <div className="table-wrap">
            <table>
              <thead>
                <tr>
                  <th>Name</th>
                  <th>Type</th>
                  <th>Status</th>
                  <th>Last seen</th>
                  <th>Address</th>
                  <th />
                </tr>
              </thead>
              <tbody>
                {list.map((d) => (
                  <tr key={d.id}>
                    <td>
                      <strong>{d.displayName}</strong>
                      <div className="small muted">paired {relative(d.createdAt)}</div>
                    </td>
                    <td>{d.platform}</td>
                    <td>{d.status === 'active' ? <span className="badge ok">Active</span> : <span className="badge err">Revoked {relative(d.revokedAt)}</span>}</td>
                    <td>{relative(d.lastSeenAt)}</td>
                    <td className="mono">{d.lastAddress ?? '—'}</td>
                    <td>
                      <div className="row" style={{ justifyContent: 'flex-end' }}>
                        <button className="btn ghost small" onClick={() => rename(d)}>
                          Rename
                        </button>
                        {d.status === 'active' && (
                          <button className="btn ghost small" style={{ color: 'var(--err)' }} onClick={() => revoke(d)}>
                            Revoke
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
