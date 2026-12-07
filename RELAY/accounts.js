// Miles cloud — owner accounts for the online dashboard.
//
// An owner signs in with an email and a password and keeps a list of their AI computers. A computer is added once, from the link the Miles
// app opens ("Open online dashboard": /admin#host=…&key=…): the cloud checks the key with that computer, then keeps it encrypted
// (AES-256-GCM, ACCOUNT_SECRET). After that the owner manages the computer from any browser by signing in; the cloud adds the key to
// the owner's dashboard requests for that computer only. Phones are not affected: they still pair with the 8-character key.
//
// Storage: Postgres (DATABASE_URL). Without it, an in-memory store is used (local development and tests; accounts vanish on restart).
// Passwords: scrypt with a random salt. Sessions: a random 256-bit token in an HttpOnly cookie, stored only as a SHA-256 hash.
'use strict';

const crypto = require('node:crypto');
const fs = require('node:fs');
const path = require('node:path');

const COOKIE = 'miles_session';
const SESSION_DAYS = 30;
const EMAIL = /^[^\s@]{1,64}@[^\s@]{1,190}\.[^\s@]{2,24}$/;
const HOST_ID = /^[a-z2-7]{12}$/;
const SEED_FILE = process.env.SEED_FILE || path.join(__dirname, 'seed', 'demo-accounts.json');

// ---------------------------------------------------------------------------------------------------------------------------------
// secrets

function secretKey() {
  const s = process.env.ACCOUNT_SECRET;
  if (s && s.length >= 32) return crypto.createHash('sha256').update('miles-account:' + s).digest();
  console.warn('ACCOUNT_SECRET is not set (32+ characters): saved computers cannot be opened after a restart.');
  return crypto.randomBytes(32);
}
const KEY = secretKey();

function seal(text) {
  const iv = crypto.randomBytes(12);
  const c = crypto.createCipheriv('aes-256-gcm', KEY, iv);
  const body = Buffer.concat([c.update(text, 'utf8'), c.final()]);
  return Buffer.concat([iv, c.getAuthTag(), body]).toString('base64');
}

function open(sealed) {
  try {
    const raw = Buffer.from(sealed, 'base64');
    const d = crypto.createDecipheriv('aes-256-gcm', KEY, raw.subarray(0, 12));
    d.setAuthTag(raw.subarray(12, 28));
    return Buffer.concat([d.update(raw.subarray(28)), d.final()]).toString('utf8');
  } catch {
    return null; // another ACCOUNT_SECRET, or tampered
  }
}

const scrypt = (password, salt) => new Promise((ok, fail) =>
  crypto.scrypt(password.normalize('NFKC'), salt, 64, { N: 16384, r: 8, p: 1 }, (e, k) => (e ? fail(e) : ok(k))));

async function hashPassword(password) {
  const salt = crypto.randomBytes(16);
  return `scrypt$${salt.toString('base64')}$${(await scrypt(password, salt)).toString('base64')}`;
}

async function checkPassword(password, stored) {
  const [kind, salt, hash] = String(stored || '').split('$');
  if (kind !== 'scrypt' || !salt || !hash) return false;
  const got = await scrypt(password, Buffer.from(salt, 'base64'));
  const want = Buffer.from(hash, 'base64');
  return got.length === want.length && crypto.timingSafeEqual(got, want);
}
// compared against when the email is unknown, so both answers take the same time
let decoy;

const sha = (s) => crypto.createHash('sha256').update(s).digest('hex');

// ---------------------------------------------------------------------------------------------------------------------------------
// stores

function memoryStore() {
  const users = new Map(); const sessions = new Map(); const computers = new Map();
  let next = 1;
  return {
    kind: 'memory',
    async init() {},
    async userByEmail(email) { return [...users.values()].find((u) => u.email === email) || null; },
    async createUser(u) { const row = { id: next++, created_at: new Date(), ...u }; users.set(row.id, row); return row; },
    async createSession(hash, userId, expires) { sessions.set(hash, { user_id: userId, expires_at: expires }); },
    async session(hash) {
      const s = sessions.get(hash);
      if (!s || s.expires_at < new Date()) return null;
      const u = users.get(s.user_id);
      return u ? { id: u.id, email: u.email, name: u.name } : null;
    },
    async deleteSession(hash) { sessions.delete(hash); },
    async computers(userId) { return [...computers.values()].filter((c) => c.user_id === userId).sort((a, b) => a.created_at - b.created_at); },
    async computer(userId, hostId) { return computers.get(userId + '|' + hostId) || null; },
    async saveComputer(userId, hostId, name, sealedKey) {
      const k = userId + '|' + hostId;
      computers.set(k, { user_id: userId, host_id: hostId, name, admin_key: sealedKey, created_at: computers.get(k)?.created_at || new Date() });
    },
    async renameComputer(userId, hostId, name) { const c = computers.get(userId + '|' + hostId); if (c) c.name = name; return !!c; },
    async deleteComputer(userId, hostId) { return computers.delete(userId + '|' + hostId); },
  };
}

