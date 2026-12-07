import { useState } from 'react';
import { useI18n, type Key } from '../../shared/i18n';
import type { ModelsResponse, ModelView, UseCaseChoice, UseCaseRecommendation } from '../types';
import { modelName, recommendationReason } from './modelLogic';
import { confirmDownload, Progress, USE_ICON } from './parts';
import type { useModels, useRecommendations } from './useModels';
import { Check, DownloadSimple, Lightbulb, Play } from '../../shared/icons';

type Ask = Parameters<typeof confirmDownload>[1];
type Models = ReturnType<typeof useModels>;
type Recs = ReturnType<typeof useRecommendations>;

/** Hardware the recommendations were made for, with a form to enter it when detection is missing or wrong. */
function HardwarePanel({ recs }: { recs: Recs }) {
  const { t, bytes } = useI18n();
  const hw = recs.data?.view.hardware;
  const [open, setOpen] = useState(false);
  const [ram, setRam] = useState(String(recs.manual?.ramGb ?? ''));
  const [vram, setVram] = useState(recs.manual?.vramGb != null ? String(recs.manual.vramGb) : '');
  if (!hw) return null;
  const apply = (e: React.FormEvent) => {
    e.preventDefault();
    const r = Number(ram);
    const v = vram.trim() === '' ? undefined : Number(vram);
    recs.setManual({ ramGb: r > 0 && r <= 2048 ? r : undefined, vramGb: v != null && v >= 0 && v <= 512 ? v : undefined });
    setOpen(false);
  };
  return (
    <div className="card">
      <div className="spread">
        <h3 style={{ margin: 0 }}>{t('rec.title')}</h3>
        <span className={'badge ' + (hw.source === 'manual' ? 'warn' : 'accent')}>{t(hw.source === 'manual' ? 'rec.hw.manual' : 'rec.hw.detected')}</span>
      </div>
      <p className="muted small">{t('rec.sub')}</p>
      <div className="hw-strip">
        <div className="hw-cell">
          <div className="label">{t('rec.hw.ram')}</div>
          <div className="value">{bytes(hw.totalRamBytes)}</div>
        </div>
        <div className="hw-cell">
          <div className="label">{t('rec.hw.gpu')}</div>
          <div className="value">
            <bdi>{hw.gpuName ?? t('rec.hw.noGpu')}</bdi>
          </div>
        </div>
        <div className="hw-cell">
          <div className="label">{t('rec.hw.vram')}</div>
          <div className="value">{hw.vramBytes ? bytes(hw.vramBytes) : '—'}</div>
        </div>
        <div className="hw-cell">
          <div className="label">{t('rec.hw.disk')}</div>
          <div className="value">{bytes(recs.data?.freeDiskBytes)}</div>
        </div>
        <div className="hw-cell">
          <div className="label">{t('rec.hw.avx2')}</div>
          <div className="value">{hw.avx2 ? t('common.yes') : t('common.no')}</div>
        </div>
      </div>
      {!hw.gpuDetectionAvailable && hw.source === 'detected' && <div className="alert info small">{t('rec.hw.gpuUnknown')}</div>}
      <div className="row" style={{ marginTop: 10 }}>
        <button className="btn ghost small" onClick={() => setOpen((o) => !o)} aria-expanded={open}>
          {t('rec.hw.edit')}
        </button>
        {recs.manual && (
          <button className="btn ghost small" onClick={() => recs.setManual(null)}>
            {t('rec.hw.reset')}
          </button>
        )}
      </div>
      {open && (
        <form className="form-grid" onSubmit={apply} style={{ marginTop: 10 }}>
          <label className="field">
            <span>{t('rec.hw.ramField')}</span>
            <input type="number" min={1} max={2048} step={1} inputMode="numeric" value={ram} onChange={(e) => setRam(e.target.value)} />
          </label>
          <label className="field">
            <span>{t('rec.hw.vramField')}</span>
            <input type="number" min={0} max={512} step={1} inputMode="numeric" value={vram} onChange={(e) => setVram(e.target.value)} />
          </label>
          <div style={{ alignSelf: 'end' }}>
            <button className="btn sky" type="submit">
              {t('rec.hw.apply')}
            </button>
          </div>
        </form>
      )}
    </div>
  );
}

