import { useMemo, useState } from 'react';
import { errorMessage } from '../../shared/errors';
import { en, ar } from '../../shared/strings';
import { useI18n, type Key } from '../../shared/i18n';
import type { HubRepoFiles, ModelsResponse, ModelView } from '../types';
import { emptyFilters, filterModels, filtersActive, providers, sortForDiscover, USES, type Filters, type SizeBucket } from './modelLogic';
import { ModelCard, type confirmDownload } from './parts';
import type { useHub, useModels, useSourceCheck } from './useModels';
import { ArrowClockwise, Check, MagnifyingGlass } from '../../shared/icons';

type Ask = Parameters<typeof confirmDownload>[1];
type Models = ReturnType<typeof useModels>;

/** Use labels in both languages, so a search in either language finds the model. */
const useLabel = (u: string) => {
  const k = ('use.' + u) as Key;
  return [en[k] ?? u, ar[k] ?? u, u];
};

function SourcesLine({ data, check }: { data: ModelsResponse; check: ReturnType<typeof useSourceCheck> }) {
  const { t, date, relative } = useI18n();
  const status = check.result ?? data.sources;
  const issues = status?.checks?.filter((c) => !c.available).length ?? 0;
  return (
    <div className="sources-line">
      {data.catalogUpdatedAt && <span>{t('disc.catalogDate', { date: date(data.catalogUpdatedAt) })}</span>}
      {status?.checkedAt && <span>{t('disc.checked', { when: relative(status.checkedAt) })}</span>}
      {status?.checkedAt && (issues ? <span className="badge warn">{t('disc.checkIssues', { n: issues })}</span> : <span className="badge ok">{t('disc.checkOk')}</span>)}
      <button className="btn quiet small" onClick={check.check} disabled={check.checking}>
        <ArrowClockwise weight="bold" /> {check.checking ? t('disc.checking') : t('disc.check')}
      </button>
      {check.error && <span className="badge err">{check.error}</span>}
    </div>
  );
}

function HubSection({ hub, models }: { hub: ReturnType<typeof useHub>; models: Models }) {
  const { t, bytes, num, relative } = useI18n();
  const [q, setQ] = useState('');
  const [open, setOpen] = useState<string | null>(null);
  const [added, setAdded] = useState<Record<string, string>>({});
  const [addError, setAddError] = useState<string | null>(null);

  const toggle = (repo: string) => {
    setOpen((o) => (o === repo ? null : repo));
    hub.openRepo(repo);
  };
  const add = async (repo: string, file: string) => {
    setAddError(null);
    try {
      const m = await hub.add(repo, file);
      setAdded((a) => ({ ...a, [repo + '/' + file]: m.displayName }));
      models.setNotice({ tone: 'ok', key: 'disc.hub.added', vars: { name: m.displayName } });
      models.reload();
    } catch (e) {
      setAddError(errorMessage(t, e));
    }
  };

  return (
    <section className="card" aria-labelledby="hub-title">
      <h2 id="hub-title">{t('disc.hub.title')}</h2>
      <p className="muted small">{t('disc.hub.sub')}</p>
      <form
        className="filters"
        onSubmit={(e) => {
          e.preventDefault();
          hub.search(q);
        }}
      >
        <label className="search">
          <MagnifyingGlass className="search-icon" />
          <span className="sr-only">{t('disc.hub.search')}</span>
          <input type="search" value={q} onChange={(e) => setQ(e.target.value)} placeholder={t('disc.hub.search')} dir="auto" maxLength={80} />
        </label>
        <button className="btn sky" type="submit" disabled={hub.searching}>
          {hub.searching ? t('disc.hub.searching') : t('disc.hub.go')}
        </button>
      </form>
      {hub.error && <div className="alert warn">{hub.error}</div>}
      {addError && <div className="alert error">{addError}</div>}
      {hub.repos && hub.repos.length === 0 && <p className="muted">{t('disc.hub.none')}</p>}
      {hub.repos?.map((r) => {
        const f = hub.files[r.id];
        return (
          <div className="hub-repo" key={r.id}>
            <div className="spread">
              <div>
                <strong className="mono" style={{ fontSize: 14 }}>{r.id}</strong>
                <div className="small muted">
                  {t('disc.hub.downloads', { n: num(r.downloads) })} · {t('disc.hub.likes', { n: num(r.likes) })}
                  {r.license ? ' · ' + r.license : ''}
                  {r.lastModified ? ' · ' + relative(r.lastModified) : ''}
                </div>
              </div>
              <button className="btn quiet small" onClick={() => toggle(r.id)} aria-expanded={open === r.id}>
                {t('disc.hub.files')}
              </button>
            </div>
            {open === r.id && (
              <div className="hub-files">
                {f === 'loading' || !f ? (
                  <p className="muted small">{t('disc.hub.filesLoading')}</p>
                ) : 'error' in f ? (
                  <div className="alert error">{f.error}</div>
                ) : (f as HubRepoFiles).files.length === 0 ? (
                  <p className="muted small">{t('disc.hub.noFiles')}</p>
                ) : (
                  <>
                    <p className="small muted" style={{ margin: 0 }}>{t('disc.hub.tip')}</p>
                    {(f as HubRepoFiles).files.map((file) => {
                      const k = r.id + '/' + file.fileName;
                      return (
                        <div className="hub-file" key={file.fileName}>
                          <span>
                            <span className="mono">{file.fileName}</span>{' '}
                            <span className="small muted">· {bytes(file.sizeBytes)}</span>
                          </span>
                          {added[k] ? (
                            <span className="badge ok"><Check weight="bold" /> {t('local.added')}</span>
                          ) : (
                            <button className="btn small" onClick={() => add(r.id, file.fileName)}>
                              + {t('disc.hub.add')}
                            </button>
                          )}
                        </div>
                      );
                    })}
                  </>
                )}
              </div>
            )}
          </div>
        );
      })}
    </section>
  );
}

