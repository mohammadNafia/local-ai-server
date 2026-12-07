import { useEffect, useRef } from 'react';
import { codeMessage } from '../../shared/errors';
import { useI18n, type I18n, type Key } from '../../shared/i18n';
import type { Job, ModelDef, ModelView, ModelsResponse } from '../types';
import {
  diskNeeded,
  etaSeconds,
  fitExplanation,
  fitKey,
  limitations,
  modelDescription,
  modelName,
  providerOf,
  strengths,
  usesOf,
} from './modelLogic';
import type { useModels } from './useModels';
import * as I from '../../shared/icons';

type Ask = (a: { title: string; body?: string; ok: string; danger?: boolean }) => Promise<boolean>;
type Models = ReturnType<typeof useModels>;

export const USE_ICON: Record<string, I.IconType> = { chat: I.ChatCircleText, coding: I.Code, fast: I.Lightning, writing: I.PencilSimpleLine, reasoning: I.Lightbulb };

export function UseTags({ m }: { m: ModelDef }) {
  const { t } = useI18n();
  return (
    <div className="row" style={{ gap: 6 }}>
      {usesOf(m).map((u) => (
        <span key={u} className="tag">
          {t(('use.' + u) as Key)}
        </span>
      ))}
    </div>
  );
}

/** Real progress from the server: bytes, percent, speed and time left. Nothing is simulated. */
export function Progress({ job, label }: { job: Job; label?: string }) {
  const { t, bytes, num, duration } = useI18n();
  const pct = job.totalBytes > 0 ? Math.min(100, (job.doneBytes / job.totalBytes) * 100) : 0;
  const verifying = job.status === 'verifying';
  const eta = etaSeconds(job.doneBytes, job.totalBytes, job.bytesPerSecond);
  const text = verifying ? t('models.verifyingFile') : job.status === 'queued' ? t('models.queued') : (label ?? t('models.downloading'));
  return (
    <div className="dl-box" aria-live="polite">
      <div className="spread small">
        <strong>{text}</strong>
        <span className="muted">
          {num(pct)}% · {bytes(job.doneBytes)} / {bytes(job.totalBytes)}
        </span>
      </div>
      <div
        className={'progress' + (verifying ? ' verifying' : '')}
        role="progressbar"
        aria-label={text}
        aria-valuenow={Math.round(pct)}
        aria-valuemin={0}
        aria-valuemax={100}
      >
        <div style={{ width: `${pct}%` }} />
      </div>
      {!verifying && (job.bytesPerSecond || eta) ? (
        <div className="small muted">
          {job.bytesPerSecond ? t('models.speed', { n: bytes(job.bytesPerSecond) }) : ''}
          {eta ? ' · ' + t('models.eta', { t: duration(eta) }) : ''}
        </div>
      ) : null}
    </div>
  );
}

export function FitLine({ view }: { view: ModelView }) {
  const i18n = useI18n();
  if (!view.fit) return null;
  return (
    <div className={'fit-line ' + view.fit.suitability}>
      <span className="dot" aria-hidden />
      <span>
        <strong>{i18n.t(fitKey[view.fit.suitability])}</strong> · {fitExplanation(i18n, view.fit, view.model)}
      </span>
    </div>
  );
}

function StateBadges({ v }: { v: ModelView }) {
  const { t, bytes } = useI18n();
  const ext = v.model.isExternal;
  const active = v.job?.isActive;
  return (
    <div className="row" style={{ gap: 6 }}>
      {v.active && <span className="badge solid">{t('models.active')}</span>}
      {v.loaded && (
        <span className="badge ok">
          <span className="dot" /> {t('models.inMemory')}
        </span>
      )}
      {v.state === 'installed' && !v.active && <span className="badge ok">{t('models.installed')}</span>}
      {v.state === 'corrupt' && <span className="badge err">{t(ext ? 'models.changed' : 'models.corrupt')}</span>}
      {v.state === 'notInstalled' && ext && <span className="badge err">{t('models.missing')}</span>}
      {v.state === 'partial' && !active && <span className="badge warn">{t('models.paused', { n: bytes(v.partialBytes) })}</span>}
      {v.model.origin !== 'catalog' && <span className="badge lav">{t(('det.origin.' + v.model.origin) as Key)}</span>}
    </div>
  );
}

/** Asks before a download, with the size, the space it needs and the space that is free; refuses when the disk is too full. */
export async function confirmDownload(i18n: I18n, ask: Ask, v: ModelView, data: ModelsResponse, models: Models) {
  const { t, bytes, lang } = i18n;
  const need = diskNeeded(v, data.headroomBytes ?? 0);
  const free = data.freeDiskBytes;
  if (free != null && free < need) {
    models.setNotice({ tone: 'error', key: 'models.confirmDl.low', vars: { need: bytes(need), free: bytes(free) } });
    return;
  }
  const remaining = v.model.sizeBytes - v.partialBytes;
  const ok = await ask({
    title: t('models.confirmDl.title', { size: bytes(remaining) }),
    body: t('models.confirmDl.body', { name: modelName(v.model, lang), size: bytes(v.model.sizeBytes), need: bytes(need), free: bytes(free) }),
    ok: t('models.confirmDl.ok'),
  });
  if (ok) models.actions.install(v.model.id);
}

