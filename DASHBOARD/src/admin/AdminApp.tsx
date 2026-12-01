import { useEffect, useState } from 'react';
import { setForbiddenHandler, takeAdminKey, usePoll } from './adminApi';
import { Overview } from './pages/Overview';
import { AiPage } from './pages/AiPage';
import { DevicesPage } from './pages/DevicesPage';
import { HostChat } from './pages/HostChat';
import { UsagePage } from './pages/UsagePage';
import { SettingsPage } from './pages/SettingsPage';

const PAGES = [
  ['overview', 'Overview'],
  ['ai', 'AI'],
  ['devices', 'Devices'],
  ['chat', 'Chat'],
  ['usage', 'Usage'],
  ['settings', 'Settings'],
] as const;
export type Page = (typeof PAGES)[number][0];

function pageFromPath(): Page {
  const p = location.pathname.replace(/^\/admin\/?/, '').split('/')[0];
  return (PAGES.find(([id]) => id === p)?.[0] ?? 'overview') as Page;
}

export function AdminApp() {
  const [hasKey] = useState(() => !!takeAdminKey());
  const [forbidden, setForbidden] = useState(false);
  useEffect(() => setForbiddenHandler(() => setForbidden(true)), []);
  if (!hasKey || forbidden) return <NoAccess />;
  return <Shell />;
}

function Brand() {
  return (
    <div className="brand">
      <span className="brand-mark" aria-hidden />
      <span>Local AI Server</span>
    </div>
  );
}

function NoAccess() {
  return (
    <div className="center-page">
      <div className="card panel">
        <div style={{ marginBottom: 16 }}>
          <Brand />
        </div>
        <h1>Open the dashboard from the Local AI Server app on this computer</h1>
        <p className="muted">
          Management is only available on the host computer, through the link the Local AI Server app opens for you. Phones and other devices
          chat at the server’s main address after pairing.
        </p>
      </div>
    </div>
  );
}

function Shell() {
  const [page, setPage] = useState<Page>(pageFromPath);
  const [menu, setMenu] = useState(false);
  const pending = usePoll<unknown[]>('/pairing-requests', 3000);
  useEffect(() => {
    const onPop = () => setPage(pageFromPath());
    addEventListener('popstate', onPop);
    return () => removeEventListener('popstate', onPop);
  }, []);
  const go = (p: Page) => {
    setPage(p);
    setMenu(false);
    history.pushState(null, '', p === 'overview' ? '/admin' : `/admin/${p}`);
  };
  const waiting = pending.data?.length ?? 0;
  return (
    <div className="admin">
      <div className="mobile-top">
        <Brand />
        <button className="btn ghost" onClick={() => setMenu((m) => !m)} aria-expanded={menu}>
          ☰ Menu
        </button>
      </div>
      <nav className={'nav' + (menu ? ' open' : '')} aria-label="Dashboard">
        <Brand />
        {PAGES.map(([id, label]) => (
          <button key={id} className={page === id ? 'active' : ''} onClick={() => go(id)} aria-current={page === id ? 'page' : undefined}>
            {label}
            {id === 'devices' && waiting > 0 && (
              <span className="badge warn" style={{ marginLeft: 8 }}>
                {waiting} waiting
              </span>
            )}
          </button>
        ))}
        <div className="nav-foot">Host dashboard · this computer only</div>
      </nav>
      <main className={'main' + (page === 'chat' ? ' chat-page' : '')}>
        {page === 'overview' && <Overview go={go} />}
        {page === 'ai' && <AiPage />}
        {page === 'devices' && <DevicesPage />}
        {page === 'chat' && <HostChat />}
        {page === 'usage' && <UsagePage />}
        {page === 'settings' && <SettingsPage />}
      </main>
    </div>
  );
}