export function DiscoverTab(props: {
  data: ModelsResponse;
  models: Models;
  ask: Ask;
  check: ReturnType<typeof useSourceCheck>;
  hub: ReturnType<typeof useHub>;
  onDetails: (v: ModelView) => void;
}) {
  const { data, models, ask, check, hub, onDetails } = props;
  const { t } = useI18n();
  const [f, setF] = useState<Filters>(emptyFilters);
  const set = <K extends keyof Filters>(k: K, v: Filters[K]) => setF((x) => ({ ...x, [k]: v }));
  const list = useMemo(() => sortForDiscover(filterModels(data.models, f, useLabel), data.recommendedModelId), [data, f]);
  const provs = useMemo(() => providers(data.models), [data.models]);

  return (
    <div>
      <div className="filters">
        <label className="search">
          <MagnifyingGlass className="search-icon" />
          <span className="sr-only">{t('common.search')}</span>
          <input type="search" value={f.query} onChange={(e) => set('query', e.target.value)} placeholder={t('disc.search')} dir="auto" />
        </label>
        <label>
          <span className="sr-only">{t('disc.filter.size')}</span>
          <select value={f.size} onChange={(e) => set('size', e.target.value as SizeBucket)} aria-label={t('disc.filter.size')}>
            <option value="all">{t('disc.filter.size')}: {t('disc.filter.all')}</option>
            <option value="s">{t('disc.filter.size.s')}</option>
            <option value="m">{t('disc.filter.size.m')}</option>
            <option value="l">{t('disc.filter.size.l')}</option>
          </select>
        </label>
        <label>
          <span className="sr-only">{t('disc.filter.provider')}</span>
          <select value={f.provider} onChange={(e) => set('provider', e.target.value)} aria-label={t('disc.filter.provider')}>
            <option value="all">{t('disc.filter.provider')}: {t('disc.filter.all')}</option>
            {provs.map((p) => (
              <option key={p} value={p}>
                {p}
              </option>
            ))}
          </select>
        </label>
      </div>
      <div className="spread" style={{ marginBottom: 14 }}>
        <div className="chips" role="group" aria-label={t('disc.filter.task')}>
          {(['all', ...USES] as const).map((u) => (
            <button key={u} className="chip" aria-pressed={f.use === u} onClick={() => set('use', u)}>
              {u === 'all' ? t('disc.filter.all') : t(('use.' + u) as Key)}
            </button>
          ))}
          <button className="chip" aria-pressed={f.fitsOnly} onClick={() => set('fitsOnly', !f.fitsOnly)}>
            <Check weight="bold" /> {t('disc.filter.fit')}
          </button>
          <button className="chip" aria-pressed={f.arabicOnly} onClick={() => set('arabicOnly', !f.arabicOnly)}>
            {t('disc.filter.arabic')}
          </button>
          <button className="chip" aria-pressed={f.installedOnly} onClick={() => set('installedOnly', !f.installedOnly)}>
            {t('disc.filter.installed')}
          </button>
        </div>
        <span className="small muted" aria-live="polite">{t('disc.count', { n: list.length })}</span>
      </div>
      <SourcesLine data={data} check={check} />
      <div style={{ height: 14 }} />
      {list.length === 0 ? (
        <div className="card empty">
          <p>{t('disc.empty')}</p>
          {filtersActive(f) && (
            <button className="btn" onClick={() => setF(emptyFilters)}>
              {t('disc.clear')}
            </button>
          )}
        </div>
      ) : (
        <div className="model-grid">
          {list.map((v) => (
            <ModelCard key={v.model.id} v={v} data={data} models={models} ask={ask} recommended={v.model.id === data.recommendedModelId} onDetails={() => onDetails(v)} />
          ))}
        </div>
      )}
      <div style={{ height: 22 }} />
      <HubSection hub={hub} models={models} />
    </div>
  );
}
