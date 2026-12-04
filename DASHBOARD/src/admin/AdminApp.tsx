import { useEffect, useState } from 'react';
import { applyAdminLink, setForbiddenHandler, signOutAdmin, takeAdminKey, usePoll } from './adminApi';
import { inCloud } from '../shared/cloud';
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
  if (!hasKey || forbidden) return inCloud() ? <CloudSignIn rejected={forbidden} /> : <NoAccess />;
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

/** The online dashboard: the owner pastes the private link from the Local AI Server app (tray menu → "Copy online dashboard link"). */
function CloudSignIn({ rejected }: { rejected: boolean }) {
  const [link, setLink] = useState('');
  const [error, setError] = useState<string | null>(
    rejected ? 'This link no longer works, or managing from the online dashboard is switched off on that computer.' : null,
  );
  function submit(e: React.FormEvent) {
    e.preventDefault();
    signOutAdmin();
    if (applyAdminLink(link.trim())) location.reload();
    else setError('That is not a dashboard link. Copy it again from the Local AI Server app.');
  }
  return (
    <div className="center-page">
      <form className="card panel stack" onSubmit={submit}>
        <Brand />
        <div>
          <h1>Manage your AI computer</h1>
          <p className="muted">
            On the computer that runs Local AI Server, open the tray menu and choose <strong>Open online dashboard</strong>, or
            <strong> Copy online dashboard link</strong> and paste it here. The link is private: anyone who has it can manage that computer.
          </p>
        </div>
        <label className="field">
          <span>Private dashboard link</span>
          <input type="password" autoComplete="off" value={link} onChange={(e) => setLink(e.target.value)} placeholder="https://…/admin#host=…&key=…" />
        </label>
        {error && <div className="alert error">{error}</div>}
        <button className="btn primary block" type="submit" disabled={!link.trim()}>Open dashboard</button>
        <p className="muted small">Looking for the chat? <a href="/app">Open the device app</a>.</p>
      </form>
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
