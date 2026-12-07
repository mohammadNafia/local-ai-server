// Local AI Server — cloud.
//
// Hosts everything except the AI: the landing page (/), the device app (/app, /pair), the host dashboard (/admin), the documentation
// (/DOCS) and the API gateway. The AI model, chats and paired devices stay on each owner's PC.
//
// Any PC running Local AI Server dials OUT to this cloud over one WebSocket (wss://…/_lai/host) and presents its own host secret; the cloud
// derives the PC's public host id from it (no accounts, nobody can attach as someone else's PC). Requests for /h/<hostId>/api/… and
// /h/<hostId>/v1/… are forwarded down that PC's tunnel and the response is streamed back (Server-Sent Events included).
//
// A phone needs only the pairing key: the PC publishes the key on its screen, POST /api/resolve turns the key into the host id.
'use strict';

const http = require('node:http');
const fs = require('node:fs');
const path = require('node:path');
const crypto = require('node:crypto');
const { WebSocketServer } = require('ws');
const Accounts = require('./accounts');

const PORT = Number(process.env.PORT || 8080);
const JOIN_TOKEN = process.env.HOST_JOIN_TOKEN || '';      // optional: a private cloud only accepts PCs that know it
const WEB_DIR = process.env.WEB_DIR || path.join(__dirname, 'public', 'web');          // DASHBOARD build (index.html, admin.html, assets/)
const LANDING_DIR = process.env.LANDING_DIR || path.join(__dirname, 'public', 'landing'); // LANDING-PAGE
const DOCS_DIR = process.env.DOCS_DIR || path.join(__dirname, 'public', 'docs');         // DOCS + README.md
const DOWNLOAD_DIR = process.env.DOWNLOAD_DIR || path.join(__dirname, 'public', 'download'); // the Windows app, built from source with this image
const WINDOWS_APP = 'Miles-Setup.exe';
const MAX_BODY = 1_000_000;            // same limit as the server
const MAX_IN_FLIGHT_PER_HOST = 64;
const HEAD_TIMEOUT_MS = 15 * 60_000;   // non-streaming chat can take a while before the first byte

/** hostId -> { ws, since, pending: Map<id, {res, timer, headSent}> } */
const hosts = new Map();
/** pairing key -> { hostId, exp } */
const keys = new Map();

const FORWARD_REQUEST = new Set([
  'accept', 'accept-language', 'authorization', 'cache-control', 'content-type', 'if-modified-since', 'if-none-match', 'user-agent', 'x-admin-key',
]);
const DROP_RESPONSE = new Set(['connection', 'content-length', 'keep-alive', 'transfer-encoding', 'upgrade', 'server']);
const KEY_ALPHABET = /^[23456789ABCDEFGHJKMNPQRSTUVWXYZ]{8}$/;
const CSP = "default-src 'self'; img-src 'self' data:; style-src 'self' 'unsafe-inline'; script-src 'self'; connect-src 'self'; frame-ancestors 'none'; base-uri 'none'; form-action 'self'";

// ---------------------------------------------------------------------------------------------------------------------------------
// helpers

/** Same formula as HostIdentity.IdFor on the PC: base32(sha256("lai-host-id:" + secret)) lower-case, first 12 characters. */
function hostIdFor(secret) {
  const hash = crypto.createHash('sha256').update('lai-host-id:' + secret).digest();
  const alphabet = 'abcdefghijklmnopqrstuvwxyz234567';
  let out = '';
  for (let i = 0; i < 12; i++) {
    const bit = i * 5;
    const v = (((hash[bit >> 3] << 8) | hash[(bit >> 3) + 1]) >> (11 - (bit % 8))) & 31;
    out += alphabet[v];
  }
  return out;
}

function safeEqual(a, b) {
  const x = Buffer.from(String(a)), y = Buffer.from(String(b));
  return x.length === y.length && crypto.timingSafeEqual(x, y);
}

// the platform's edge proxy sets X-Real-IP; in X-Forwarded-For only the LAST entry is added by the proxy (earlier ones are client-supplied)
function clientIp(req) {
  const real = String(req.headers['x-real-ip'] || '').trim();
  const fwd = String(req.headers['x-forwarded-for'] || '').split(',').map((s) => s.trim()).filter(Boolean).pop();
  return real || fwd || req.socket.remoteAddress || '';
}

