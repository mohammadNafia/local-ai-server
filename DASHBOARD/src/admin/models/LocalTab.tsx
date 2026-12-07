import { useState } from 'react';
import { errorMessage } from '../../shared/errors';
import { useI18n, type Key } from '../../shared/i18n';
import { post } from '../adminApi';
import type { LocalModel, LocalSource, ModelsResponse, ModelView } from '../types';
import { modelName } from './modelLogic';
import { ModelActions, Progress, type confirmDownload } from './parts';
import type { useLocalModels, useModels } from './useModels';
import { ArrowClockwise } from '../../shared/icons';

type Ask = Parameters<typeof confirmDownload>[1];
type Models = ReturnType<typeof useModels>;

const runtimeName = (t: (k: Key) => string, r: string) => t(('local.runtime.' + r) as Key);

function SourceCard({ s }: { s: LocalSource }) {
  const { t } = useI18n();
  const state = s.running ? 'running' : s.installed ? 'installed' : 'notFound';
  return (
    <div className="src">
      <div className="spread">
        <span className="name">
          <span className={'runtime-chip ' + s.kind}>{runtimeName(t, s.kind)}</span>
        </span>
        <span className={'badge ' + (s.running ? 'ok' : s.installed ? 'warn' : '')}>
          {s.running && <span className="dot" />} {t(('local.src.' + state) as Key)}
        </span>
      </div>
      {s.location && <div className="mono muted" style={{ marginTop: 6 }}>{s.location}</div>}
      <div className="small" style={{ marginTop: 4 }}>{t('local.src.models', { n: s.modelCount })}</div>
      {s.error && <div className="small" style={{ color: 'var(--err)' }}>{t(('local.err.' + s.error) as Key)}</div>}
    </div>
  );
}

function FoundRow({ m, models, local, activeId }: { m: LocalModel; models: Models; local: ReturnType<typeof useLocalModels>; activeId: string | null }) {
  const { t, bytes } = useI18n();
  const [busy, setBusy] = useState(false);
  const [err, setErr] = useState<string | null>(null);
  const use = async () => {
    setBusy(true);
    setErr(null);
    try {
      await post('/local-models/use', { key: m.key, start: true });
      models.setNotice({ tone: 'ok', key: 'local.nowUsing', vars: { name: m.name } });
      models.reload();
      local.rescan();
    } catch (e) {
      setErr(errorMessage(t, e));
    } finally {
      setBusy(false);
    }
  };
  const inUse = m.registeredModelId != null && m.registeredModelId === activeId;
  return (
    <div className="local-row">
      <div className="info">
        <div className="row" style={{ gap: 8 }}>
          <span className={'runtime-chip ' + m.runtime}>{runtimeName(t, m.runtime)}</span>
          <strong>
            <bdi>{m.name}</bdi>
          </strong>
        </div>
        <div className="small muted" style={{ marginTop: 2 }}>
          {[m.sizeBytes != null ? bytes(m.sizeBytes) : null, m.parameters, m.quantization, m.family].filter(Boolean).join(' · ')}
        </div>
        {m.path && <div className="mono muted">{m.path}</div>}
        <div className="row" style={{ marginTop: 6, gap: 6 }}>
          {m.runtime !== 'folder' &&
            (m.readyInRuntime ? (
              <span className="badge ok">{t('local.readyIn', { runtime: runtimeName(t, m.runtime) })}</span>
            ) : (
              <span className="badge">{t('local.notRunningIn', { runtime: runtimeName(t, m.runtime) })}</span>
            ))}
          {m.usableHere && <span className="badge accent">{t('local.usableHere')}</span>}
        </div>
        {m.usableHere && !m.registeredModelId && m.runtime !== 'folder' && (
          <div className="small muted" style={{ marginTop: 4 }}>{t('local.useHint', { runtime: runtimeName(t, m.runtime) })}</div>
        )}
        {err && <div className="alert error">{err}</div>}
      </div>
      {m.usableHere &&
        (inUse ? (
          <span className="badge solid">{t('local.usingHere')}</span>
        ) : (
          <button className="btn primary small" disabled={busy || !!models.busy} onClick={use}>
            {busy ? t('models.using') : m.registeredModelId ? t('models.use') : t('local.useHere')}
          </button>
        ))}
    </div>
  );
}

