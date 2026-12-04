import { useEffect, useState } from 'react';
import { api, errorText, usePoll } from '../adminApi';

type Settings = {
  serverName: string;
  autoApprovePairing: boolean;
  maxConcurrentRequests: number;
  maxQueuedRequests: number;
  maxQueuedPerDevice: number;
  contextTokens: number;
  maxReplyTokens: number;
  activeModelId: string | null;
  autoStartModel: boolean;
  discoveryEnabled: boolean;
  openAiApiEnabled: boolean;
  forceCpu: boolean;
  startWithWindows: boolean;
  systemPrompt: string;
  remoteAccessEnabled: boolean;
  relayUrl: string | null;
  relaySecret: string | null;
  remoteAdminEnabled: boolean;
};
type Remote = { state: 'off' | 'connecting' | 'connected' | 'error'; publicUrl: string | null; hostId: string | null; lastError: string | null; connectedSince: string | null };
type SettingsResponse = { settings: Settings; port: number; dataDirectory: string; listenOnLan: boolean };
type Audit = { id: number; at: string; type: string; actor: string; detail: string };

function Check({ label, hint, checked, onChange }: { label: string; hint: string; checked: boolean; onChange: (v: boolean) => void }) {
  return (
    <label className="check">
      <input type="checkbox" checked={checked} onChange={(e) => onChange(e.target.checked)} />
      <span>
        <strong>{label}</strong>
        <br />
        <span className="muted small">{hint}</span>
      </span>
    </label>
  );
}

function Num({ label, hint, value, onChange, min, max }: { label: string; hint: string; value: number; onChange: (v: number) => void; min: number; max: number }) {
  return (
    <label className="field">
      <span>{label}</span>
      <input type="number" min={min} max={max} value={value} onChange={(e) => onChange(Number(e.target.value))} />
      <small>{hint}</small>
    </label>
  );
}

function RemoteStatus() {
  const { data } = usePoll<Remote>('/remote', 3000);
  if (!data || data.state === 'off') return null;
  const tone = data.state === 'connected' ? 'ok' : data.state === 'error' ? 'error' : 'info';
  const text =
    data.state === 'connected'
      ? `Connected to ${data.publicUrl} as computer ${data.hostId}. Devices anywhere can open ${data.publicUrl}/app and type the pairing key.`
      : data.state === 'connecting'
        ? 'Connecting to the cloud…'
        : `Not connected: ${data.lastError ?? 'unknown error'} Retrying automatically.`;
  return <div className={'alert ' + tone}>{text}</div>;
}

