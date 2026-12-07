import { usePoll } from '../adminApi';
import type { Page } from '../AdminApp';
import { useI18n, type Key } from '../../shared/i18n';
import { runtimeTone, type LocalModelsResponse, type OverviewData } from '../types';
import { ArrowRight, Check } from '../../shared/icons';

function Stat({ label, value, sub }: { label: string; value: React.ReactNode; sub?: React.ReactNode }) {
  return (
    <div className="card stat">
      <div className="label">{label}</div>
      <div className="value">{value}</div>
      {sub && <div className="sub">{sub}</div>}
    </div>
  );
}

/** Three steps for a new host: choose a model, download it, chat. Each step shows whether it is done. */
function GetStarted({ o, go }: { o: OverviewData; go: (p: Page, hash?: string) => void }) {
  const { t } = useI18n();
  const local = usePoll<LocalModelsResponse>('/local-models', 0);
  const found = local.data?.scan.models.filter((m) => m.usableHere && !m.registeredModelId).length ?? 0;
  const hasModel = !!o.activeModelId;
  const ready = o.runtime.state === 'ready';
  const steps: { k: Key; d: Key; done: boolean }[] = [
    { k: 'ov.start.1', d: 'ov.start.1d', done: hasModel },
    { k: 'ov.start.2', d: 'ov.start.2d', done: hasModel },
    { k: 'ov.start.3', d: 'ov.start.3d', done: ready && o.requestsSinceStart > 0 },
  ];
  const current = steps.findIndex((s) => !s.done);
  return (
    <section className="hero" aria-labelledby="hero-title">
      <h1 id="hero-title">{t('ov.hello', { name: o.serverName })}</h1>
      <p>{t('ov.sub')}</p>
      {current !== -1 && (
        <>
          <div className="steps">
            {steps.map((s, i) => (
              <div key={s.k} className={'step' + (s.done ? ' done' : i === current ? ' current' : '')}>
                <span className="step-num" aria-hidden>
                  {s.done ? <Check weight="bold" /> : i + 1}
                </span>
                <div>
                  <h3>
                    {t(s.k)}
                    {s.done && <span className="sr-only"> ({t('ov.done')})</span>}
                  </h3>
                  <p>{t(s.d)}</p>
                </div>
              </div>
            ))}
          </div>
          <div className="row">
            {!hasModel ? (
              <button className="btn primary big" onClick={() => go('models')}>
                {t('ov.start.cta')} <ArrowRight weight="bold" className="fwd" />
              </button>
            ) : (
              <button className="btn primary big" onClick={() => go('chat')}>
                {t('ov.chatNow')} <ArrowRight weight="bold" className="fwd" />
              </button>
            )}
            <button className="btn" onClick={() => go('devices')}>
              {t('ov.pair')}
            </button>
          </div>
          {!hasModel && found > 0 && (
            <p className="small" style={{ marginTop: 12 }}>
              {t('ov.start.found', { n: found })}{' '}
              <a
                href="/admin/models#local"
                onClick={(e) => {
                  e.preventDefault();
                  go('models', '#local');
                }}
              >
                {t('ov.start.foundCta')}
              </a>
            </p>
          )}
        </>
      )}
      {current === -1 && (
        <div className="row">
          <button className="btn primary" onClick={() => go('chat')}>
            {t('ov.chatNow')}
          </button>
          <button className="btn" onClick={() => go('devices')}>
            {t('ov.pair')}
          </button>
        </div>
      )}
    </section>
  );
}