function securityHeaders(extra = {}) {
  return {
    'x-content-type-options': 'nosniff', 'x-frame-options': 'DENY', 'referrer-policy': 'no-referrer',
    'strict-transport-security': 'max-age=31536000', 'content-security-policy': CSP, ...extra,
  };
}

function json(res, status, body, extra = {}) {
  res.writeHead(status, securityHeaders({ 'content-type': 'application/json; charset=utf-8', 'cache-control': 'no-store', ...extra }));
  res.end(JSON.stringify(body));
}

const error = (res, status, code, message, extra) => json(res, status, { error: { code, message } }, extra);

/** Small fixed-window limiter: name+ip -> {count, reset}. */
const buckets = new Map();
function limited(name, ip, max, windowMs) {
  const k = name + '|' + ip;
  const now = Date.now();
  let b = buckets.get(k);
  if (!b || b.reset < now) { b = { count: 0, reset: now + windowMs }; buckets.set(k, b); }
  b.count++;
  return b.count > max ? Math.ceil((b.reset - now) / 1000) : 0;
}
setInterval(() => {
  const now = Date.now();
  for (const [k, b] of buckets) if (b.reset < now) buckets.delete(k);
  for (const [k, v] of keys) if (Date.parse(v.exp) < now) keys.delete(k);
}, 60_000).unref();

function readBody(req, max) {
  return new Promise((resolve, reject) => {
    const chunks = [];
    let size = 0;
    req.on('data', (c) => {
      size += c.length;
      if (size > max) { reject(new Error('too large')); req.destroy(); return; }
      chunks.push(c);
    });
    req.on('end', () => resolve(Buffer.concat(chunks)));
    req.on('error', reject);
  });
}

// ---------------------------------------------------------------------------------------------------------------------------------
// static files

const TYPES = {
  '.html': 'text/html; charset=utf-8', '.js': 'text/javascript; charset=utf-8', '.css': 'text/css; charset=utf-8', '.json': 'application/json',
  '.png': 'image/png', '.jpg': 'image/jpeg', '.svg': 'image/svg+xml', '.ico': 'image/x-icon', '.webp': 'image/webp', '.woff2': 'font/woff2',
  '.md': 'text/plain; charset=utf-8', '.txt': 'text/plain; charset=utf-8',
};

function fileIn(root, urlPath) {
  let rel;
  try { rel = decodeURIComponent(urlPath); } catch { return null; }
  const full = path.resolve(root, '.' + path.posix.normalize('/' + rel));
  if (!full.startsWith(path.resolve(root) + path.sep)) return null;
  try { return fs.statSync(full).isFile() ? full : null; } catch { return null; }
}

/** HTML pages get a marker so the shared web app knows it runs in the cloud (and must address a PC as /h/<id>). */
function sendFile(req, res, file, { html = false, immutable = false } = {}) {
  const type = TYPES[path.extname(file).toLowerCase()] || 'application/octet-stream';
  const headers = securityHeaders({
    'content-type': type,
    'cache-control': immutable ? 'public, max-age=31536000, immutable' : html ? 'no-cache' : 'public, max-age=3600',
  });
  if (html) {
    const text = fs.readFileSync(file, 'utf8').replace('<head>', '<head>\n    <meta name="lai-cloud" content="1">');
    res.writeHead(200, headers);
    return res.end(req.method === 'HEAD' ? undefined : text);
  }
  res.writeHead(200, headers);
  if (req.method === 'HEAD') return res.end();
  fs.createReadStream(file).pipe(res);
}

/** Size and SHA-256 of the Windows app, computed once (the landing page shows them next to the download button). */
let downloadInfo;
function windowsDownload() {
  if (downloadInfo !== undefined) return downloadInfo;
  const file = path.join(DOWNLOAD_DIR, WINDOWS_APP);
  try {
    const bytes = fs.readFileSync(file);
    downloadInfo = { file, name: WINDOWS_APP, bytes: bytes.length, sha256: crypto.createHash('sha256').update(bytes).digest('hex') };
  } catch {
    downloadInfo = null;
  }
  return downloadInfo;
}

