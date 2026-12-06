import { useCallback, useEffect, useRef, useState } from 'react';
import { api, post, usePoll } from '../adminApi';
import { errorMessage } from '../../shared/errors';
import { useI18n, type Key, type Vars } from '../../shared/i18n';
import type {
  HubRepo,
  HubRepoFiles,
  LocalModelsResponse,
  ModelsResponse,
  OverviewData,
  RecommendationsResponse,
  SourceStatus,
} from '../types';

/** A result message shown above the page: a key (translated at render time, so switching language re-translates it) or a final text. */
export type Notice = { tone: 'ok' | 'error' | 'warn' | 'info'; key?: Key; vars?: Vars; text?: string };

/**
 * Everything the Models page does against the server: the polled model list and runtime state, and every action (download, pause,
 * resume, cancel, verify, repair, remove, select, start/stop). Components only call these functions and render the returned state.
 */
export function useModels() {
  const { t } = useI18n();
  const models = usePoll<ModelsResponse>('/models', 1500);
  const overview = usePoll<OverviewData>('/overview', 3000);
  const [busy, setBusy] = useState<string | null>(null);
  const [notice, setNotice] = useState<Notice | null>(null);

  const run = useCallback(
    async (key: string, f: () => Promise<unknown>, success?: Omit<Notice, 'tone'>) => {
      setBusy(key);
      setNotice(null);
      try {
        await f();
        if (success) setNotice({ tone: 'ok', ...success });
        return true;
      } catch (e) {
        setNotice({ tone: 'error', text: errorMessage(t, e) });
        return false;
      } finally {
        setBusy(null);
        models.reload();
        overview.reload();
      }
    },
    [t, models, overview],
  );

  const id = encodeURIComponent;
  const actions = {
    install: (modelId: string) => run(modelId, () => post(`/models/${id(modelId)}/install`, { confirm: true })),
    pause: (modelId: string) => run(modelId, () => post(`/models/${id(modelId)}/pause`), { key: 'models.dlPaused' }),
    cancel: (modelId: string) => run(modelId, () => post(`/models/${id(modelId)}/cancel`), { key: 'models.dlCancelled' }),
    repair: (modelId: string) => run(modelId, () => post(`/models/${id(modelId)}/repair`, { confirm: true })),
    remove: (modelId: string, external: boolean) =>
      run(modelId, () => api(`/models/${id(modelId)}`, { method: 'DELETE' }), { key: external ? 'models.forgotten' : 'models.removed' }),
    select: (modelId: string, name: string) =>
      run(modelId, () => post(`/models/${id(modelId)}/select`, { start: true }), { key: 'models.nowActive', vars: { name } }),
    verify: (modelId: string) =>
      run('verify:' + modelId, async () => {
        const r = await post<{ ok: boolean }>(`/models/${id(modelId)}/verify`);
        if (!r.ok) throw new Error(t('models.verifyFailed'));
      }, { key: 'models.verifiedOk' }),
    start: () => run('runtime', () => post('/runtime/start'), { key: 'runtime.started' }),
    stop: () => run('runtime', () => post('/runtime/stop'), { key: 'runtime.stoppedMsg' }),
  };

  return { data: models.data, error: models.error, overview: overview.data, busy, notice, setNotice, actions, reload: models.reload, run };
}

/** Per-use-case recommendations; the host can replace detected memory/graphics values (kept in this browser). */
export function useRecommendations() {
  const [manual, setManualState] = useState<{ ramGb?: number; vramGb?: number } | null>(() => {
    try {
      return JSON.parse(localStorage.getItem('lai.hw') ?? 'null');
    } catch {
      return null;
    }
  });
  const q = new URLSearchParams();
  if (manual?.ramGb) q.set('ramGb', String(manual.ramGb));
  if (manual?.vramGb != null) q.set('vramGb', String(manual.vramGb));
  const poll = usePoll<RecommendationsResponse>('/recommendations' + (q.toString() ? '?' + q.toString() : ''), 5000);
  const setManual = (v: { ramGb?: number; vramGb?: number } | null) => {
    setManualState(v);
    try {
      if (v) localStorage.setItem('lai.hw', JSON.stringify(v));
      else localStorage.removeItem('lai.hw');
    } catch {
      /* storage blocked */
    }
  };
  return { ...poll, manual, setManual };
}

/** Models found on this computer (Ollama, LM Studio, chosen folders) and the folder list. */
export function useLocalModels() {
  const { t } = useI18n();
  const poll = usePoll<LocalModelsResponse>('/local-models', 0);
  const [data, setData] = useState<LocalModelsResponse | null>(null);
  const [scanning, setScanning] = useState(false);
  const [error, setError] = useState<string | null>(null);
  useEffect(() => {
    if (poll.data) setData(poll.data);
  }, [poll.data]);

  const rescan = async () => {
    setScanning(true);
    setError(null);
    try {
      setData(await api<LocalModelsResponse>('/local-models?refresh=true'));
    } catch (e) {
      setError(errorMessage(t, e));
    } finally {
      setScanning(false);
    }
  };
  const saveFolders = async (folders: string[]) => {
    setScanning(true);
    setError(null);
    try {
      setData(await api<LocalModelsResponse>('/local-models/folders', { method: 'PUT', body: JSON.stringify({ folders }) }));
      return true;
    } catch (e) {
      setError(errorMessage(t, e));
      return false;
    } finally {
      setScanning(false);
    }
  };
  return { data, error: error ?? poll.error, scanning, rescan, saveFolders, setData };
}

/** Catalog source checks against Hugging Face (on request only: it calls the internet). */
export function useSourceCheck() {
  const { t } = useI18n();
  const [checking, setChecking] = useState(false);
  const [result, setResult] = useState<SourceStatus | null>(null);
  const [error, setError] = useState<string | null>(null);
  const check = async () => {
    setChecking(true);
    setError(null);
    try {
      setResult(await post<SourceStatus>('/catalog/check'));
    } catch (e) {
      setError(errorMessage(t, e));
    } finally {
      setChecking(false);
    }
  };
  return { checking, result, error, check };
}

/** Live Hugging Face search: repositories, then the GGUF files of one repository. */
export function useHub() {
  const { t } = useI18n();
  const [repos, setRepos] = useState<HubRepo[] | null>(null);
  const [searching, setSearching] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [files, setFiles] = useState<Record<string, HubRepoFiles | 'loading' | { error: string }>>({});
  const seq = useRef(0);

  const search = async (q: string) => {
    const n = ++seq.current;
    setSearching(true);
    setError(null);
    try {
      const r = await api<HubRepo[]>('/hub/search?q=' + encodeURIComponent(q));
      if (n === seq.current) setRepos(r);
    } catch (e) {
      if (n === seq.current) setError(errorMessage(t, e));
    } finally {
      if (n === seq.current) setSearching(false);
    }
  };
  const openRepo = async (repo: string) => {
    if (files[repo] && files[repo] !== 'loading' && !('error' in (files[repo] as object))) return;
    setFiles((f) => ({ ...f, [repo]: 'loading' }));
    try {
      const r = await api<HubRepoFiles>('/hub/files?repo=' + encodeURIComponent(repo));
      setFiles((f) => ({ ...f, [repo]: r }));
    } catch (e) {
      setFiles((f) => ({ ...f, [repo]: { error: errorMessage(t, e) } }));
    }
  };
  const add = (repoId: string, fileName: string) => post<{ id: string; displayName: string }>('/hub/add', { repoId, fileName });
  return { repos, searching, error, search, files, openRepo, add };
}
