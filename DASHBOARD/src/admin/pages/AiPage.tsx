import { useState } from 'react';
import { api, errorText, post, usePoll } from '../adminApi';
import { useConfirm } from '../Confirm';
import { runtimeLabel, runtimeTone, type Job, type ModelView, type ModelsResponse, type OverviewData } from '../types';
import { bytes, ms } from '../../shared/util';

function Progress({ job, label }: { job: Job; label: string }) {
  const pct = job.totalBytes > 0 ? Math.min(100, (job.doneBytes / job.totalBytes) * 100) : 0;
  return (
    <div>
      <div className="spread small">
        <span>{job.status === 'verifying' ? 'Verifying the file (SHA-256)…' : label}</span>
        <span className="muted">
          {pct.toFixed(0)} % · {bytes(job.doneBytes)} / {bytes(job.totalBytes)}
          {job.bytesPerSecond ? ` · ${bytes(job.bytesPerSecond)}/s` : ''}
        </span>
      </div>
      <div className="progress" role="progressbar" aria-valuenow={Math.round(pct)} aria-valuemin={0} aria-valuemax={100}>
        <div style={{ width: `${pct}%` }} />
      </div>
    </div>
  );
}

export function AiPage() {
  const { data, error, reload } = usePoll<ModelsResponse>('/models', 1500);
  const ov = usePoll<OverviewData>('/overview', 3000);
  const [busy, setBusy] = useState<string | null>(null);
  const [message, setMessage] = useState<{ tone: string; text: string } | null>(null);
  const [dialog, ask] = useConfirm();

  async function run(key: string, f: () => Promise<unknown>, success?: string) {
    setBusy(key);
    setMessage(null);
    try {
      await f();
      if (success) setMessage({ tone: 'ok', text: success });
    } catch (e) {
      setMessage({ tone: 'error', text: errorText(e) });
    } finally {
      setBusy(null);
      reload();
      ov.reload();
    }
  }

  async function install(m: ModelView) {
    const remaining = m.model.sizeBytes - m.partialBytes;
    if (
      !(await ask({
        title: `Download ${bytes(remaining)}?`,
        body: `“${m.model.displayName}” is ${bytes(m.model.sizeBytes)}. It is downloaded once, checked against its published SHA-256 fingerprint, and stored on this computer. ${
          data?.freeDiskBytes != null ? `Free disk space: ${bytes(data.freeDiskBytes)}.` : ''
        }`,
        ok: 'Download',
      }))
    )
      return;
    run(m.model.id, () => post(`/models/${m.model.id}/install`, { confirm: true }));
  }

  async function repair(m: ModelView) {
    if (!(await ask({ title: 'Repair this model?', body: `The damaged file is deleted and ${bytes(m.model.sizeBytes)} is downloaded again.`, ok: 'Repair' }))) return;
    run(m.model.id, () => post(`/models/${m.model.id}/repair`, { confirm: true }));
  }

  async function remove(m: ModelView) {
    if (!(await ask({ title: `Remove “${m.model.displayName}”?`, body: `Frees ${bytes(m.model.sizeBytes)}. You can download it again later.`, ok: 'Remove', danger: true }))) return;
    run(m.model.id, () => api(`/models/${m.model.id}`, { method: 'DELETE' }), 'Model removed.');
  }

  const rt = ov.data?.runtime;
  return (
    <div className="main-inner">
      {dialog}
      <div className="page-head">
        <div>
          <h1>AI</h1>
          <p>Choose how capable the AI should be. Everything runs on this computer.</p>
        </div>
        {rt && (
          <div className="row">
            <span className={'badge ' + runtimeTone[rt.state]}>
              <span className="dot" /> {runtimeLabel[rt.state]}
              {rt.state === 'ready' && rt.loadedModelId ? ` · ${rt.loadedModelId} on ${rt.accelerator}` : ''}
            </span>
            {rt.state === 'ready' || rt.state === 'starting' ? (
              <button className="btn" disabled={!!busy} onClick={() => run('runtime', () => post('/runtime/stop'), 'The AI was stopped.')}>
                Stop AI
              </button>
            ) : (
              <button className="btn primary" disabled={!!busy || !ov.data?.activeModelId} onClick={() => run('runtime', () => post('/runtime/start'), 'The AI is running.')}>
                {busy === 'runtime' ? 'Starting…' : 'Start AI'}
              </button>
            )}
          </div>
        )}
      </div>
      {error && <div className="alert error">{error}</div>}
      {message && <div className={'alert ' + message.tone}>{message.text}</div>}
      {rt?.state === 'error' && rt.lastError && <div className="alert error">The AI engine reported {rt.lastError}. Try Start AI again.</div>}
      {data?.engine?.isActive && <Progress job={data.engine} label="Installing the AI engine (llama.cpp)…" />}
      {data?.engine?.status === 'failed' && <div className="alert error">{data.engine.errorMessage}</div>}
      {!data ? (
        <p className="muted">Loading…</p>
      ) : (
        <>
          <div className="grid wide">
            {data.models.map((m) => {
              const recommended = m.model.id === data.recommendedModelId;
              const job = m.job;
              const active = job?.isActive;
              return (
                <div key={m.model.id} className={'card model-card' + (recommended ? ' recommended' : '')}>
                  <div className="spread">
                    <h2 style={{ margin: 0 }}>{m.model.displayName}</h2>
                    <div className="row">
                      {recommended && <span className="badge accent">Recommended for this computer</span>}
                      {m.fit?.suitability === 'tooLarge' && <span className="badge err">Too large</span>}
                      {m.fit?.suitability === 'possible' && !recommended && <span className="badge warn">May be slow</span>}
                    </div>
                  </div>
                  <p style={{ margin: 0 }}>{m.model.description}</p>
                  <div className="size">
                    {bytes(m.model.sizeBytes)} download · {m.fit?.reason}
                  </div>
                  <div className="row">
                    {m.state === 'installed' && <span className="badge ok">Installed</span>}
                    {m.state === 'corrupt' && <span className="badge err">Damaged — verification failed</span>}
                    {m.state === 'partial' && !active && <span className="badge warn">Download paused at {bytes(m.partialBytes)}</span>}
                    {m.active && <span className="badge accent">Active</span>}
                    {m.loaded && <span className="badge ok">In memory</span>}
                  </div>
                  {active && job && <Progress job={job} label="Downloading…" />}
                  {job?.status === 'failed' && <div className="alert error">{job.errorMessage}</div>}
                  {job?.status === 'cancelled' && <div className="alert warn">Download cancelled.</div>}
                  <div className="row">
                    {active ? (
                      <button className="btn" onClick={() => run(m.model.id, () => post(`/models/${m.model.id}/cancel`), 'Download cancelled.')}>
                        Cancel download
                      </button>
                    ) : m.state === 'installed' ? (
                      <>
                        {!m.active || !m.loaded ? (
                          <button className="btn primary" disabled={!!busy} onClick={() => run(m.model.id, () => post(`/models/${m.model.id}/select`, { start: true }), `${m.model.displayName} is now active.`)}>
                            {busy === m.model.id ? 'Loading…' : 'Use this model'}
                          </button>
                        ) : null}
                        <button className="btn" disabled={!!busy} onClick={() => run('v' + m.model.id, async () => {
                          const r = await post<{ ok: boolean }>(`/models/${m.model.id}/verify`);
                          if (!r.ok) throw new Error('Model verification failed. Repair the download?');
                        }, 'The file matches its published SHA-256.')}>
                          {busy === 'v' + m.model.id ? 'Verifying…' : 'Verify'}
                        </button>
                        <button className="btn ghost" disabled={!!busy} onClick={() => remove(m)}>
                          Remove
                        </button>
                      </>
                    ) : m.state === 'corrupt' ? (
                      <>
                        <button className="btn primary" disabled={!!busy} onClick={() => repair(m)}>
                          Repair download
                        </button>
                        <button className="btn ghost" disabled={!!busy} onClick={() => remove(m)}>
                          Remove
                        </button>
                      </>
                    ) : (
                      <button className="btn primary" disabled={!!busy || m.fit?.suitability === 'tooLarge'} onClick={() => install(m)}>
                        {m.state === 'partial' ? 'Resume download' : `Download ${bytes(m.model.sizeBytes)}`}
                      </button>
                    )}
                  </div>
                  <details>
                    <summary>Advanced</summary>
                    <dl className="kv">
                      <dt>Model</dt>
                      <dd>
                        {m.model.family} {m.model.parameters}
                      </dd>
                      <dt>Quantization</dt>
                      <dd>{m.model.quantization}</dd>
                      <dt>Context</dt>
                      <dd>{m.model.contextLength.toLocaleString()} tokens</dd>
                      <dt>Memory</dt>
                      <dd>
                        min {bytes(m.model.minRamBytes)} · recommended {bytes(m.model.recommendedRamBytes)}
                      </dd>
                      <dt>File</dt>
                      <dd className="mono">{m.model.fileName}</dd>
                      <dt>SHA-256</dt>
                      <dd className="mono">{m.model.sha256}</dd>
                      <dt>Source</dt>
                      <dd className="mono">{m.model.downloadUrl}</dd>
                      <dt>License</dt>
                      <dd>{m.model.license}</dd>
                    </dl>
                  </details>
                </div>
              );
            })}
          </div>
          <div className="card" style={{ marginTop: 16 }}>
            <h3>Hardware check</h3>
            <ul style={{ margin: '4px 0 0', paddingLeft: 18 }}>
              {data.notes.map((n) => (
                <li key={n}>{n}</li>
              ))}
            </ul>
            <details>
              <summary>Advanced</summary>
              <dl className="kv">
                <dt>Hardware class</dt>
                <dd>{data.hardwareClass}</dd>
                <dt>Models folder</dt>
                <dd className="mono">{data.modelsDirectory}</dd>
                <dt>Free disk</dt>
                <dd>{bytes(data.freeDiskBytes)}</dd>
                {rt && (
                  <>
                    <dt>Engine</dt>
                    <dd>
                      {rt.engine} {rt.engineVersion} · {rt.engineInstalled ? 'installed' : 'not installed'}
                    </dd>
                    <dt>Last load</dt>
                    <dd>{ms(rt.lastLoadMs)}</dd>
                    <dt>Automatic restarts</dt>
                    <dd>{rt.restarts}</dd>
                    <dt>Engine address</dt>
                    <dd className="mono">{rt.loopbackPort ? `127.0.0.1:${rt.loopbackPort} (not reachable from the network)` : '—'}</dd>
                  </>
                )}
              </dl>
            </details>
          </div>
        </>
      )}
    </div>
  );
}