function Pick({ label, choice, view, data, models, ask, tradeKey }: {
  label: string;
  choice: UseCaseChoice;
  view: ModelView | undefined;
  data: ModelsResponse;
  models: Models;
  ask: Ask;
  tradeKey?: Key;
}) {
  const i18n = useI18n();
  const { t, bytes, lang } = i18n;
  if (!view) return null;
  const m = view.model;
  const name = modelName(m, lang);
  const installed = view.state === 'installed';
  return (
    <div className="uc-pick">
      <div className="k">{label}</div>
      <div className="name">
        <bdi>{name}</bdi>
      </div>
      <p className="why">{recommendationReason(i18n, choice)}</p>
      {tradeKey && <p className="why">{t(tradeKey)}</p>}
      {!installed && <p className="why">{t('rec.trade.download', { size: bytes(m.sizeBytes) })}</p>}
      {view.job?.isActive && <Progress job={view.job} />}
      <div className="row">
        {installed ? (
          view.active && view.loaded ? (
            <span className="badge ok"><Check weight="bold" /> {t('models.inUse')}</span>
          ) : (
            <button className="btn primary small" disabled={!!models.busy} onClick={() => models.actions.select(m.id, name)}>
              {models.busy === m.id ? t('models.using') : t('models.use')}
            </button>
          )
        ) : view.job?.isActive ? null : (
          <button className="btn sky small" disabled={!!models.busy} onClick={() => confirmDownload(i18n, ask, view, data, models)}>
            {view.state === 'partial' ? (
              <>
                <Play weight="fill" /> {t('models.resume')}
              </>
            ) : (
              <>
                <DownloadSimple weight="bold" /> {t('models.download', { size: bytes(m.sizeBytes) })}
              </>
            )}
          </button>
        )}
      </div>
    </div>
  );
}

function UseCaseCard({ rec, data, models, ask }: { rec: UseCaseRecommendation; data: ModelsResponse; models: Models; ask: Ask }) {
  const { t } = useI18n();
  const find = (id?: string) => data.models.find((v) => v.model.id === id);
  const u = rec.useCase;
  const inst = rec.installed;
  const dl = rec.download;
  // the trade-off of the download against what is installed: bigger = better answers but slower; for "fast" the download is smaller
  const trade: Key | undefined = inst && dl && rec.downloadIsUpgrade ? (u === 'fast' ? 'rec.trade.smaller' : 'rec.trade.bigger') : undefined;
  return (
    <section className={'uc-card ' + u} aria-labelledby={'uc-' + u}>
      <div className="uc-head">
        <span className="uc-icon" aria-hidden>
          {(() => {
            const UseIcon = USE_ICON[u] ?? Lightbulb;
            return <UseIcon size={22} />;
          })()}
        </span>
        <div>
          <h3 id={'uc-' + u} style={{ margin: 0 }}>
            {t(('rec.use.' + u) as Key)}
          </h3>
          <div className="small muted">{t(('rec.use.' + u + '.d') as Key)}</div>
        </div>
      </div>
      {inst ? (
        <Pick label={t('rec.installed')} choice={inst} view={find(inst.modelId)} data={data} models={models} ask={ask} />
      ) : (
        <p className="small" style={{ margin: 0 }}>{dl ? t('rec.noneInstalled') : t('rec.noneFits')}</p>
      )}
      {dl ? (
        <Pick label={t(inst ? 'rec.upgrade' : 'rec.download')} choice={dl} view={find(dl.modelId)} data={data} models={models} ask={ask} tradeKey={trade} />
      ) : (
        inst && <p className="small" style={{ margin: 0 }}><Check weight="bold" /> {t('rec.alreadyBest')}</p>
      )}
    </section>
  );
}

export function RecommendedTab({ data, models, recs, ask }: { data: ModelsResponse; models: Models; recs: Recs; ask: Ask }) {
  const { t, lang } = useI18n();
  const view = recs.data?.view;
  const general = view?.generalModelId ? data.models.find((v) => v.model.id === view.generalModelId) : undefined;
  return (
    <div className="stack">
      {recs.error && <div className="alert error">{recs.error}</div>}
      <HardwarePanel recs={recs} />
      {!view ? (
        <div className="usecase-grid">
          <div className="skeleton" />
          <div className="skeleton" />
          <div className="skeleton" />
        </div>
      ) : (
        <>
          <div className="usecase-grid">
            {view.useCases.map((r) => (
              <UseCaseCard key={r.useCase} rec={r} data={data} models={models} ask={ask} />
            ))}
          </div>
          {general && <p className="small muted">{t('rec.general', { name: modelName(general.model, lang) })}</p>}
        </>
      )}
    </div>
  );
}