function postgresStore(url) {
  const { Pool } = require('pg');
  const internal = /\.railway\.internal[:/]/.test(url) || /@(localhost|127\.0\.0\.1)[:/]/.test(url);
  const pool = new Pool({ connectionString: url, max: 5, ssl: internal ? false : { rejectUnauthorized: false } });
  pool.on('error', (e) => console.error('database:', e.message));
  const one = async (sql, args) => (await pool.query(sql, args)).rows[0] || null;
  return {
    kind: 'postgres',
    async init() {
      await pool.query(`
        CREATE TABLE IF NOT EXISTS accounts (
          id            BIGSERIAL PRIMARY KEY,
          email         TEXT NOT NULL UNIQUE,
          name          TEXT NOT NULL,
          password_hash TEXT NOT NULL,
          demo          BOOLEAN NOT NULL DEFAULT FALSE,
          created_at    TIMESTAMPTZ NOT NULL DEFAULT now()
        );
        CREATE TABLE IF NOT EXISTS account_sessions (
          token_hash TEXT PRIMARY KEY,
          account_id BIGINT NOT NULL REFERENCES accounts(id) ON DELETE CASCADE,
          expires_at TIMESTAMPTZ NOT NULL,
          created_at TIMESTAMPTZ NOT NULL DEFAULT now()
        );
        CREATE INDEX IF NOT EXISTS account_sessions_expiry ON account_sessions (expires_at);
        CREATE TABLE IF NOT EXISTS account_computers (
          account_id BIGINT NOT NULL REFERENCES accounts(id) ON DELETE CASCADE,
          host_id    TEXT NOT NULL,
          name       TEXT NOT NULL,
          admin_key  TEXT NOT NULL,
          created_at TIMESTAMPTZ NOT NULL DEFAULT now(),
          PRIMARY KEY (account_id, host_id)
        );`);
      setInterval(() => pool.query('DELETE FROM account_sessions WHERE expires_at < now()').catch(() => {}), 3600_000).unref();
    },
    userByEmail: (email) => one('SELECT id, email, name, password_hash FROM accounts WHERE email = $1', [email]),
    createUser: (u) => one('INSERT INTO accounts (email, name, password_hash, demo) VALUES ($1, $2, $3, $4) RETURNING id, email, name',
      [u.email, u.name, u.password_hash, !!u.demo]),
    createSession: (hash, userId, expires) => pool.query('INSERT INTO account_sessions (token_hash, account_id, expires_at) VALUES ($1, $2, $3)', [hash, userId, expires]),
    session: (hash) => one(`SELECT a.id, a.email, a.name FROM account_sessions s JOIN accounts a ON a.id = s.account_id
                            WHERE s.token_hash = $1 AND s.expires_at > now()`, [hash]),
    deleteSession: (hash) => pool.query('DELETE FROM account_sessions WHERE token_hash = $1', [hash]),
    computers: async (userId) => (await pool.query(
      'SELECT host_id, name, admin_key, created_at FROM account_computers WHERE account_id = $1 ORDER BY created_at', [userId])).rows,
    computer: (userId, hostId) => one('SELECT host_id, name, admin_key FROM account_computers WHERE account_id = $1 AND host_id = $2', [userId, hostId]),
    saveComputer: (userId, hostId, name, sealedKey) => pool.query(
      `INSERT INTO account_computers (account_id, host_id, name, admin_key) VALUES ($1, $2, $3, $4)
       ON CONFLICT (account_id, host_id) DO UPDATE SET name = EXCLUDED.name, admin_key = EXCLUDED.admin_key`, [userId, hostId, name, sealedKey]),
    renameComputer: async (userId, hostId, name) =>
      (await pool.query('UPDATE account_computers SET name = $3 WHERE account_id = $1 AND host_id = $2', [userId, hostId, name])).rowCount > 0,
    deleteComputer: async (userId, hostId) =>
      (await pool.query('DELETE FROM account_computers WHERE account_id = $1 AND host_id = $2', [userId, hostId])).rowCount > 0,
  };
}

