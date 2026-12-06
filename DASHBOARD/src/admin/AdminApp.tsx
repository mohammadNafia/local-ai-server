import { useEffect, useState } from 'react';
import { applyAdminLink, setForbiddenHandler, signOutAdmin, takeAdminKey, usePoll } from './adminApi';
import { inCloud } from '../shared/cloud';
import { useI18n, type Key } from '../shared/i18n';
import { LangSwitch } from '../shared/LangSwitch';
import { Overview } from './pages/Overview';
import { ModelsPage } from './models/ModelsPage';
import { DevicesPage } from './pages/DevicesPage';
import { HostChat } from './pages/HostChat';
import { UsagePage } from './pages/UsagePage';
import { SettingsPage } from './pages/SettingsPage';

const PAGES = [
  ['overview', 'nav.overview', '⌂'],
  ['models', 'nav.models', '◈'],
  ['chat', 'nav.chat', '💬'],
  ['devices', 'nav.devices', '▭'],
  ['usage', 'nav.usage', '▥'],
  ['settings', 'nav.settings', '⚙'],
] as const satisfies readonly (readonly [string, Key, string])[];
export type Page = (typeof PAGES)[number][0];

function pageFromPath(): Page {
  let p = location.pathname.replace(/^\/admin\/?/, '').split('/')[0];
  if (p === 'ai') p = 'models'; // the old "AI" page address keeps working
  return (PAGES.find(([id]) => id === p)?.[0] ?? 'overview') as Page;
}

export function AdminApp() {
  const [hasKey] = useState(() => !!takeAdminKey());
  const [forbidden, setForbidden] = useState(false);
  useEffect(() => setForbiddenHandler(() => setForbidden(true)), []);
  if (!hasKey || forbidden) return inCloud() ? <CloudSignIn rejected={forbidden} /> : <NoAccess />;
  return <Shell />;
}

export function Brand() {
  const { t } = useI18n();
  return (
    <div className="brand">
      <span className="brand-mark" aria-hidden />
      <span lang="en">{t('app.name')}</span>
    </div>
  );
}

function NoAccess() {
  const { t } = useI18n();
  return (
    <div className="center-page">
      <div className="card panel stack">
        <div className="spread">
          <Brand />
          <LangSwitch />
        </div>
        <h1 style={{ fontSize: 26 }}>{t('access.title')}</h1>
        <p className="muted">{t('access.body')}</p>
      </div>
    </div>
  );
}

/** The online dashboard: the owner pastes the private link from the Local AI Server app (tray menu → "Copy online dashboard link"). */
function CloudSignIn({ rejected }: { rejected: boolean }) {
  const { t } = useI18n();
  const [link, setLink] = useState('');
  const [error, setError] = useState<Key | null>(rejected ? 'cloud.rejected' : null);
  function submit(e: React.FormEvent) {
    e.preventDefault();
    signOutAdmin();
    if (applyAdminLink(link.trim())) location.reload();
    else setError('cloud.notLink');
  }
  return (
    <div className="center-page">
      <form className="card panel stack" onSubmit={submit}>
        <div className="spread">
          <Brand />
          <LangSwitch />
        </div>
        <div>
          <h1 style={{ fontSize: 26 }}>{t('cloud.title')}</h1>
          <p className="muted">{t('cloud.body')}</p>
        </div>
        <label className="field">
          <span>{t('cloud.field')}</span>
          <input type="password" dir="ltr" autoComplete="off" value={link} onChange={(e) => setLink(e.target.value)} placeholder="https://…/admin#host=…&key=…" />
        </label>
        {error && <div className="alert error">{t(error)}</div>}
        <button className="btn primary block" type="submit" disabled={!link.trim()}>
          {t('cloud.open')}
        </button>
        <p className="muted small">
          {t('cloud.chatLink')} <a href="/app">{t('cloud.chatLinkA')}</a>
        </p>
      </form>
    </div>
  );
}

function Shell() {
  const { t } = useI18n();
  const [page, setPage] = useState<Page>(pageFromPath);
  const [menu, setMenu] = useState(false);
  const pending = usePoll<unknown[]>('/pairing-requests', 3000);
  useEffect(() => {
    const onPop = () => setPage(pageFromPath());
    addEventListener('popstate', onPop);
    return () => removeEventListener('popstate', onPop);
  }, []);
  const go = (p: Page, hash = '') => {
    setPage(p);
    setMenu(false);
    history.pushState(null, '', (p === 'overview' ? '/admin' : `/admin/${p}`) + hash);
  };
  const waiting = pending.data?.length ?? 0;
  return (
    <div className="admin">
      <div className="mobile-top">
        <Brand />
        <div className="row">
          <LangSwitch />
          <button className="btn quiet small" onClick={() => setMenu((m) => !m)} aria-expanded={menu}>
            ☰ {t('nav.menu')}
          </button>
        </div>
      </div>
      <nav className={'nav' + (menu ? ' open' : '')} aria-label={t('nav.label')}>
        <Brand />
        {PAGES.map(([id, label, icon]) => (
          <button
            key={id}
            className={'nav-item' + (page === id ? ' active' : '')}
            onClick={() => go(id)}
            aria-current={page === id ? 'page' : undefined}
          >
            <span className="nav-icon" aria-hidden>
              {icon}
            </span>
            {t(label)}
            {id === 'devices' && waiting > 0 && (
              <span className="badge warn" style={{ marginInlineStart: 'auto' }}>
                {t('nav.waiting', { n: waiting })}
              </span>
            )}
          </button>
        ))}
        <div className="nav-foot">
          <LangSwitch />
          <span>{t('nav.foot')}</span>
        </div>
      </nav>
      <main className={'main' + (page === 'chat' ? ' chat-page' : '')}>
        {page === 'overview' && <Overview go={go} />}
        {page === 'models' && <ModelsPage />}
        {page === 'devices' && <DevicesPage />}
        {page === 'chat' && <HostChat />}
        {page === 'usage' && <UsagePage />}
        {page === 'settings' && <SettingsPage />}
      </main>
    </div>
  );
}