export function ModelActions({ v, data, models, ask, onDetails }: { v: ModelView; data: ModelsResponse; models: Models; ask: Ask; onDetails?: () => void }) {
  const i18n = useI18n();
  const { t, bytes, lang } = i18n;
  const { busy, actions } = models;
  const m = v.model;
  const name = modelName(m, lang);
  const job = v.job;
  const downloading = job?.isActive;
  const ext = m.isExternal;

  const remove = async () => {
    const ok = ext
      ? await ask({ title: t('models.confirmForget.title', { name }), body: t('models.confirmForget.body'), ok: t('models.removeLocal') })
      : await ask({ title: t('models.confirmRemove.title', { name }), body: t('models.confirmRemove.body', { size: bytes(m.sizeBytes) }), ok: t('common.remove'), danger: true });
    if (ok) actions.remove(m.id, ext);
  };
  const repair = async () => {
    if (await ask({ title: t('models.confirmRepair.title'), body: t('models.confirmRepair.body', { size: bytes(m.sizeBytes) }), ok: t('models.repair') }))
      actions.repair(m.id);
  };

  return (
    <div className="row actions">
      {downloading ? (
        <>
          {job?.status === 'downloading' && (
            <button className="btn" disabled={busy === m.id} onClick={() => actions.pause(m.id)}>
              <I.Pause weight="fill" /> {t('models.pause')}
            </button>
          )}
          <button className="btn ghost" disabled={busy === m.id} onClick={() => actions.cancel(m.id)}>
            {t('models.cancelDl')}
          </button>
        </>
      ) : v.state === 'installed' ? (
        <>
          {v.active && v.loaded ? (
            <span className="badge ok"><I.Check weight="bold" /> {t('models.inUse')}</span>
          ) : (
            <button className="btn primary" disabled={!!busy} onClick={() => actions.select(m.id, name)}>
              {busy === m.id ? t('models.using') : t('models.use')}
            </button>
          )}
          <button className="btn quiet small" disabled={!!busy} onClick={() => actions.verify(m.id)}>
            {busy === 'verify:' + m.id ? t('models.verifying') : t('models.verify')}
          </button>
          <button className="btn ghost small" disabled={!!busy} onClick={remove}>
            {ext ? t('models.removeLocal') : t('common.remove')}
          </button>
        </>
      ) : ext ? (
        <button className="btn ghost small" disabled={!!busy} onClick={remove}>
          {t('models.removeLocal')}
        </button>
      ) : v.state === 'corrupt' ? (
        <>
          <button className="btn primary" disabled={!!busy} onClick={repair}>
            {t('models.repair')}
          </button>
          <button className="btn ghost small" disabled={!!busy} onClick={remove}>
            {t('common.remove')}
          </button>
        </>
      ) : v.state === 'partial' ? (
        <>
          <button className="btn primary" disabled={!!busy} onClick={() => confirmDownload(i18n, ask, v, data, models)}>
            <I.Play weight="fill" /> {t('models.resume')}
          </button>
          <button className="btn ghost small" disabled={!!busy} onClick={() => actions.cancel(m.id)}>
            {t('models.cancelDl')}
          </button>
        </>
      ) : (
        <button
          className="btn primary"
          disabled={!!busy || v.fit?.suitability === 'tooLarge'}
          onClick={() => confirmDownload(i18n, ask, v, data, models)}
        >
          <I.DownloadSimple weight="bold" /> {t('models.download', { size: bytes(m.sizeBytes) })}
        </button>
      )}
      {onDetails && (
        <button className="btn ghost small" onClick={onDetails}>
          {t('common.details')}
        </button>
      )}
    </div>
  );
}

export function ModelCard(props: { v: ModelView; data: ModelsResponse; models: Models; ask: Ask; recommended?: boolean; onDetails: () => void }) {
  const { t, bytes, lang } = useI18n();
  const { v, recommended } = props;
  const m = v.model;
  const job = v.job;
  return (
    <article className={'card model-card' + (v.active ? ' active-model' : recommended ? ' recommended' : '')} aria-label={modelName(m, lang)}>
      <div className="spread" style={{ alignItems: 'flex-start' }}>
        <div>
          <h3 className="model-name">
            <bdi>{modelName(m, lang)}</bdi>
          </h3>
          <div className="model-meta">
            <span>
              <bdi>{providerOf(m)}</bdi>
            </span>
            <span>{bytes(m.sizeBytes)}</span>
            {m.details?.arabic && (
              <span>
                {t('det.arabic')}: {t(('det.arabic.' + m.details.arabic) as Key)}
              </span>
            )}
          </div>
        </div>
        {recommended && <span className="badge accent"><I.Star weight="fill" /> {t('models.recommendedBadge')}</span>}
      </div>
      <UseTags m={m} />
      {modelDescription(m, lang) && <p className="desc">{modelDescription(m, lang)}</p>}
      <FitLine view={v} />
      {m.details?.estimated && <div className="small muted">{t('models.estimated')}</div>}
      <StateBadges v={v} />
      {job?.isActive && <Progress job={job} />}
      {job?.status === 'failed' && <div className="alert error">{codeMessage(t, job.errorCode, job.errorMessage)}</div>}
      <ModelActions {...props} />
    </article>
  );
}