function Folders({ local }: { local: ReturnType<typeof useLocalModels> }) {
  const { t } = useI18n();
  const [path, setPath] = useState('');
  const folders = local.data?.folders ?? [];
  const save = async (next: string[]) => {
    if (await local.saveFolders(next)) setPath('');
  };
  return (
    <div className="card">
      <h3>{t('local.folders')}</h3>
      <p className="muted small">{t('local.foldersSub')}</p>
      {folders.length > 0 && (
        <ul className="folder-list">
          {folders.map((f) => (
            <li key={f}>
              <span className="mono">{f}</span>
              <button className="btn ghost small" disabled={local.scanning} onClick={() => save(folders.filter((x) => x !== f))}>
                {t('local.removeFolder')}
              </button>
            </li>
          ))}
        </ul>
      )}
      <form
        className="row"
        onSubmit={(e) => {
          e.preventDefault();
          if (path.trim()) save([...folders, path.trim()]);
        }}
      >
        <label style={{ flex: '1 1 260px' }}>
          <span className="sr-only">{t('local.folderField')}</span>
          <input type="text" dir="ltr" value={path} onChange={(e) => setPath(e.target.value)} placeholder={t('local.folderField')} maxLength={260} />
        </label>
        <button className="btn" type="submit" disabled={!path.trim() || local.scanning || folders.length >= 10}>
          + {t('local.addFolder')}
        </button>
      </form>
    </div>
  );
}

export function LocalTab({ data, models, local, ask, onDetails }: {
  data: ModelsResponse;
  models: Models;
  local: ReturnType<typeof useLocalModels>;
  ask: Ask;
  onDetails: (v: ModelView) => void;
}) {
  const { t, bytes, lang, relative } = useI18n();
  const managed = data.models.filter((v) => v.state !== 'notInstalled' || v.job?.isActive || v.model.isExternal);
  const scan = local.data?.scan;
  const activeId = data.models.find((v) => v.active)?.model.id ?? null;
  // models the server already uses are listed above; the scan shows what other apps have
  const found = scan?.models ?? [];
  return (
    <div className="stack">
      <p className="muted" style={{ margin: 0 }}>{t('local.sub')}</p>
      <section className="card" aria-labelledby="managed-title">
        <div className="spread">
          <h2 id="managed-title" style={{ margin: 0 }}>{t('local.managed')}</h2>
          <span className="small muted">{t('models.diskFree', { n: bytes(data.freeDiskBytes) })}</span>
        </div>
        {managed.length === 0 ? (
          <p className="muted" style={{ marginTop: 8 }}>{t('local.managedEmpty')}</p>
        ) : (
          managed.map((v) => (
            <div className="local-row" key={v.model.id}>
              <div className="info">
                <div className="row" style={{ gap: 8 }}>
                  <strong>
                    <bdi>{modelName(v.model, lang)}</bdi>
                  </strong>
                  {v.active && <span className="badge solid">{t('models.active')}</span>}
                  {v.loaded && <span className="badge ok">{t('models.inMemory')}</span>}
                  {v.state === 'corrupt' && <span className="badge err">{t(v.model.isExternal ? 'models.changed' : 'models.corrupt')}</span>}
                  {v.model.isExternal && v.state === 'notInstalled' && <span className="badge err">{t('models.missing')}</span>}
                </div>
                <div className="small muted">
                  {bytes(v.model.sizeBytes)} · {t(('det.origin.' + v.model.origin) as Key)}
                </div>
                {v.model.localPath && <div className="mono muted">{v.model.localPath}</div>}
                {v.job?.isActive && <Progress job={v.job} />}
              </div>
              <ModelActions v={v} data={data} models={models} ask={ask} onDetails={() => onDetails(v)} />
            </div>
          ))
        )}
      </section>

      <section className="card" aria-labelledby="found-title">
        <div className="spread">
          <div>
            <h2 id="found-title" style={{ margin: 0 }}>{t('local.found')}</h2>
            {scan && <div className="small muted">{t('local.scanned', { when: relative(scan.scannedAt) })}</div>}
          </div>
          <button className="btn quiet small" onClick={local.rescan} disabled={local.scanning}>
            <ArrowClockwise weight="bold" /> {local.scanning ? t('local.scanning') : t('local.scan')}
          </button>
        </div>
        {local.error && <div className="alert error">{local.error}</div>}
        {!scan ? (
          <div className="skeleton" style={{ minHeight: 90, marginTop: 12 }} />
        ) : (
          <>
            <div className="src-list" style={{ marginTop: 12 }}>
              {scan.sources.map((s) => (
                <SourceCard key={s.id} s={s} />
              ))}
            </div>
            {found.length === 0 ? (
              <p className="muted" style={{ marginTop: 12 }}>{t('local.foundEmpty')}</p>
            ) : (
              <div style={{ marginTop: 8 }}>
                {found.map((m) => (
                  <FoundRow key={m.key} m={m} models={models} local={local} activeId={activeId} />
                ))}
              </div>
            )}
          </>
        )}
      </section>
      <Folders local={local} />
    </div>
  );
}
