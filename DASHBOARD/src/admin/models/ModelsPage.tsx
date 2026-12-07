import { useState } from 'react';
import { useConfirm } from '../Confirm';
import { codeMessage } from '../../shared/errors';
import { useI18n, type Key } from '../../shared/i18n';
import { runtimeTone, type ModelView } from '../types';
import { DiscoverTab } from './DiscoverTab';
import { LocalTab } from './LocalTab';
import { modelName } from './modelLogic';
import { ModelDetails, Progress } from './parts';
import { RecommendedTab } from './RecommendedTab';
import { useHub, useLocalModels, useModels, useRecommendations, useSourceCheck } from './useModels';
import { DownloadSimple, Play, Stop } from '../../shared/icons';

type Tab = 'recommended' | 'discover' | 'local';

function initialTab(): Tab {
  const h = location.hash.replace('#', '');
  return h === 'discover' || h === 'local' ? h : 'recommended';
}

/** The AI engine: state, the active model and Start/Stop, always visible above the tabs. */
function RuntimeBar({ models }: { models: ReturnType<typeof useModels> }) {
  const { t, ms, lang } = useI18n();
  const o = models.overview;
  if (!o) return null;
  const rt = o.runtime;
  const active = models.data?.models.find((v) => v.active);
  const running = rt.state === 'ready' || rt.state === 'starting';
  return (
    <div className="runtime-bar" role="status">
      <span className={'rt-light ' + runtimeTone[rt.state]} aria-hidden />
      <div className="rt-main">
        <div className="small muted">
          {t('models.runtimeTitle')} · {t(('runtime.' + rt.state) as Key)}
          {rt.state === 'ready' && rt.accelerator ? ' · ' + t('runtime.on', { device: rt.acceleratorDevice ?? rt.accelerator }) : ''}
          {rt.state === 'ready' && rt.lastLoadMs ? ' · ' + ms(rt.lastLoadMs) : ''}
        </div>
        <div className="rt-model">
          <bdi>{active ? modelName(active.model, lang) : t('models.noneActive')}</bdi>
        </div>
      </div>
      {running ? (
        <button className="btn" disabled={!!models.busy} onClick={models.actions.stop}>
          <Stop weight="fill" /> {t('runtime.stop')}
        </button>
      ) : (
        <button className="btn primary" disabled={!!models.busy || !o.activeModelId} onClick={models.actions.start}>
          <Play weight="fill" /> {models.busy === 'runtime' ? t('runtime.starting.btn') : t('runtime.start')}
        </button>
      )}
    </div>
  );
}

export function ModelsPage() {
  const i18n = useI18n();
  const { t } = i18n;
  const models = useModels();
  const recs = useRecommendations();
  const local = useLocalModels();
  const check = useSourceCheck();
  const hub = useHub();
  const [dialog, ask] = useConfirm();
  const [tab, setTabState] = useState<Tab>(initialTab);
  const [detailsId, setDetailsId] = useState<string | null>(null);
  const setTab = (x: Tab) => {
    setTabState(x);
    history.replaceState(null, '', location.pathname + (x === 'recommended' ? '' : '#' + x));
  };

  const data = models.data;
  const rt = models.overview?.runtime;
  const details = detailsId ? data?.models.find((v) => v.model.id === detailsId) : undefined;
  const onDetails = (v: ModelView) => setDetailsId(v.model.id);
  const n = models.notice;
  const downloading = data?.models.filter((v) => v.job?.isActive).length ?? 0;
  const foundCount = local.data?.scan.models.length ?? 0;

  return (
    <div className="main-inner">
      {dialog}
      <div className="page-head">
        <div>
          <h1>{t('models.title')}</h1>
          <p>{t('models.sub')}</p>
        </div>
      </div>
      <RuntimeBar models={models} />
      {models.error && <div className="alert error">{models.error}</div>}
      {n && (
        <div className={'alert ' + n.tone} role={n.tone === 'error' ? 'alert' : 'status'}>
          {n.key ? t(n.key, n.vars) : n.text}
        </div>
      )}
      {rt?.state === 'error' && rt.lastError && <div className="alert error">{t('runtime.errorHint', { error: rt.lastError })}</div>}
      {data?.engine?.isActive && <Progress job={data.engine} label={t('runtime.engineInstalling')} />}
      {data?.engine?.status === 'failed' && <div className="alert error">{codeMessage(t, data.engine.errorCode, data.engine.errorMessage)}</div>}

      <div className="tabs" role="tablist" aria-label={t('models.title')}>
        {(['recommended', 'discover', 'local'] as const).map((x) => (
          <button key={x} role="tab" aria-selected={tab === x} className={tab === x ? 'active' : ''} onClick={() => setTab(x)}>
            {t(('models.tab.' + x) as Key)}
            {x === 'discover' && downloading > 0 && <span className="tab-count"><DownloadSimple weight="bold" /> {downloading}</span>}
            {x === 'local' && foundCount > 0 && <span className="tab-count">{foundCount}</span>}
          </button>
        ))}
      </div>

      {!data ? (
        <div className="model-grid" aria-busy="true">
          <div className="skeleton" />
          <div className="skeleton" />
          <div className="skeleton" />
          <span className="sr-only">{t('common.loading')}</span>
        </div>
      ) : (
        <div role="tabpanel">
          {tab === 'recommended' && <RecommendedTab data={data} models={models} recs={recs} ask={ask} />}
          {tab === 'discover' && <DiscoverTab data={data} models={models} ask={ask} check={check} hub={hub} onDetails={onDetails} />}
          {tab === 'local' && <LocalTab data={data} models={models} local={local} ask={ask} onDetails={onDetails} />}
        </div>
      )}
      {details && data && <ModelDetails key={details.model.id} v={details} data={data} models={models} ask={ask} onClose={() => setDetailsId(null)} />}
    </div>
  );
}