function General() {
  const { data, reload } = usePoll<SettingsResponse>('/settings', 0);
  const [form, setForm] = useState<Settings | null>(null);
  const [msg, setMsg] = useState<{ tone: string; text: string } | null>(null);
  const [saving, setSaving] = useState(false);
  useEffect(() => {
    if (data && !form) setForm(data.settings);
  }, [data, form]);
  if (!form || !data) return <p className="muted">Loading…</p>;
  const set = <K extends keyof Settings>(k: K, v: Settings[K]) => setForm({ ...form, [k]: v });

  async function save(e: React.FormEvent) {
    e.preventDefault();
    setSaving(true);
    setMsg(null);
    try {
      const saved = await api<Settings>('/settings', { method: 'PUT', body: JSON.stringify(form) });
      setForm(saved);
      setMsg({ tone: 'ok', text: 'Settings saved.' });
      reload();
    } catch (err) {
      setMsg({ tone: 'error', text: errorText(err) });
    } finally {
      setSaving(false);
    }
  }

  return (
    <form className="stack" onSubmit={save}>
      <div className="card stack">
        <h2>Server</h2>
        <label className="field">
          <span>Server name</span>
          <input type="text" value={form.serverName} maxLength={40} onChange={(e) => set('serverName', e.target.value)} />
          <small>Shown on devices and announced on the local network.</small>
        </label>
        <Check label="Start with Windows" hint="Open the Local AI Server automatically when you sign in." checked={form.startWithWindows} onChange={(v) => set('startWithWindows', v)} />
        <Check label="Load the model on start" hint="The AI is ready as soon as the server starts." checked={form.autoStartModel} onChange={(v) => set('autoStartModel', v)} />
      </div>
      <div className="card stack">
        <h2>Network and devices</h2>
        <Check label="Announce on the local network" hint="Lets devices find this server automatically (mDNS, local-ai.local)." checked={form.discoveryEnabled} onChange={(v) => set('discoveryEnabled', v)} />
        <Check label="Approve new devices automatically" hint="Off is safer: you press Approve for each device that scans the QR code." checked={form.autoApprovePairing} onChange={(v) => set('autoApprovePairing', v)} />
        <Check label="OpenAI-compatible API" hint="Paired apps can use /v1/chat/completions with their device key." checked={form.openAiApiEnabled} onChange={(v) => set('openAiApiEnabled', v)} />
        <dl className="kv">
          <dt>Port</dt>
          <dd>{data.port} (change in appsettings.json; needs a restart)</dd>
          <dt>Listening</dt>
          <dd>{data.settings.remoteAccessEnabled ? 'internet (through the relay) only' : data.listenOnLan ? 'local network' : 'this computer only'}</dd>
          <dt>Data folder</dt>
          <dd className="mono">{data.dataDirectory}</dd>
        </dl>
      </div>
      <div className="card stack">
        <h2>Internet access</h2>
        <p className="muted small">
          Phones and computers anywhere in the world use this AI through the cloud: they open the cloud address and type the pairing key.
          This computer connects out to the cloud, so no router setup is needed. The AI model, chats and devices stay on this computer.
          While it is on, devices can only connect through the cloud.
        </p>
        <Check label="Allow access over the internet" hint="Internet-only: direct connections on the local network are refused while this is on." checked={form.remoteAccessEnabled} onChange={(v) => set('remoteAccessEnabled', v)} />
        <Check label="Manage from the online dashboard" hint="Lets you open this dashboard from anywhere with this computer's private link (tray menu → Copy online dashboard link)." checked={form.remoteAdminEnabled} onChange={(v) => set('remoteAdminEnabled', v)} />
        <details>
          <summary>Use another cloud</summary>
          <div className="stack" style={{ marginTop: 12 }}>
            <label className="field">
              <span>Cloud address</span>
              <input type="url" placeholder="Empty = the default cloud" value={form.relayUrl ?? ''} onChange={(e) => set('relayUrl', e.target.value || null)} />
              <small>Only for a self-hosted cloud (see RELAY/README.md).</small>
            </label>
            <label className="field">
              <span>Cloud access token</span>
              <input type="password" autoComplete="off" value={form.relaySecret ?? ''} onChange={(e) => set('relaySecret', e.target.value || null)} />
              <small>Only if that cloud requires one (its HOST_JOIN_TOKEN).</small>
            </label>
          </div>
        </details>
        <RemoteStatus />
      </div>
      <details className="card">
        <summary style={{ fontSize: 15, fontWeight: 600, color: 'var(--ink)', margin: 0 }}>Advanced</summary>
        <div className="stack" style={{ marginTop: 16 }}>
          <div className="form-grid">
            <Num label="Answers at the same time" hint="1 keeps this computer responsive; more needs a strong GPU." value={form.maxConcurrentRequests} min={1} max={8} onChange={(v) => set('maxConcurrentRequests', v)} />
            <Num label="Waiting line size" hint="Requests beyond this are told the server is busy." value={form.maxQueuedRequests} min={1} max={100} onChange={(v) => set('maxQueuedRequests', v)} />
            <Num label="Per-device line limit" hint="Stops one device from filling the line." value={form.maxQueuedPerDevice} min={1} max={20} onChange={(v) => set('maxQueuedPerDevice', v)} />
            <Num label="Context (tokens)" hint="How much conversation the model sees." value={form.contextTokens} min={1024} max={65536} onChange={(v) => set('contextTokens', v)} />
            <Num label="Longest answer (tokens)" hint="At most half of the context." value={form.maxReplyTokens} min={64} max={32768} onChange={(v) => set('maxReplyTokens', v)} />
          </div>
          <Check label="Use the processor only" hint="Ignore the graphics card (for driver problems)." checked={form.forceCpu} onChange={(v) => set('forceCpu', v)} />
          <label className="field">
            <span>Instructions for the AI</span>
            <textarea rows={4} value={form.systemPrompt} maxLength={4000} onChange={(e) => set('systemPrompt', e.target.value)} />
            <small>The current date, time and time zone are always added automatically.</small>
          </label>
        </div>
      </details>
      {msg && <div className={'alert ' + msg.tone}>{msg.text}</div>}
      <div className="row">
        <button className="btn primary" type="submit" disabled={saving}>
          {saving ? 'Saving…' : 'Save settings'}
        </button>
        <button className="btn ghost" type="button" onClick={() => { setForm(data.settings); setMsg(null); }}>
          Undo changes
        </button>
      </div>
    </form>
  );
}

function AuditView() {
  const { data, error } = usePoll<Audit[]>('/audit?limit=200', 5000);
  return (
    <div className="card">
      <h2>Audit history</h2>
      <p className="muted small">Security-relevant events. Never contains keys, tokens or chat text.</p>
      {error && <div className="alert error">{error}</div>}
      <div className="table-wrap">
        <table>
          <thead><tr><th>When</th><th>Event</th><th>By</th><th>Detail</th></tr></thead>
          <tbody>
            {(data ?? []).map((a) => (
              <tr key={a.id}><td style={{ whiteSpace: 'nowrap' }}>{new Date(a.at).toLocaleString()}</td><td className="mono">{a.type}</td><td>{a.actor}</td><td>{a.detail}</td></tr>
            ))}
          </tbody>
        </table>
      </div>
    </div>
  );
}

function LogsView() {
  const { data, error, reload } = usePoll<{ lines: string[] }>('/logs?lines=300', 0);
  return (
    <div className="card">
      <div className="spread">
        <h2>Logs</h2>
        <button className="btn small" onClick={reload}>Refresh</button>
      </div>
      <p className="muted small">Structured server log (JSON lines). Secrets are redacted.</p>
      {error && <div className="alert error">{error}</div>}
      <div className="logs">{(data?.lines ?? []).slice().reverse().join('\n') || 'No log lines yet.'}</div>
    </div>
  );
}

export function SettingsPage() {
  const [tab, setTab] = useState<'general' | 'audit' | 'logs'>('general');
  return (
    <div className="main-inner">
      <div className="page-head">
        <div>
          <h1>Settings</h1>
          <p>How the server behaves, plus its audit history and logs.</p>
        </div>
      </div>
      <div className="tabs" role="tablist">
        {(['general', 'audit', 'logs'] as const).map((t) => (
          <button key={t} role="tab" aria-selected={tab === t} className={tab === t ? 'active' : ''} onClick={() => setTab(t)}>
            {t === 'general' ? 'General' : t === 'audit' ? 'Audit history' : 'Logs'}
          </button>
        ))}
      </div>
      {tab === 'general' && <General />}
      {tab === 'audit' && <AuditView />}
      {tab === 'logs' && <LogsView />}
    </div>
  );
}