/** Full information for one model: what it is good at, its limits, what it needs, and where it comes from. */
export function ModelDetails({ v, data, models, ask, onClose }: { v: ModelView; data: ModelsResponse; models: Models; ask: Ask; onClose: () => void }) {
  const i18n = useI18n();
  const { t, bytes, lang, num } = i18n;
  const ref = useRef<HTMLDialogElement>(null);
  useEffect(() => {
    if (ref.current && !ref.current.open) ref.current.showModal();
  }, []);
  const m = v.model;
  const pros = strengths(m, lang);
  const cons = limitations(m, lang);
  const check = data.sources?.checks?.find((c) => c.modelId === m.id);
  return (
    <dialog ref={ref} className="wide" onCancel={onClose} onClose={onClose} aria-labelledby="model-title">
      <div className="spread" style={{ alignItems: 'flex-start' }}>
        <div>
          <h2 id="model-title">
            <bdi>{modelName(m, lang)}</bdi>
          </h2>
          <UseTags m={m} />
        </div>
        <button className="icon-btn" onClick={onClose} aria-label={t('common.close')}>
          <I.X weight="bold" />
        </button>
      </div>
      <div className="stack" style={{ marginTop: 12 }}>
        {modelDescription(m, lang) && <p style={{ margin: 0 }}>{modelDescription(m, lang)}</p>}
        <FitLine view={v} />
        {pros.length + cons.length > 0 ? (
          <div className="pros-cons">
            <div className="pros">
              <h4>＋ {t('det.strengths')}</h4>
              <ul>{pros.map((s) => <li key={s}>{s}</li>)}</ul>
            </div>
            <div className="cons">
              <h4>－ {t('det.limitations')}</h4>
              <ul>{cons.map((s) => <li key={s}>{s}</li>)}</ul>
            </div>
          </div>
        ) : (
          <p className="muted small">{t('det.noInfo')}</p>
        )}
        <dl className="kv">
          <dt>{t('det.provider')}</dt>
          <dd><bdi>{providerOf(m)}</bdi></dd>
          <dt>{t('det.download')}</dt>
          <dd>{m.isExternal ? '—' : bytes(m.sizeBytes)}</dd>
          <dt>{t('det.disk')}</dt>
          <dd>{m.isExternal ? bytes(m.sizeBytes) : bytes(m.sizeBytes + (data.headroomBytes ?? 0))}</dd>
          <dt>{t('det.memory')}</dt>
          <dd>{t('det.memoryValue', { min: bytes(m.minRamBytes), rec: bytes(m.recommendedRamBytes) })}{m.details?.estimated ? ' · ' + t('models.estimated') : ''}</dd>
          <dt>{t('det.hardware')}</dt>
          <dd>{t('det.hardware.gpu', { vram: bytes(m.sizeBytes * 1.2 + (512 << 20)), rec: bytes(m.recommendedRamBytes) })}</dd>
          <dt>{t('det.runtime')}</dt>
          <dd>{t('det.runtime.v')}</dd>
          <dt>{t('det.context')}</dt>
          <dd>{t('det.contextValue', { n: num(m.contextLength) })}</dd>
          {m.details?.arabic && (
            <>
              <dt>{t('det.arabic')}</dt>
              <dd>{t(('det.arabic.' + m.details.arabic) as Key)}</dd>
            </>
          )}
          <dt>{t('det.origin')}</dt>
          <dd>{t(('det.origin.' + (m.origin ?? 'catalog')) as Key)}</dd>
          {check && (
            <>
              <dt>{t('det.source')}</dt>
              <dd>{check.available ? t('disc.source.ok') : t('disc.source.down')}{check.newerRevision ? ' · ' + t('disc.source.newer') : ''}</dd>
            </>
          )}
        </dl>
        <details>
          <summary>{t('det.technical')}</summary>
          <dl className="kv">
            <dt>{t('det.model')}</dt>
            <dd><bdi>{m.family} {m.parameters}</bdi></dd>
            <dt>{t('det.quant')}</dt>
            <dd className="mono">{m.quantization}</dd>
            <dt>{t('det.file')}</dt>
            <dd className="mono">{m.fileName}</dd>
            {m.localPath && (
              <>
                <dt>{t('det.location')}</dt>
                <dd className="mono">{m.localPath}</dd>
              </>
            )}
            {m.sha256 && (
              <>
                <dt>SHA-256</dt>
                <dd className="mono">{m.sha256}</dd>
              </>
            )}
            {m.downloadUrl && (
              <>
                <dt>{t('det.source')}</dt>
                <dd className="mono">{m.details?.sourceUrl || m.downloadUrl}</dd>
              </>
            )}
            <dt>{t('det.license')}</dt>
            <dd><bdi>{m.license || '—'}</bdi></dd>
          </dl>
        </details>
        <ModelActions v={v} data={data} models={models} ask={ask} />
      </div>
    </dialog>
  );
}