// ---------------------------------------------------------------------------------------------------------------------------------
// demo accounts (seed/demo-accounts.json): created once if missing, never overwritten

async function seed(store) {
  if (process.env.SEED_DEMO_ACCOUNTS === '0') return;
  let data;
  try { data = JSON.parse(fs.readFileSync(SEED_FILE, 'utf8')); } catch { return; }
  let added = 0;
  for (const a of data.accounts || []) {
    const email = String(a.email || '').trim().toLowerCase();
    if (!EMAIL.test(email) || !a.password || await store.userByEmail(email)) continue;
    const user = await store.createUser({ email, name: String(a.name || email).slice(0, 60), password_hash: await hashPassword(String(a.password)), demo: true });
    for (const c of a.computers || []) {
      if (HOST_ID.test(c.hostId)) await store.saveComputer(user.id, c.hostId, String(c.name || c.hostId).slice(0, 60), seal(crypto.randomBytes(24).toString('hex')));
    }
    added++;
  }
  if (added) console.log(`seeded ${added} demo account(s) from ${path.basename(SEED_FILE)}`);
}

// ---------------------------------------------------------------------------------------------------------------------------------
// HTTP

/**
 * @param ctx { readBody, json, error, clientIp, limited, isOnline(hostId), askHost(hostId, method, path, headers) → {status, body} }
 */
