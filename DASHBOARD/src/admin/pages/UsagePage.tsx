import { useState } from 'react';
import { usePoll } from '../adminApi';
import type { DeviceDto, UsageSummary } from '../types';
import { useI18n } from '../../shared/i18n';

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
  const { t } = useI18n();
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
    <svg className="chart" viewBox={`0 0 ${W} ${H}`} role="img" aria-label={t('use.perHourAria')}>
      <line className="axis" x1={pad} y1={H - 18} x2={W} y2={H - 18} />
      <text x={0} y={12}>{max}</text>
      <text x={0} y={H - 20}>0</text>
      {slots.map((s, i) => {
        const h = ((H - 30) * s.requests) / max;
        return (
          <g key={i}>
            <rect className="bar" x={pad + i * bw + 1} y={H - 18 - h} width={Math.max(1, bw - 2)} height={h} rx={2}>
              <title>{t('use.hourTip', { h: s.start.getHours(), n: s.requests })}</title>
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
  const { t, ms, num, dateTime } = useI18n();
  const [hours, setHours] = useState(24);
  const { data, error } = usePoll<UsageResponse>(`/usage?hours=${hours}`, 5000);
  const devices = usePoll<DeviceDto[]>('/devices', 0);
  const name = (id: string) => (id === 'host' ? t('use.thisPc') : (devices.data?.find((d) => d.id === id)?.displayName ?? id));
  const s = data?.summary;
  return (
    <div className="main-inner stack">
      <div className="page-head" style={{ marginBottom: 0 }}>
        <div>
          <h1>{t('use.title')}</h1>
          <p>{t('use.sub')}</p>
        </div>
        <select value={hours} onChange={(e) => setHours(Number(e.target.value))} style={{ width: 'auto' }} aria-label={t('use.period')}>
          <option value={1}>{t('use.1h')}</option>
          <option value={24}>{t('use.24h')}</option>
          <option value={168}>{t('use.7d')}</option>
        </select>
      </div>
      {error && <div className="alert error">{error}</div>}
      {s && (
        <>
          <div className="grid">
            <div className="card stat"><div className="label">{t('use.requests')}</div><div className="value">{num(s.requests)}</div><div className="sub">{t('use.requestsSub', { e: s.errors, c: s.cancelled })}</div></div>
            <div className="card stat"><div className="label">{t('use.tokens')}</div><div className="value">{num(s.completionTokens)}</div><div className="sub">{t('use.tokensSub', { n: num(s.promptTokens) })}</div></div>
            <div className="card stat"><div className="label">{t('use.first')}</div><div className="value">{ms(s.avgFirstTokenMs)}</div><div className="sub">{t('use.avg')}</div></div>
            <div className="card stat"><div className="label">{t('use.full')}</div><div className="value">{ms(s.avgTotalMs)}</div><div className="sub">{t('use.p95', { v: ms(s.p95TotalMs) })}</div></div>
            <div className="card stat"><div className="label">{t('use.speed')}</div><div className="value">{num(s.avgTokensPerSecond, 1)}</div><div className="sub">{t('use.speedSub')}</div></div>
            <div className="card stat"><div className="label">{t('use.queue')}</div><div className="value">{ms(s.avgQueuedMs)}</div><div className="sub">{t('use.queueSub')}</div></div>
          </div>
          <div className="card">
            <h3>{t('use.perHour')}</h3>
            <HourlyChart buckets={s.hourly} hours={hours} />
          </div>
          <div className="grid wide">
            {[
              [t('use.byModel'), s.byModel, (k: string) => k],
              [t('use.byDevice'), s.byDevice, name],
            ].map(([title, rows, label]) => (
              <div className="card" key={title as string}>
                <h3>{title as string}</h3>
                {(rows as UsageSummary['byModel']).length === 0 ? (
                  <p className="muted">{t('use.none')}</p>
                ) : (
                  <table>
                    <thead><tr><th>{t('use.col.name')}</th><th>{t('use.col.requests')}</th><th>{t('use.col.tokens')}</th><th>{t('use.col.avg')}</th></tr></thead>
                    <tbody>
                      {(rows as UsageSummary['byModel']).map((r) => (
                        <tr key={r.key}><td><bdi>{(label as (k: string) => string)(r.key)}</bdi></td><td>{r.requests}</td><td>{r.completionTokens}</td><td>{ms(r.avgTotalMs)}</td></tr>
                      ))}
                    </tbody>
                  </table>
                )}
              </div>
            ))}
          </div>
          <div className="card">
            <h3>{t('use.recent')}</h3>
            <div className="table-wrap">
              <table>
                <thead>
                  <tr><th>{t('use.col.time')}</th><th>{t('use.col.device')}</th><th>{t('use.col.source')}</th><th>{t('use.col.model')}</th><th>{t('use.col.status')}</th><th>{t('use.col.queued')}</th><th>{t('use.col.load')}</th><th>{t('use.col.first')}</th><th>{t('use.col.total')}</th><th>{t('use.col.tokensShort')}</th><th>{t('use.col.tps')}</th></tr>
                </thead>
                <tbody>
                  {data!.recent.map((r) => (
                    <tr key={r.requestId}>
                      <td>{dateTime(r.startedAt, true)}</td>
                      <td><bdi>{name(r.deviceId)}</bdi></td>
                      <td>{r.source}</td>
                      <td><bdi>{r.modelId}</bdi></td>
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
                    <tr><td colSpan={11} className="muted">{t('use.none')}</td></tr>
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
