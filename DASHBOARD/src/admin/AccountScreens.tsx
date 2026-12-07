import { useState } from 'react';
import { ApiError } from '../shared/api';
import { useI18n, type Key } from '../shared/i18n';
import { LangSwitch } from '../shared/LangSwitch';
import * as Acct from './account';
import { applyAdminLink, errorText, linkedComputer, openAccountComputer, signOutAdmin } from './adminApi';

/** Shared header of the signed-out pages (brand + language). */
function Top({ brand }: { brand: React.ReactNode }) {
  return (
    <div className="spread">
      {brand}
      <LangSwitch />
    </div>
  );
}

/**
 * The online dashboard's front door: sign in or create an account. A private dashboard link (the old way, and what the Miles app opens)
 * still works from the fold-out at the bottom.
 */
export function AccountGate({ brand, notice, onSignedIn }: { brand: React.ReactNode; notice?: Key | null; onSignedIn: () => void }) {
  const { t } = useI18n();
  const [mode, setMode] = useState<'in' | 'up'>('in');
  const [name, setName] = useState('');
  const [email, setEmail] = useState('');
  const [password, setPassword] = useState('');
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const [link, setLink] = useState('');

  async function submit(e: React.FormEvent) {
    e.preventDefault();
    setBusy(true);
    setError(null);
    try {
      if (mode === 'in') await Acct.login(email.trim(), password);
      else await Acct.register(name.trim(), email.trim(), password);
      onSignedIn();
    } catch (err) {
      setError(err instanceof ApiError ? err.message : errorText(err));
    } finally {
      setBusy(false);
    }
  }

  function openLink(e: React.FormEvent) {
    e.preventDefault();
    signOutAdmin();
    if (applyAdminLink(link.trim())) location.reload();
    else setError(t('cloud.notLink'));
  }

  return (
    <div className="center-page">
      <div className="card panel stack">
        <Top brand={brand} />
        <div className="tabs" role="tablist" style={{ marginBottom: 0 }}>
          {(['in', 'up'] as const).map((m) => (
            <button key={m} role="tab" type="button" aria-selected={mode === m} className={mode === m ? 'active' : ''} onClick={() => { setMode(m); setError(null); }}>
              {t(m === 'in' ? 'acct.tabSignIn' : 'acct.tabRegister')}
            </button>
          ))}
        </div>
        <div>
          <h1 style={{ fontSize: 24 }}>{t(mode === 'in' ? 'acct.signInTitle' : 'acct.registerTitle')}</h1>
          <p className="muted">{t(mode === 'in' ? 'acct.signInBody' : 'acct.registerBody')}</p>
        </div>
        {notice && <div className="alert info">{t(notice)}</div>}
        <form className="stack" onSubmit={submit}>
          {mode === 'up' && (
            <label className="field">
              <span>{t('acct.name')}</span>
              <input value={name} onChange={(e) => setName(e.target.value)} autoComplete="name" maxLength={60} />
            </label>
          )}
          <label className="field">
            <span>{t('acct.email')}</span>
            <input type="email" dir="ltr" required value={email} onChange={(e) => setEmail(e.target.value)} autoComplete="email" />
          </label>
          <label className="field">
            <span>{t('acct.password')}</span>
            <input type="password" dir="ltr" required minLength={mode === 'up' ? 8 : 1} value={password} onChange={(e) => setPassword(e.target.value)}
              autoComplete={mode === 'in' ? 'current-password' : 'new-password'} />
            {mode === 'up' && <small>{t('acct.passwordHint')}</small>}
          </label>
          {error && <div className="alert error" role="alert">{error}</div>}
          <button className="btn primary block" type="submit" disabled={busy || !email || !password}>
            {busy ? t('acct.working') : t(mode === 'in' ? 'acct.signIn' : 'acct.create')}
          </button>
        </form>
        <details>
          <summary className="muted small" style={{ cursor: 'pointer' }}>{t('acct.orLink')}</summary>
          <form className="stack" onSubmit={openLink} style={{ marginTop: 10 }}>
            <label className="field">
              <span>{t('cloud.field')}</span>
              <input type="password" dir="ltr" autoComplete="off" value={link} onChange={(e) => setLink(e.target.value)} placeholder="https://…/admin#host=…&key=…" />
            </label>
            <button className="btn block" type="submit" disabled={!link.trim()}>{t('cloud.open')}</button>
          </form>
        </details>
        <p className="muted small">
          {t('cloud.chatLink')} <a href="/app">{t('cloud.chatLinkA')}</a> · {t('acct.noApp')} <a href="/download/windows" download>{t('acct.download')}</a>
        </p>
      </div>
    </div>
  );
}