function serveDownload(req, res, p) {
  const info = windowsDownload();
  if (p === '/download/info.json') {
    res.writeHead(200, securityHeaders({ 'content-type': 'application/json', 'cache-control': 'no-cache' }));
    return res.end(JSON.stringify(info ? { windows: { url: '/download/windows', name: info.name, bytes: info.bytes, sha256: info.sha256 } } : { windows: null }));
  }
  if (!info) {
    res.writeHead(404, securityHeaders({ 'content-type': 'text/html; charset=utf-8' }));
    return res.end('<!doctype html><title>Not available</title><p>The Windows app is not available on this server yet. <a href="/">Miles</a></p>');
  }
  res.writeHead(200, securityHeaders({
    'content-type': 'application/vnd.microsoft.portable-executable',
    'content-length': String(info.bytes),
    'content-disposition': `attachment; filename="${info.name}"`,
    'cache-control': 'no-cache',
  }));
  if (req.method === 'HEAD') return res.end();
  fs.createReadStream(info.file).pipe(res);
}

function serveStatic(req, res, p) {
  if (p === '/download/windows' || p === '/download/info.json') return serveDownload(req, res, p);
  if (p === '/download' || p === '/download/') { res.writeHead(302, securityHeaders({ location: '/#download' })); return res.end(); }
  if (p === '/' || p === '/index.html') return sendFile(req, res, path.join(LANDING_DIR, 'index.html'), { html: true });
  if (p === '/brand' || p === '/brand.html') return sendFile(req, res, path.join(LANDING_DIR, 'brand.html'), { html: true });
  if (p === '/app' || p.startsWith('/app/') || p === '/pair' || p.startsWith('/pair/')) return sendFile(req, res, path.join(WEB_DIR, 'index.html'), { html: true });
  if (p === '/admin' || p.startsWith('/admin/')) return sendFile(req, res, path.join(WEB_DIR, 'admin.html'), { html: true });
  if (p === '/README.md') { const f = fileIn(DOCS_DIR, '/README.md'); if (f) return sendFile(req, res, f); }
  if (p.startsWith('/DOCS/')) { const f = fileIn(DOCS_DIR, p); if (f) return sendFile(req, res, f); }
  if (p.startsWith('/assets/')) {
    const f = fileIn(WEB_DIR, p) || fileIn(LANDING_DIR, p);
    if (f) return sendFile(req, res, f, { immutable: f.startsWith(path.resolve(WEB_DIR)) });
  }
  const landing = fileIn(LANDING_DIR, p);
  if (landing && !landing.endsWith('.html')) return sendFile(req, res, landing);
  res.writeHead(404, securityHeaders({ 'content-type': 'text/html; charset=utf-8' }));
  res.end('<!doctype html><title>Not found</title><p>Not found. <a href="/">Miles</a></p>');
}

// ---------------------------------------------------------------------------------------------------------------------------------
// gateway

function send(host, obj) {
  if (host.ws.readyState === host.ws.OPEN) host.ws.send(JSON.stringify(obj));
}

function cleanup(host, id) {
  const p = host.pending.get(id);
  if (!p) return;
  clearTimeout(p.timer);
  host.pending.delete(id);
}

function finish(host, id, status, message) {
  const p = host.pending.get(id);
  if (!p) return;
  if (!p.headSent) error(p.res, status, status === 504 ? 'HOST_TIMEOUT' : 'HOST_ERROR', message);
  else p.res.end();
  send(host, { t: 'abort', id });
  cleanup(host, id);
}

