import { useCallback, useEffect, useState } from 'react';
import { isAccountMode, setForbiddenHandler, signOutAdmin, takeAdminKey, usePoll } from './adminApi';
import * as Acct from './account';
import { AccountGate, ComputersPage, SaveComputerBanner } from './AccountScreens';
import { inCloud } from '../shared/cloud';
import { useI18n, type Key } from '../shared/i18n';
import { LangSwitch } from '../shared/LangSwitch';
import { Overview } from './pages/Overview';
import { ModelsPage } from './models/ModelsPage';
import { DevicesPage } from './pages/DevicesPage';
import { HostChat } from './pages/HostChat';
import { UsagePage } from './pages/UsagePage';
import { SettingsPage } from './pages/SettingsPage';
import * as I from '../shared/icons';

const PAGES = [
  ['overview', 'nav.overview', I.House],
  ['models', 'nav.models', I.Stack],
  ['chat', 'nav.chat', I.ChatCircleText],
  ['devices', 'nav.devices', I.DeviceMobile],
  ['usage', 'nav.usage', I.ChartBar],
  ['settings', 'nav.settings', I.GearSix],
] as const satisfies readonly (readonly [string, Key, I.IconType])[];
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
  if (inCloud()) return <CloudApp />;
  if (!hasKey || forbidden) return <NoAccess />;
  return <Shell />;
}

/**
 * The online dashboard: an owner signs in (or creates an account), picks one of their saved computers and manages it. A private link
 * from the Miles app still opens a computer directly, and offers to save it to the account.
 */
function CloudApp() {
  const [access, setAccess] = useState(() => takeAdminKey()); // 'account', a key from a link, or null
  const [me, setMe] = useState<Acct.Me | null | undefined>(undefined); // undefined while loading, null when signed out
  const [notice, setNotice] = useState<Key | null>(null);
  const [wantSignIn, setWantSignIn] = useState(false);

  const loadMe = useCallback(async () => {
    try {
      setMe(await Acct.me());
    } catch {
      setMe(null); // signed out (or the cloud is unreachable: the sign-in page says so when used)
    }
  }, []);
  useEffect(() => { loadMe(); }, [loadMe]);
  // a dashboard link opened in a tab that already shows this page only changes the fragment
  useEffect(() => {
    const onHash = () => { if (location.hash.includes('key=')) { const k = takeAdminKey(); if (k) { setNotice(null); setAccess(k); } } };
    addEventListener('hashchange', onHash);
    return () => removeEventListener('hashchange', onHash);
  }, []);
  useEffect(() => setForbiddenHandler(() => {
    // the computer refused the access: a saved key that no longer works, or a link that no longer works
    setNotice(isAccountMode() ? 'acct.keyChanged' : 'cloud.rejected');
    signOutAdmin();
    setAccess(null);
  }), []);

  const signOut = async () => {
    await Acct.logout().catch(() => {});
    signOutAdmin();
    setAccess(null);
    setMe(null);
    setNotice(null);
  };
  const toComputers = () => {
    signOutAdmin();
    setAccess(null);
    setNotice(null);
    loadMe();
    history.pushState(null, '', '/admin');
  };

  if (me === undefined) return <div className="center-page"><div className="spinner" aria-hidden /></div>;

  if (wantSignIn || (!access && !me))
    return <AccountGate brand={<Brand />} notice={wantSignIn ? 'acct.signInToSave' : notice}
      onSignedIn={() => { setWantSignIn(false); setNotice(null); loadMe(); }} />;

  if (!access)
    return <ComputersPage brand={<Brand />} me={me!} notice={notice} onChanged={(computers) => setMe({ ...me!, computers })}
      onOpen={() => { setNotice(null); setAccess('account'); }} onSignOut={signOut} />;

  return (
    <Shell
      top={access !== 'account' && <SaveComputerBanner signedIn={!!me} onSaved={() => { setAccess('account'); loadMe(); }} onWantSignIn={() => setWantSignIn(true)} />}
      account={me ? { name: me.user.name, onComputers: toComputers, onSignOut: signOut } : undefined}
    />
  );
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

type AccountNav = { name: string; onComputers: () => void; onSignOut: () => void };

function Shell({ top, account }: { top?: React.ReactNode; account?: AccountNav } = {}) {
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
            <I.List weight="bold" /> {t('nav.menu')}
          </button>
        </div>
      </div>
      <nav className={'nav' + (menu ? ' open' : '')} aria-label={t('nav.label')}>
        <Brand />
        {PAGES.map(([id, label, Icon]) => (
          <button
            key={id}
            className={'nav-item' + (page === id ? ' active' : '')}
            onClick={() => go(id)}
            aria-current={page === id ? 'page' : undefined}
          >
            <span className="nav-icon" aria-hidden>
              <Icon weight={page === id ? 'fill' : 'regular'} />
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
          {account && (
            <div className="stack" style={{ gap: 6, marginBottom: 8 }}>
              <span className="small">{t('acct.signedInAs', { name: account.name })}</span>
              <div className="row" style={{ gap: 6, flexWrap: 'wrap' }}>
                <button className="btn quiet small" onClick={account.onComputers}>{t('acct.myComputers')}</button>
                <button className="btn quiet small" onClick={account.onSignOut}>{t('acct.signOut')}</button>
              </div>
            </div>
          )}
          <LangSwitch />
          <span>{t('nav.foot')}</span>
        </div>
      </nav>
      <main className={'main' + (page === 'chat' ? ' chat-page' : '')}>
        {top}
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