/** The signed-in owner's computers: open, rename, remove. */
export function ComputersPage({ brand, me, notice, onChanged, onOpen, onSignOut }: {
  brand: React.ReactNode; me: Acct.Me; notice?: Key | null; onChanged: (c: Acct.SavedComputer[]) => void; onOpen: () => void; onSignOut: () => void;
}) {
  const { t } = useI18n();
  const [error, setError] = useState<string | null>(null);

  async function run(f: () => Promise<{ computers: Acct.SavedComputer[] }>) {
    setError(null);
    try { onChanged((await f()).computers); } catch (e) { setError(errorText(e)); }
  }

  return (
    <div className="center-page">
      <div className="card panel stack" style={{ maxWidth: 560 }}>
        <Top brand={brand} />
        <div className="spread">
          <span className="muted small">{t('acct.signedInAs', { name: me.user.name })}</span>
          <button className="btn quiet small" onClick={onSignOut}>{t('acct.signOut')}</button>
        </div>
        <div>
          <h1 style={{ fontSize: 24 }}>{t('acct.computersTitle')}</h1>
          <p className="muted">{t('acct.computersBody')}</p>
        </div>
        {notice && <div className="alert warn">{t(notice)}</div>}
        {error && <div className="alert error" role="alert">{error}</div>}
        {me.computers.length === 0 && (
          <div className="alert info">
            <strong>{t('acct.empty')}</strong> {t('acct.howToAdd')}
          </div>
        )}
        <ul className="stack" style={{ listStyle: 'none', padding: 0, margin: 0 }}>
          {me.computers.map((c) => (
            <li key={c.hostId} className="card" style={{ padding: '12px 14px', display: 'flex', gap: 12, alignItems: 'center', flexWrap: 'wrap' }}>
              <div style={{ flex: 1, minWidth: 160 }}>
                <strong>{c.name}</strong>
                <div className="muted small">
                  <span className={'badge ' + (c.online ? 'ok' : '')}>{t(c.online ? 'acct.online' : 'acct.offline')}</span>{' '}
                  <code dir="ltr">{c.hostId}</code>
                </div>
              </div>
              <button className="btn primary small" disabled={!c.online} title={c.online ? undefined : t('acct.offlineNow')}
                onClick={() => { openAccountComputer(c.hostId); onOpen(); }}>
                {t('acct.manage')}
              </button>
              <button className="btn quiet small" onClick={() => {
                const name = prompt(t('acct.renamePrompt'), c.name);
                if (name && name.trim() && name.trim() !== c.name) run(() => Acct.renameComputer(c.hostId, name.trim()));
              }}>{t('acct.rename')}</button>
              <button className="btn quiet small" onClick={() => {
                if (confirm(t('acct.removeConfirm', { name: c.name }))) run(() => Acct.removeComputer(c.hostId));
              }}>{t('acct.remove')}</button>
            </li>
          ))}
        </ul>
        {me.computers.length > 0 && <p className="muted small">{t('acct.howToAdd')}</p>}
      </div>
    </div>
  );
}

/** Shown above the dashboard opened from a private link: save this computer to the account (or sign in to do so). */
export function SaveComputerBanner({ signedIn, onSaved, onWantSignIn }: { signedIn: boolean; onSaved: () => void; onWantSignIn: () => void }) {
  const { t } = useI18n();
  const [state, setState] = useState<'idle' | 'busy' | 'done'>('idle');
  const [error, setError] = useState<string | null>(null);
  const link = linkedComputer();
  if (!link || state === 'done') return state === 'done' ? <div className="alert ok">{t('acct.saved')}</div> : null;
  return (
    <div className="alert info" style={{ display: 'flex', gap: 12, alignItems: 'center', flexWrap: 'wrap', marginBottom: 16 }}>
      <div style={{ flex: 1, minWidth: 220 }}>
        <strong>{t('acct.saveTitle')}</strong> {signedIn ? t('acct.saveBody') : t('acct.signInToSave')}
        {error && <div style={{ marginTop: 6 }}>{error}</div>}
      </div>
      {signedIn ? (
        <button className="btn primary small" disabled={state === 'busy'} onClick={async () => {
          setState('busy');
          setError(null);
          try {
            await Acct.saveComputer(link.hostId, link.key);
            openAccountComputer(link.hostId);
            setState('done');
            onSaved();
          } catch (e) {
            setError(errorText(e));
            setState('idle');
          }
        }}>{t('acct.save')}</button>
      ) : (
        <button className="btn small" onClick={onWantSignIn}>{t('acct.tabSignIn')}</button>
      )}
    </div>
  );
}