function create(ctx) {
  const store = process.env.DATABASE_URL ? postgresStore(process.env.DATABASE_URL) : memoryStore();
  if (store.kind === 'memory') console.warn('DATABASE_URL is not set: accounts are kept in memory only.');
  const ready = store.init().then(() => seed(store)).catch((e) => { console.error('accounts unavailable:', e.message); throw e; });
  ready.catch(() => {});

  function token(req) {
    for (const part of String(req.headers.cookie || '').split(';')) {
      const [k, ...v] = part.trim().split('=');
      if (k === COOKIE) return v.join('=');
    }
    return '';
  }

  /** The signed-in owner of this request, or null. */
  async function owner(req) {
    const t = token(req);
    if (!/^[A-Za-z0-9_-]{43}$/.test(t)) return null;
    try { await ready; return await store.session(sha(t)); } catch { return null; }
  }

  function cookie(req, value, maxAge) {
    const secure = req.headers['x-forwarded-proto'] === 'https' || !!req.socket.encrypted;
    return `${COOKIE}=${value}; Path=/; HttpOnly; SameSite=Lax; Max-Age=${maxAge}${secure ? '; Secure' : ''}`;
  }

  async function startSession(req, res, user, status = 200) {
    const t = crypto.randomBytes(32).toString('base64url');
    await store.createSession(sha(t), user.id, new Date(Date.now() + SESSION_DAYS * 86400_000));
    ctx.json(res, status, { user: { email: user.email, name: user.name } }, { 'set-cookie': cookie(req, t, SESSION_DAYS * 86400) });
  }

  async function body(req) {
    try { return JSON.parse((await ctx.readBody(req, 8192)).toString('utf8')) || {}; } catch { return null; }
  }

  async function listComputers(userId) {
    return (await store.computers(userId)).map((c) => ({ hostId: c.host_id, name: c.name, online: ctx.isOnline(c.host_id) }));
  }

  const cleanName = (s, fallback) => String(s || '').replace(/[\u0000-\u001f]/g, '').trim().slice(0, 60) || fallback;

  /** Handles /api/account/… Returns false when the path is not an account route. */
  async function handle(req, res, p) {
    if (!p.startsWith('/api/account/')) return false;
    const route = req.method + ' ' + p.slice('/api/account'.length);
    // a custom header cannot be sent cross-site without a CORS preflight this server never grants: blocks login CSRF and the like
    if (req.method !== 'GET' && req.headers['x-miles-account'] !== '1') return ctx.error(res, 403, 'FORBIDDEN', 'Missing request header.'), true;
    try { await ready; } catch { return ctx.error(res, 503, 'ACCOUNTS_UNAVAILABLE', 'Accounts are not available right now. Try again later.'), true; }
    const ip = ctx.clientIp(req);

    if (route === 'POST /register') {
      const wait = ctx.limited('register', ip, 5, 3600_000);
      if (wait) return ctx.error(res, 429, 'RATE_LIMITED', 'Too many new accounts from this network. Try again later.', { 'retry-after': String(wait) }), true;
      const b = await body(req);
      const email = String(b?.email || '').trim().toLowerCase();
      const password = String(b?.password || '');
      if (!EMAIL.test(email)) return ctx.error(res, 400, 'EMAIL_INVALID', 'Enter a valid email address.'), true;
      if (password.length < 8 || password.length > 200) return ctx.error(res, 400, 'PASSWORD_WEAK', 'Use a password of at least 8 characters.'), true;
      if (await store.userByEmail(email)) return ctx.error(res, 409, 'EMAIL_TAKEN', 'An account with this email already exists. Sign in instead.'), true;
      const user = await store.createUser({ email, name: cleanName(b?.name, email.split('@')[0]), password_hash: await hashPassword(password) });
      await startSession(req, res, user, 201);
      return true;
    }

    if (route === 'POST /login') {
      const b = await body(req);
      const email = String(b?.email || '').trim().toLowerCase();
      const wait = ctx.limited('login', ip, 20, 15 * 60_000) || ctx.limited('login-email', email, 10, 15 * 60_000);
      if (wait) return ctx.error(res, 429, 'RATE_LIMITED', 'Too many sign-in attempts. Wait a few minutes and try again.', { 'retry-after': String(wait) }), true;
      const user = EMAIL.test(email) ? await store.userByEmail(email) : null;
      decoy ??= await hashPassword(crypto.randomBytes(16).toString('hex'));
      const ok = await checkPassword(String(b?.password || ''), user ? user.password_hash : decoy);
      if (!user || !ok) return ctx.error(res, 401, 'LOGIN_FAILED', 'The email or password is not correct.'), true;
      await startSession(req, res, user);
      return true;
    }

    if (route === 'POST /logout') {
      const t = token(req);
      if (t) await store.deleteSession(sha(t)).catch(() => {});
      ctx.json(res, 200, { ok: true }, { 'set-cookie': cookie(req, '', 0) });
      return true;
    }

    const user = await owner(req);
    if (!user) return ctx.error(res, 401, 'SIGNED_OUT', 'Sign in to continue.'), true;

    if (route === 'GET /me') return ctx.json(res, 200, { user: { email: user.email, name: user.name }, computers: await listComputers(user.id) }), true;

    // add (or refresh the key of) a computer: the key must work on that computer right now
    if (route === 'POST /computers') {
      const b = await body(req);
      const hostId = String(b?.hostId || '');
      const key = String(b?.key || '');
      if (!HOST_ID.test(hostId) || key.length < 16 || key.length > 200) return ctx.error(res, 400, 'LINK_INVALID', 'That is not a dashboard link.'), true;
      if (!ctx.isOnline(hostId)) return ctx.error(res, 503, 'HOST_OFFLINE', 'That computer is not connected right now. Start Miles on it and try again.'), true;
      const check = await ctx.askHost(hostId, 'GET', '/api/admin/overview', { 'x-admin-key': key });
      if (check.status !== 200) return ctx.error(res, 403, 'ADMIN_ONLY', 'That computer did not accept the link. Open it again from the Miles app.'), true;
      let serverName = '';
      try { serverName = JSON.parse(check.body).serverName || ''; } catch { /* keep default */ }
      await store.saveComputer(user.id, hostId, cleanName(b?.name, cleanName(serverName, 'My computer')), seal(key));
      return ctx.json(res, 200, { computers: await listComputers(user.id) }), true;
    }

    const cm = /^(PATCH|DELETE) \/computers\/([a-z2-7]{12})$/.exec(route);
    if (cm && cm[1] === 'PATCH') {
      const b = await body(req);
      const ok = await store.renameComputer(user.id, cm[2], cleanName(b?.name, ''));
      return (ok ? ctx.json(res, 200, { computers: await listComputers(user.id) }) : ctx.error(res, 404, 'NOT_FOUND', 'Not found.')), true;
    }
    if (cm && cm[1] === 'DELETE') {
      await store.deleteComputer(user.id, cm[2]);
      return ctx.json(res, 200, { computers: await listComputers(user.id) }), true;
    }
    ctx.error(res, 404, 'NOT_FOUND', 'Not found.');
    return true;
  }

  /**
   * The management key for a dashboard request sent by a signed-in owner (header X-Miles-Account: 1, never sent cross-site) to one of
   * their computers, or null.
   */
  async function adminKeyFor(req, hostId) {
    if (req.headers['x-miles-account'] !== '1') return null;
    const user = await owner(req);
    if (!user) return null;
    const c = await store.computer(user.id, hostId).catch(() => null);
    return c ? open(c.admin_key) : null;
  }

  return { handle, adminKeyFor, ready, store };
}

module.exports = { create, hashPassword, checkPassword, seal, open };
