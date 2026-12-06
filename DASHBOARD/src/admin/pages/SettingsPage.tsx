import { useEffect, useState } from 'react';
import { api, errorText, usePoll } from '../adminApi';
import { useI18n } from '../../shared/i18n';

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
  /** Extra model folders (edited on the Models page); kept as loaded so saving here never clears them. */
  modelFolders: string[];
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
  const { t } = useI18n();
  const { data } = usePoll<Remote>('/remote', 3000);
  if (!data || data.state === 'off') return null;
  const tone = data.state === 'connected' ? 'ok' : data.state === 'error' ? 'error' : 'info';
  const text =
    data.state === 'connected'
      ? t('set.remote.connected', { url: data.publicUrl ?? '', id: data.hostId ?? '' })
      : data.state === 'connecting'
        ? t('set.remote.connecting')
        : t('set.remote.error', { error: data.lastError ?? t('common.unknown') });
  return <div className={'alert ' + tone}>{text}</div>;
}

function General() {
  const { t } = useI18n();
  const { data, reload } = usePoll<SettingsResponse>('/settings', 0);
  const [form, setForm] = useState<Settings | null>(null);
  const [msg, setMsg] = useState<{ tone: string; text: string } | null>(null);
  const [saving, setSaving] = useState(false);
  useEffect(() => {
    if (data && !form) setForm(data.settings);
  }, [data, form]);
  if (!form || !data) return <div className="skeleton" aria-label={t('common.loading')} />;
  const set = <K extends keyof Settings>(k: K, v: Settings[K]) => setForm({ ...form, [k]: v });

  async function save(e: React.FormEvent) {
    e.preventDefault();
    setSaving(true);
    setMsg(null);
    try {
      const saved = await api<Settings>('/settings', { method: 'PUT', body: JSON.stringify(form) });
      setForm(saved);
      setMsg({ tone: 'ok', text: t('set.saved') });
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
        <h2>{t('set.server')}</h2>
        <label className="field">
          <span>{t('set.name')}</span>
          <input type="text" value={form.serverName} maxLength={40} onChange={(e) => set('serverName', e.target.value)} />
          <small>{t('set.nameHint')}</small>
        </label>
        <Check label={t('set.startWin')} hint={t('set.startWinHint')} checked={form.startWithWindows} onChange={(v) => set('startWithWindows', v)} />
        <Check label={t('set.autoLoad')} hint={t('set.autoLoadHint')} checked={form.autoStartModel} onChange={(v) => set('autoStartModel', v)} />
      </div>
      <div className="card stack">
        <h2>{t('set.network')}</h2>
        <Check label={t('set.discovery')} hint={t('set.discoveryHint')} checked={form.discoveryEnabled} onChange={(v) => set('discoveryEnabled', v)} />
        <Check label={t('set.autoApprove')} hint={t('set.autoApproveHint')} checked={form.autoApprovePairing} onChange={(v) => set('autoApprovePairing', v)} />
        <Check label={t('set.openai')} hint={t('set.openaiHint')} checked={form.openAiApiEnabled} onChange={(v) => set('openAiApiEnabled', v)} />
        <dl className="kv">
          <dt>{t('set.port')}</dt>
          <dd>{t('set.portValue', { p: data.port })}</dd>
          <dt>{t('set.listening')}</dt>
          <dd>{t(data.settings.remoteAccessEnabled ? 'set.listen.relay' : data.listenOnLan ? 'set.listen.lan' : 'set.listen.local')}</dd>
          <dt>{t('set.dataFolder')}</dt>
          <dd className="mono">{data.dataDirectory}</dd>
        </dl>
      </div>
      <div className="card stack">
        <h2>{t('set.internet')}</h2>
        <p className="muted small">{t('set.internetBody')}</p>
        <Check label={t('set.remote')} hint={t('set.remoteHint')} checked={form.remoteAccessEnabled} onChange={(v) => set('remoteAccessEnabled', v)} />
        <Check label={t('set.remoteAdmin')} hint={t('set.remoteAdminHint')} checked={form.remoteAdminEnabled} onChange={(v) => set('remoteAdminEnabled', v)} />
        <details>
          <summary>{t('set.otherCloud')}</summary>
          <div className="stack" style={{ marginTop: 12 }}>
            <label className="field">
              <span>{t('set.cloudUrl')}</span>
              <input type="url" dir="ltr" placeholder={t('set.cloudUrlPh')} value={form.relayUrl ?? ''} onChange={(e) => set('relayUrl', e.target.value || null)} />
              <small>{t('set.cloudUrlHint')}</small>
            </label>
            <label className="field">
              <span>{t('set.cloudToken')}</span>
              <input type="password" autoComplete="off" value={form.relaySecret ?? ''} onChange={(e) => set('relaySecret', e.target.value || null)} />
              <small>{t('set.cloudTokenHint')}</small>
            </label>
          </div>
        </details>
        <RemoteStatus />
      </div>
      <details className="card">
        <summary style={{ fontSize: 15, fontWeight: 600, color: 'var(--ink)', margin: 0 }}>{t('set.advanced')}</summary>
        <div className="stack" style={{ marginTop: 16 }}>
          <div className="form-grid">
            <Num label={t('set.concurrent')} hint={t('set.concurrentHint')} value={form.maxConcurrentRequests} min={1} max={8} onChange={(v) => set('maxConcurrentRequests', v)} />
            <Num label={t('set.queueSize')} hint={t('set.queueSizeHint')} value={form.maxQueuedRequests} min={1} max={100} onChange={(v) => set('maxQueuedRequests', v)} />
            <Num label={t('set.perDevice')} hint={t('set.perDeviceHint')} value={form.maxQueuedPerDevice} min={1} max={20} onChange={(v) => set('maxQueuedPerDevice', v)} />
            <Num label={t('set.context')} hint={t('set.contextHint')} value={form.contextTokens} min={1024} max={65536} onChange={(v) => set('contextTokens', v)} />
            <Num label={t('set.reply')} hint={t('set.replyHint')} value={form.maxReplyTokens} min={64} max={32768} onChange={(v) => set('maxReplyTokens', v)} />
          </div>
          <Check label={t('set.cpuOnly')} hint={t('set.cpuOnlyHint')} checked={form.forceCpu} onChange={(v) => set('forceCpu', v)} />
          <label className="field">
            <span>{t('set.prompt')}</span>
            <textarea rows={4} dir="auto" value={form.systemPrompt} maxLength={4000} onChange={(e) => set('systemPrompt', e.target.value)} />
            <small>{t('set.promptHint')}</small>
          </label>
        </div>
      </details>
      {msg && <div className={'alert ' + msg.tone}>{msg.text}</div>}
      <div className="row">
        <button className="btn primary" type="submit" disabled={saving}>
          {saving ? t('set.saving') : t('set.save')}
        </button>
        <button className="btn ghost" type="button" onClick={() => { setForm(data.settings); setMsg(null); }}>
          {t('set.undo')}
        </button>
      </div>
    </form>
  );
}

function AuditView() {
  const { t, dateTime } = useI18n();
  const { data, error } = usePoll<Audit[]>('/audit?limit=200', 5000);
  return (
    <div className="card">
      <h2>{t('set.audit')}</h2>
      <p className="muted small">{t('set.auditSub')}</p>
      {error && <div className="alert error">{error}</div>}
      <div className="table-wrap">
        <table>
          <thead><tr><th>{t('set.col.when')}</th><th>{t('set.col.event')}</th><th>{t('set.col.by')}</th><th>{t('set.col.detail')}</th></tr></thead>
          <tbody>
            {(data ?? []).map((a) => (
              <tr key={a.id}><td style={{ whiteSpace: 'nowrap' }}>{dateTime(a.at)}</td><td className="mono">{a.type}</td><td>{a.actor}</td><td dir="auto">{a.detail}</td></tr>
            ))}
          </tbody>
        </table>
      </div>
    </div>
  );
}

function LogsView() {
  const { t } = useI18n();
  const { data, error, reload } = usePoll<{ lines: string[] }>('/logs?lines=300', 0);
  return (
    <div className="card">
      <div className="spread">
        <h2>{t('set.logs')}</h2>
        <button className="btn small" onClick={reload}>{t('common.refresh')}</button>
      </div>
      <p className="muted small">{t('set.logsSub')}</p>
      {error && <div className="alert error">{error}</div>}
      <div className="logs">{(data?.lines ?? []).slice().reverse().join('\n') || t('set.noLogs')}</div>
    </div>
  );
}

export function SettingsPage() {
  const { t } = useI18n();
  const [tab, setTab] = useState<'general' | 'audit' | 'logs'>('general');
  return (
    <div className="main-inner">
      <div className="page-head">
        <div>
          <h1>{t('set.title')}</h1>
          <p>{t('set.sub')}</p>
        </div>
      </div>
      <div className="tabs" role="tablist" aria-label={t('set.title')}>
        {(['general', 'audit', 'logs'] as const).map((x) => (
          <button key={x} role="tab" aria-selected={tab === x} className={tab === x ? 'active' : ''} onClick={() => setTab(x)}>
            {t(x === 'general' ? 'set.tab.general' : x === 'audit' ? 'set.tab.audit' : 'set.tab.logs')}
          </button>
        ))}
      </div>
      {tab === 'general' && <General />}
      {tab === 'audit' && <AuditView />}
      {tab === 'logs' && <LogsView />}
    </div>
  );
}
