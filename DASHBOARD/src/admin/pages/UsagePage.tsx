import { useState } from 'react';
import { usePoll } from '../adminApi';
import type { DeviceDto, UsageSummary } from '../types';
import { ms, num } from '../../shared/util';

type UsageRecord = {
  requestId: string;
  deviceId: string;
  modelId: string;
  source: string;
  startedAt: string;
  queuedMs: number;
  loadMs: number | null;
  firstTokenMs: number | null;
  totalMs: number;
  promptTokens: number | null;
  completionTokens: number | null;
  tokensPerSecond: number | null;
  status: string;
};
type UsageResponse = { since: string; summary: UsageSummary; recent: UsageRecord[] };

/** Hand-drawn SVG bar chart of requests per hour (no chart library). */
function HourlyChart({ buckets, hours }: { buckets: UsageSummary['hourly']; hours: number }) {
  const n = Math.min(hours, 48);
  const now = new Date();
  now.setMinutes(0, 0, 0);
  const slots = Array.from({ length: n }, (_, i) => {
    const start = new Date(now.getTime() - (n - 1 - i) * 3600_000);
    const b = buckets.find((x) => Math.abs(new Date(x.start).getTime() - start.getTime()) < 60_000);
    return { start, requests: b?.requests ?? 0 };
  });
  const max = Math.max(1, ...slots.map((s) => s.requests));
  const W = 720;
  const H = 160;
  const pad = 22;
  const bw = (W - pad) / n;
  return (
    <svg className="chart" viewBox={`0 0 ${W} ${H}`} role="img" aria-label="Requests per hour">
      <line className="axis" x1={pad} y1={H - 18} x2={W} y2={H - 18} />
      <text x={0} y={12}>{max}</text>
      <text x={0} y={H - 20}>0</text>
      {slots.map((s, i) => {
        const h = ((H - 30) * s.requests) / max;
        return (
          <g key={i}>
            <rect className="bar" x={pad + i * bw + 1} y={H - 18 - h} width={Math.max(1, bw - 2)} height={h} rx={2}>
              <title>{`${s.start.getHours()}:00 — ${s.requests} requests`}</title>
            </rect>
            {i % Math.ceil(n / 8) === 0 && (
              <text x={pad + i * bw} y={H - 4}>
                {String(s.start.getHours()).padStart(2, '0')}:00
              </text>
            )}
          </g>
        );
      })}
    </svg>
  );
}

export function UsagePage() {
  const [hours, setHours] = useState(24);
  const { data, error } = usePoll<UsageResponse>(`/usage?hours=${hours}`, 5000);
  const devices = usePoll<DeviceDto[]>('/devices', 0);
  const name = (id: string) => (id === 'host' ? 'This computer' : (devices.data?.find((d) => d.id === id)?.displayName ?? id));
  const s = data?.summary;
  return (
    <div className="main-inner stack">
      <div className="page-head" style={{ marginBottom: 0 }}>
        <div>
          <h1>Usage</h1>
          <p>Measured on every request: waiting time, time to first token, total time and generation speed.</p>
        </div>
        <select value={hours} onChange={(e) => setHours(Number(e.target.value))} style={{ width: 'auto' }} aria-label="Period">
          <option value={1}>Last hour</option>
          <option value={24}>Last 24 hours</option>
          <option value={168}>Last 7 days</option>
        </select>
      </div>
      {error && <div className="alert error">{error}</div>}
      {s && (
        <>
          <div className="grid">
            <div className="card stat"><div className="label">Requests</div><div className="value">{s.requests}</div><div className="sub">{s.errors} errors · {s.cancelled} stopped</div></div>
            <div className="card stat"><div className="label">Tokens generated</div><div className="value">{s.completionTokens.toLocaleString()}</div><div className="sub">{s.promptTokens.toLocaleString()} prompt tokens</div></div>
            <div className="card stat"><div className="label">Time to first token</div><div className="value">{ms(s.avgFirstTokenMs)}</div><div className="sub">average</div></div>
            <div className="card stat"><div className="label">Full response</div><div className="value">{ms(s.avgTotalMs)}</div><div className="sub">p95 {ms(s.p95TotalMs)}</div></div>
            <div className="card stat"><div className="label">Speed</div><div className="value">{num(s.avgTokensPerSecond, 1)}</div><div className="sub">tokens per second</div></div>
            <div className="card stat"><div className="label">Waiting in line</div><div className="value">{ms(s.avgQueuedMs)}</div><div className="sub">average queue time</div></div>
          </div>
          <div className="card">
            <h3>Requests per hour</h3>
            <HourlyChart buckets={s.hourly} hours={hours} />
          </div>
          <div className="grid wide">
            {[
              ['By model', s.byModel, (k: string) => k],
              ['By device', s.byDevice, name],
            ].map(([title, rows, label]) => (
              <div className="card" key={title as string}>
                <h3>{title as string}</h3>
                {(rows as UsageSummary['byModel']).length === 0 ? (
                  <p className="muted">No requests yet.</p>
                ) : (
                  <table>
                    <thead><tr><th>Name</th><th>Requests</th><th>Tokens</th><th>Avg time</th></tr></thead>
                    <tbody>
                      {(rows as UsageSummary['byModel']).map((r) => (
                        <tr key={r.key}><td>{(label as (k: string) => string)(r.key)}</td><td>{r.requests}</td><td>{r.completionTokens}</td><td>{ms(r.avgTotalMs)}</td></tr>
                      ))}
                    </tbody>
                  </table>
                )}
              </div>
            ))}
          </div>
          <div className="card">
            <h3>Recent requests</h3>
            <div className="table-wrap">
              <table>
                <thead>
                  <tr><th>Time</th><th>Device</th><th>Source</th><th>Model</th><th>Status</th><th>Queued</th><th>Load</th><th>First token</th><th>Total</th><th>Tokens</th><th>Tok/s</th></tr>
                </thead>
                <tbody>
                  {data!.recent.map((r) => (
                    <tr key={r.requestId}>
                      <td>{new Date(r.startedAt).toLocaleTimeString()}</td>
                      <td>{name(r.deviceId)}</td>
                      <td>{r.source}</td>
                      <td>{r.modelId}</td>
                      <td>{r.status === 'ok' ? <span className="badge ok">ok</span> : <span className={'badge ' + (r.status === 'cancelled' ? 'warn' : 'err')}>{r.status}</span>}</td>
                      <td>{ms(r.queuedMs)}</td>
                      <td>{ms(r.loadMs)}</td>
                      <td>{ms(r.firstTokenMs)}</td>
                      <td>{ms(r.totalMs)}</td>
                      <td>{r.completionTokens ?? '—'}</td>
                      <td>{num(r.tokensPerSecond, 1)}</td>
                    </tr>
                  ))}
                  {data!.recent.length === 0 && (
                    <tr><td colSpan={11} className="muted">No requests yet.</td></tr>
                  )}
                </tbody>
              </table>
            </div>
          </div>
        </>
      )}
    </div>
  );
}
