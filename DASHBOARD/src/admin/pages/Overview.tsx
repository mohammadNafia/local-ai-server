import { usePoll } from '../adminApi';
import type { Page } from '../AdminApp';
import { runtimeLabel, runtimeTone, type OverviewData } from '../types';
import { bytes, duration, ms, num } from '../../shared/util';

function Stat({ label, value, sub }: { label: string; value: React.ReactNode; sub?: React.ReactNode }) {
  return (
    <div className="card stat">
      <div className="label">{label}</div>
      <div className="value">{value}</div>
      {sub && <div className="sub">{sub}</div>}
    </div>
  );
}

export function Overview({ go }: { go: (p: Page) => void }) {
  const { data: o, error } = usePoll<OverviewData>('/overview', 2000);
  if (!o) return <div className="main-inner">{error ? <div className="alert error">{error}</div> : <p className="muted">Loading…</p>}</div>;
  const rt = o.runtime;
  const ramUsed = o.system.totalRamBytes - o.system.availableRamBytes;
  const gpu = o.system.gpus[0];
  const discrete = o.hardware.gpus.find((g) => !g.isIntegrated);
  return (
    <div className="main-inner">
      <div className="page-head">
        <div>
          <h1>{o.serverName}</h1>
          <p>
            Version {o.version} · up {duration(o.uptimeSeconds)}
          </p>
        </div>
        <span className="badge ok">
          <span className="dot" /> Server online
        </span>
      </div>
      {error && <div className="alert error">{error}</div>}
      {!o.activeModelId && (
        <div className="alert info spread">
          <span>No AI model is installed yet. Choose one that fits this computer.</span>
          <button className="btn primary small" onClick={() => go('ai')}>
            Choose a model
          </button>
        </div>
      )}
      {o.engineJob?.isActive && (
        <div className="alert info">
          Installing the AI engine… {bytes(o.engineJob.doneBytes)} of {bytes(o.engineJob.totalBytes)}
        </div>
      )}
      <div className="grid">
        <Stat
          label="AI"
          value={
            <span className={'badge ' + runtimeTone[rt.state]} style={{ fontSize: 15 }}>
              <span className="dot" /> {runtimeLabel[rt.state]}
            </span>
          }
          sub={rt.lastError ? <span style={{ color: 'var(--err)' }}>{rt.lastError}</span> : `${rt.engine} ${rt.engineVersion ?? ''}`}
        />
        <Stat
          label="Active model"
          value={o.activeModelId ?? '—'}
          sub={
            rt.state === 'ready'
              ? `on ${rt.accelerator}${rt.acceleratorDevice ? ` · ${rt.acceleratorDevice}` : ''} · loaded in ${ms(rt.lastLoadMs)}`
              : o.runtimeDesired
                ? 'will load on the next question'
                : 'not running'
          }
        />
        <Stat label="Devices" value={`${o.activeDevices} paired`} sub={`${o.totalDevices - o.activeDevices} revoked`} />
        <Stat label="Requests" value={o.requestsSinceStart} sub={`since start · ${o.today.requests} today`} />
        <Stat label="Queue" value={`${o.queue.running} running · ${o.queue.waiting} waiting`} sub={`max ${o.queue.maxConcurrent} at a time`} />
        <Stat label="Speed today" value={o.today.avgTokensPerSecond != null ? `${num(o.today.avgTokensPerSecond, 1)} tok/s` : '—'} sub={`first token ${ms(o.today.avgFirstTokenMs)}`} />
        <Stat label="Processor" value={o.system.cpuPercent != null ? `${num(o.system.cpuPercent, 0)} %` : '—'} sub={`${o.hardware.logicalCores} threads`} />
        <Stat label="Memory" value={`${bytes(ramUsed)} / ${bytes(o.system.totalRamBytes)}`} sub={`${bytes(o.system.availableRamBytes)} free`} />
        <Stat
          label="Graphics"
          value={gpu ? `${num(gpu.utilizationPercent, 0)} %` : discrete ? 'detected' : 'none'}
          sub={gpu ? `${gpu.name} · ${bytes(gpu.memoryUsedBytes)} / ${bytes(gpu.memoryTotalBytes)}` : (discrete?.name ?? 'the processor runs the model')}
        />
        <Stat label="Engine memory" value={bytes(rt.processMemoryBytes)} sub={rt.processId ? `llama-server pid ${rt.processId} · 127.0.0.1 only` : 'engine not running'} />
      </div>
      <div className="grid wide" style={{ marginTop: 16 }}>
        <div className="card">
          <h3>Connect a device</h3>
          <p className="muted small">Phones and computers on the same Wi-Fi reach this server at:</p>
          <ul style={{ margin: '0 0 12px', paddingLeft: 18 }}>
            {o.urls.map((u) => (
              <li key={u} className="mono">
                {u}
              </li>
            ))}
            {o.urls.length === 0 && <li className="muted">No local network found. Connect this computer to Wi-Fi or Ethernet.</li>}
          </ul>
          {o.discoveryHost && <p className="small muted">Also advertised on the network as {o.discoveryHost}.</p>}
          <button className="btn primary" onClick={() => go('devices')}>
            Pair a device
          </button>
        </div>
        <div className="card">
          <h3>This computer</h3>
          <dl className="kv">
            <dt>Processor</dt>
            <dd>{o.hardware.cpuName}</dd>
            <dt>Instructions</dt>
            <dd>{[o.hardware.avx && 'AVX', o.hardware.avx2 && 'AVX2', o.hardware.avx512 && 'AVX-512'].filter(Boolean).join(', ') || 'none'}</dd>
            <dt>Memory</dt>
            <dd>{bytes(o.hardware.totalRamBytes)}</dd>
            <dt>Graphics</dt>
            <dd>{o.hardware.gpus.map((g) => `${g.name}${g.vramBytes ? ` (${bytes(g.vramBytes)})` : ''}${g.isIntegrated ? ' · integrated' : ''}`).join('; ') || '—'}</dd>
            <dt>Free disk</dt>
            <dd>{bytes(o.hardware.diskFreeBytes)}</dd>
            <dt>System</dt>
            <dd>
              {o.hardware.operatingSystem} · {o.hardware.architecture}
            </dd>
          </dl>
        </div>
      </div>
    </div>
  );
}