async function forward(req, res, hostId, rest, extraHeaders = {}) {
  const host = hosts.get(hostId);
  if (!host) return error(res, 503, 'HOST_OFFLINE', 'The AI computer is switched off or not connected to the internet. Try again later.');
  if (host.pending.size >= MAX_IN_FLIGHT_PER_HOST) return error(res, 503, 'RELAY_BUSY', 'The server is busy. Try again in a moment.');
  let body;
  try { body = await readBody(req, MAX_BODY); } catch { return error(res, 413, 'TOO_LARGE', 'The request is too large.'); }
  const id = crypto.randomUUID();
  const headers = {};
  for (const [k, v] of Object.entries(req.headers)) if (FORWARD_REQUEST.has(k) && typeof v === 'string') headers[k] = v;
  Object.assign(headers, extraHeaders);
  const timer = setTimeout(() => finish(host, id, 504, 'The AI computer did not answer in time.'), HEAD_TIMEOUT_MS);
  host.pending.set(id, { res, timer, headSent: false });
  res.on('close', () => {
    if (host.pending.has(id)) { send(host, { t: 'abort', id }); cleanup(host, id); }
  });
  send(host, { t: 'req', id, m: req.method, p: rest, h: headers, ip: clientIp(req), b: body.length ? body.toString('base64') : null });
}

/** A request the cloud itself sends to a PC (e.g. to check a dashboard key); resolves with {status, body}. */
function askHost(hostId, method, rest, headers = {}, timeoutMs = 15_000) {
  const host = hosts.get(hostId);
  if (!host) return Promise.resolve({ status: 503, body: '' });
  return new Promise((resolve) => {
    const id = crypto.randomUUID();
    const chunks = [];
    let status = 502;
    const sink = {
      writeHead(s) { status = s; }, flushHeaders() {}, on() {},
      write(b) { chunks.push(Buffer.from(b)); },
      end(b) { if (b) chunks.push(Buffer.from(b)); cleanup(host, id); resolve({ status, body: Buffer.concat(chunks).toString('utf8') }); },
    };
    const timer = setTimeout(() => finish(host, id, 504, 'timeout'), timeoutMs);
    host.pending.set(id, { res: sink, timer, headSent: false });
    send(host, { t: 'req', id, m: method, p: rest, h: headers, ip: '127.0.0.1', b: null });
  });
}

function onHostMessage(host, raw) {
  let msg;
  try { msg = JSON.parse(raw); } catch { return; }
  if (msg.t === 'pairing') {
    for (const [k, v] of keys) if (v.hostId === host.id) keys.delete(k);
    if (typeof msg.key === 'string' && KEY_ALPHABET.test(msg.key) && msg.exp && !keys.has(msg.key)) keys.set(msg.key, { hostId: host.id, exp: msg.exp });
    return;
  }
  const p = host.pending.get(msg.id);
  if (!p) return;
  switch (msg.t) {
    case 'head': {
      const headers = {};
      for (const [k, v] of Object.entries(msg.h || {})) if (!DROP_RESPONSE.has(k.toLowerCase())) headers[k] = v;
      headers['strict-transport-security'] = 'max-age=31536000';
      p.res.writeHead(msg.s, headers);
      if (typeof p.res.flushHeaders === 'function') p.res.flushHeaders();
      p.headSent = true;
      clearTimeout(p.timer);
      break;
    }
    case 'data':
      if (p.headSent && msg.b) p.res.write(Buffer.from(msg.b, 'base64'));
      break;
    case 'end':
      if (!p.headSent) p.res.writeHead(502);
      p.res.end();
      cleanup(host, msg.id);
      break;
    case 'err':
      finish(host, msg.id, 502, msg.msg || 'The AI computer could not answer.');
      break;
  }
}

async function resolveKey(req, res) {
  const ip = clientIp(req);
  const wait = limited('resolve', ip, 20, 10 * 60_000);
  if (wait) return error(res, 429, 'RATE_LIMITED', 'Too many tries. Wait a few minutes and try again.', { 'retry-after': String(wait) });
  let code = '';
  try { code = String(JSON.parse((await readBody(req, 4096)).toString('utf8')).code || ''); } catch { /* invalid body = invalid code */ }
  const key = code.replace(/[\s-]/g, '').toUpperCase();
  const hit = KEY_ALPHABET.test(key) ? keys.get(key) : undefined;
  if (!hit || Date.parse(hit.exp) < Date.now() || !hosts.has(hit.hostId))
    return error(res, 404, 'PAIRING_INVALID', 'That pairing key is not valid. Check the key on the AI computer and try again.');
  json(res, 200, { hostId: hit.hostId });
}

// ---------------------------------------------------------------------------------------------------------------------------------