export function Overview({ go }: { go: (p: Page, hash?: string) => void }) {
  const { t, bytes, duration, ms, num } = useI18n();
  const { data: o, error } = usePoll<OverviewData>('/overview', 2000);
  if (!o)
    return (
      <div className="main-inner">
        {error ? <div className="alert error">{error}</div> : <div className="skeleton" style={{ minHeight: 220 }} aria-label={t('common.loading')} />}
      </div>
    );
  const rt = o.runtime;
  const ramUsed = o.system.totalRamBytes - o.system.availableRamBytes;
  const gpu = o.system.gpus[0];
  const discrete = o.hardware.gpus.find((g) => !g.isIntegrated);
  return (
    <div className="main-inner">
      <div className="spread" style={{ marginBottom: 12 }}>
        <span className="badge ok">
          <span className="dot" /> {t('ov.online')}
        </span>
        <span className="small muted">{t('ov.version', { v: o.version, up: duration(o.uptimeSeconds) })}</span>
      </div>
      <GetStarted o={o} go={go} />
      {error && <div className="alert error">{error}</div>}
      {o.engineJob?.isActive && (
        <div className="alert info">{t('ov.engineInstall', { done: bytes(o.engineJob.doneBytes), total: bytes(o.engineJob.totalBytes) })}</div>
      )}
      <div className="grid">
        <Stat
          label={t('ov.ai')}
          value={
            <span className={'badge ' + runtimeTone[rt.state]} style={{ fontSize: 15 }}>
              <span className="dot" /> {t(('runtime.' + rt.state) as Key)}
            </span>
          }
          sub={rt.lastError ? <span style={{ color: 'var(--err)' }}>{rt.lastError}</span> : <bdi>{`${rt.engine} ${rt.engineVersion ?? ''}`}</bdi>}
        />
        <Stat
          label={t('ov.activeModel')}
          value={<bdi>{o.activeModelId ?? '—'}</bdi>}
          sub={
            rt.state === 'ready'
              ? t('ov.loadedIn', { acc: `${rt.accelerator ?? ''}${rt.acceleratorDevice ? ` · ${rt.acceleratorDevice}` : ''}`, ms: ms(rt.lastLoadMs) })
              : o.runtimeDesired
                ? t('ov.willLoad')
                : t('ov.notRunning')
          }
        />
        <Stat label={t('ov.devices')} value={t('ov.paired', { n: o.activeDevices })} sub={t('ov.revoked', { n: o.totalDevices - o.activeDevices })} />
        <Stat label={t('ov.requests')} value={num(o.requestsSinceStart)} sub={t('ov.requestsSub', { n: o.today.requests })} />
        <Stat label={t('ov.queue')} value={t('ov.queueValue', { r: o.queue.running, w: o.queue.waiting })} sub={t('ov.queueSub', { n: o.queue.maxConcurrent })} />
        <Stat
          label={t('ov.speed')}
          value={o.today.avgTokensPerSecond != null ? t('ov.tokPerSec', { n: num(o.today.avgTokensPerSecond, 1) }) : '—'}
          sub={t('ov.speedSub', { ms: ms(o.today.avgFirstTokenMs) })}
        />
        <Stat label={t('ov.cpu')} value={o.system.cpuPercent != null ? `${num(o.system.cpuPercent)}%` : '—'} sub={t('ov.threads', { n: o.hardware.logicalCores })} />
        <Stat label={t('ov.memory')} value={`${bytes(ramUsed)} / ${bytes(o.system.totalRamBytes)}`} sub={t('ov.free', { n: bytes(o.system.availableRamBytes) })} />
        <Stat
          label={t('ov.graphics')}
          value={gpu ? `${num(gpu.utilizationPercent)}%` : discrete ? t('ov.detected') : t('ov.noGpu')}
          sub={gpu ? <bdi>{`${gpu.name} · ${bytes(gpu.memoryUsedBytes)} / ${bytes(gpu.memoryTotalBytes)}`}</bdi> : discrete ? <bdi>{discrete.name}</bdi> : t('ov.cpuRuns')}
        />
        <Stat label={t('ov.engineMem')} value={bytes(rt.processMemoryBytes)} sub={rt.processId ? t('ov.engineProc', { pid: rt.processId }) : t('ov.engineOff')} />
      </div>
      <div className="grid wide" style={{ marginTop: 16 }}>
        <div className="card tint-mint">
          <h3>{t('ov.connect')}</h3>
          <p className="muted small">{t('ov.connectSub')}</p>
          <ul style={{ margin: '0 0 12px', paddingInlineStart: 18 }}>
            {o.urls.map((u) => (
              <li key={u} className="mono">
                {u}
              </li>
            ))}
            {o.urls.length === 0 && <li className="muted">{t('ov.noNetwork')}</li>}
          </ul>
          {o.discoveryHost && <p className="small muted">{t('ov.advertised', { host: o.discoveryHost })}</p>}
          <button className="btn primary" onClick={() => go('devices')}>
            {t('ov.pair')}
          </button>
        </div>
        <div className="card">
          <h3>{t('ov.thisPc')}</h3>
          <dl className="kv">
            <dt>{t('ov.cpu')}</dt>
            <dd><bdi>{o.hardware.cpuName}</bdi></dd>
            <dt>{t('ov.instructions')}</dt>
            <dd>{[o.hardware.avx && 'AVX', o.hardware.avx2 && 'AVX2', o.hardware.avx512 && 'AVX-512'].filter(Boolean).join(', ') || t('common.none')}</dd>
            <dt>{t('ov.memory')}</dt>
            <dd>{bytes(o.hardware.totalRamBytes)}</dd>
            <dt>{t('ov.graphics')}</dt>
            <dd>
              <bdi>
                {o.hardware.gpus.map((g) => `${g.name}${g.vramBytes ? ` (${bytes(g.vramBytes)})` : ''}${g.isIntegrated ? ` · ${t('ov.integrated')}` : ''}`).join('; ') || '—'}
              </bdi>
            </dd>
            <dt>{t('ov.freeDisk')}</dt>
            <dd>{bytes(o.hardware.diskFreeBytes)}</dd>
            <dt>{t('ov.system')}</dt>
            <dd>
              <bdi>
                {o.hardware.operatingSystem} · {o.hardware.architecture}
              </bdi>
            </dd>
          </dl>
        </div>
      </div>
    </div>
  );
}