const accounts = Accounts.create({ readBody, json, error, clientIp, limited, isOnline: (id) => hosts.has(id), askHost });

const server = http.createServer(async (req, res) => {
  const url = req.url || '/';
  const q = url.indexOf('?');
  const p = q < 0 ? url : url.slice(0, q);

  if (p === '/_lai/health') return json(res, 200, { ok: true, cloud: true, hostsOnline: hosts.size });
  if (p === '/api/resolve' && req.method === 'POST') return resolveKey(req, res);
  if (p.startsWith('/api/account/')) {
    try { await accounts.handle(req, res, p); } catch (e) { console.error('account:', e.message); if (!res.headersSent) error(res, 500, 'SERVER_ERROR', 'Something went wrong. Try again.'); }
    return;
  }

  // /h/<hostId>/api/… and /h/<hostId>/v1/… → that PC
  const m = /^\/h\/([a-z2-7]{12})(\/(?:api|v1)(?:\/.*)?)$/.exec(p);
  if (m) {
    // a signed-in owner managing one of their saved computers: the cloud adds that computer's dashboard key
    const extra = {};
    if (m[2].startsWith('/api/admin') && !req.headers['x-admin-key']) {
      const key = await accounts.adminKeyFor(req, m[1]);
      if (key) extra['x-admin-key'] = key;
    }
    return forward(req, res, m[1], m[2] + (q < 0 ? '' : url.slice(q)), extra);
  }
  if (/^\/(api|v1|h)(\/|$)/.test(p)) return error(res, 404, 'NOT_FOUND', 'Not found. Pair with an AI computer first.');

  if (req.method !== 'GET' && req.method !== 'HEAD') return error(res, 405, 'METHOD_NOT_ALLOWED', 'Method not allowed.');
  serveStatic(req, res, p);
});

const wss = new WebSocketServer({ noServer: true, maxPayload: 4 * 1024 * 1024 });

server.on('upgrade', (req, socket, head) => {
  const auth = String(req.headers.authorization || '');
  const secret = auth.startsWith('Bearer ') ? auth.slice(7).trim() : '';
  const ok = req.url === '/_lai/host' && secret.length >= 32 && secret.length <= 200
             && (!JOIN_TOKEN || safeEqual(String(req.headers['x-lai-join'] || ''), JOIN_TOKEN))
             && !limited('attach', clientIp(req), 30, 60_000);
  if (!ok) {
    socket.write('HTTP/1.1 401 Unauthorized\r\nConnection: close\r\n\r\n');
    return socket.destroy();
  }
  wss.handleUpgrade(req, socket, head, (ws) => {
    const id = hostIdFor(secret);
    const previous = hosts.get(id);
    if (previous) {
      for (const pid of [...previous.pending.keys()]) finish(previous, pid, 502, 'The AI computer reconnected. Try again.');
      previous.replaced = true;
      previous.ws.close(4000, 'replaced by a newer connection');
    }
    const host = { id, ws, since: new Date().toISOString(), pending: new Map(), alive: true };
    hosts.set(id, host);
    console.log(`host ${id} connected (${hosts.size} online)`);
    send(host, { t: 'hello', id: 'hello', hostId: id });
    ws.on('pong', () => { host.alive = true; });
    ws.on('message', (data) => onHostMessage(host, data.toString()));
    ws.on('close', () => {
      if (hosts.get(id) !== host) return;
      hosts.delete(id);
      for (const [k, v] of keys) if (v.hostId === id) keys.delete(k);
      for (const pid of [...host.pending.keys()]) finish(host, pid, 502, 'The AI computer disconnected.');
      console.log(`host ${id} disconnected (${hosts.size} online)`);
    });
    ws.on('error', () => {});
  });
});

// keep tunnels alive through proxies and detect dead PC connections
setInterval(() => {
  for (const host of hosts.values()) {
    if (!host.alive) { host.ws.terminate(); continue; }
    host.alive = false;
    host.ws.ping();
  }
}, 25_000).unref();

server.headersTimeout = 30_000;
server.requestTimeout = 0; // streaming answers stay open
if (require.main === module) server.listen(PORT, () => console.log(`Local AI cloud listening on ${PORT}`));
module.exports = { server, hostIdFor, accounts };
