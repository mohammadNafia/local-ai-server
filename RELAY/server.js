// Local AI Server — internet relay.
//
// The host PC (anywhere, behind any router) opens ONE outbound WebSocket to this relay and authenticates with RELAY_SECRET.
// Phones and other devices open the relay's public https address; every HTTP request is forwarded over that WebSocket to the PC,
// which replays it against its own server on 127.0.0.1 and streams the response back (Server-Sent Events included).
//
// The relay stores nothing and has no AI: pairing, device tokens, approval and the model all stay on the PC.
// Management (/admin, /api/admin) is never forwarded.
'use strict';

const http = require('node:http');
const crypto = require('node:crypto');
const { WebSocketServer } = require('ws');

const PORT = Number(process.env.PORT || 8080);
const SECRET = process.env.RELAY_SECRET || '';
const MAX_BODY = 1_000_000;            // same limit as the server
const MAX_IN_FLIGHT = 64;              // concurrent forwarded requests
const HEAD_TIMEOUT_MS = 15 * 60_000;   // non-streaming chat can take a while before the first byte

if (SECRET.length < 24) {
  console.error('RELAY_SECRET must be set (at least 24 characters). Refusing to start.');
  process.exit(1);
}

/** @type {import('ws').WebSocket | null} */
let host = null;
let hostSince = null;
const pending = new Map(); // id -> { res, timer, headSent }

// request headers a device may send to the server (everything else is dropped)
const FORWARD_REQUEST = new Set([
  'accept', 'accept-language', 'authorization', 'cache-control', 'content-type', 'if-modified-since', 'if-none-match', 'user-agent',
]);
// response headers never copied back (hop-by-hop / recomputed by Node)
const DROP_RESPONSE = new Set(['connection', 'content-length', 'keep-alive', 'transfer-encoding', 'upgrade', 'server']);
const BLOCKED = [/^\/admin(\/|$)/i, /^\/api\/admin(\/|$)/i, /^\/swagger(\/|$)/i, /^\/openapi(\/|$)/i];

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

function send(obj) {
  if (host && host.readyState === host.OPEN) host.send(JSON.stringify(obj));
}

function page(res, status, title, text) {
  res.writeHead(status, {
    'content-type': 'text/html; charset=utf-8', 'cache-control': 'no-store', 'x-content-type-options': 'nosniff',
    'content-security-policy': "default-src 'none'; style-src 'unsafe-inline'",
  });
  res.end(`<!doctype html><meta name="viewport" content="width=device-width,initial-scale=1"><title>${title}</title>
<body style="font-family:system-ui,sans-serif;max-width:32rem;margin:4rem auto;padding:0 1rem;color:#1f2937">
<h1 style="font-size:1.4rem">${title}</h1><p>${text}</p></body>`);
}

function json(res, status, code, message) {
  res.writeHead(status, { 'content-type': 'application/json', 'cache-control': 'no-store' });
  res.end(JSON.stringify({ error: { code, message } }));
}

const server = http.createServer((req, res) => {
  const path = req.url || '/';
  const isApi = /^\/(api|v1)(\/|$)/.test(path);

  if (path === '/_lai/health') {
    res.writeHead(200, { 'content-type': 'application/json', 'cache-control': 'no-store' });
    return res.end(JSON.stringify({ ok: true, hostConnected: !!host, hostSince }));
  }
  if (BLOCKED.some((r) => r.test(path))) {
    return isApi ? json(res, 403, 'ADMIN_ONLY', 'Management is only available on the host computer.')
                 : page(res, 403, 'Not available', 'Management is only available on the host computer.');
  }
  if (!host) {
    return isApi ? json(res, 503, 'HOST_OFFLINE', 'The AI computer is offline or not connected to the internet. Try again later.')
                 : page(res, 503, 'The AI computer is offline', 'The computer that runs the AI is switched off or not connected to the internet. Try again later.');
  }
  if (pending.size >= MAX_IN_FLIGHT) return json(res, 503, 'RELAY_BUSY', 'The server is busy. Try again in a moment.');

  const chunks = [];
  let size = 0;
  let tooLarge = false;
  req.on('data', (c) => {
    size += c.length;
    if (size > MAX_BODY) { tooLarge = true; req.destroy(); return; }
    chunks.push(c);
  });
  req.on('error', () => {});
  req.on('end', () => {
    if (tooLarge) return;
    const id = crypto.randomUUID();
    const headers = {};
    for (const [k, v] of Object.entries(req.headers)) if (FORWARD_REQUEST.has(k) && typeof v === 'string') headers[k] = v;
    const timer = setTimeout(() => finish(id, 504, 'The AI computer did not answer in time.'), HEAD_TIMEOUT_MS);
    pending.set(id, { res, timer, headSent: false });
    res.on('close', () => {
      if (pending.has(id)) { send({ t: 'abort', id }); cleanup(id); }
    });
    send({
      t: 'req', id, m: req.method, p: path, h: headers, ip: clientIp(req),
      b: size > 0 ? Buffer.concat(chunks).toString('base64') : null,
    });
  });
});

function cleanup(id) {
  const p = pending.get(id);
  if (!p) return;
  clearTimeout(p.timer);
  pending.delete(id);
}

function finish(id, status, message) {
  const p = pending.get(id);
  if (!p) return;
  if (!p.headSent) json(p.res, status, status === 504 ? 'HOST_TIMEOUT' : 'HOST_ERROR', message);
  else p.res.end();
  send({ t: 'abort', id });
  cleanup(id);
}

function onHostMessage(raw) {
  let msg;
  try { msg = JSON.parse(raw); } catch { return; }
  const p = pending.get(msg.id);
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
      cleanup(msg.id);
      break;
    case 'err':
      finish(msg.id, 502, msg.msg || 'The AI computer could not answer.');
      break;
  }
}

const wss = new WebSocketServer({ noServer: true, maxPayload: 4 * 1024 * 1024 });

server.on('upgrade', (req, socket, head) => {
  const url = req.url || '';
  const auth = String(req.headers.authorization || '');
  if (url !== '/_lai/host' || !auth.startsWith('Bearer ') || !safeEqual(auth.slice(7), SECRET)) {
    socket.write('HTTP/1.1 401 Unauthorized\r\nConnection: close\r\n\r\n');
    return socket.destroy();
  }
  wss.handleUpgrade(req, socket, head, (ws) => {
    if (host) host.close(4000, 'replaced by a newer connection');
    for (const id of [...pending.keys()]) finish(id, 502, 'The AI computer reconnected. Try again.');
    host = ws;
    hostSince = new Date().toISOString();
    ws.isAlive = true;
    console.log(`host connected from ${clientIp(req)}`);
    ws.on('pong', () => { ws.isAlive = true; });
    ws.on('message', (data) => onHostMessage(data.toString()));
    ws.on('close', () => {
      if (host !== ws) return;
      host = null;
      hostSince = null;
      console.log('host disconnected');
      for (const id of [...pending.keys()]) finish(id, 502, 'The AI computer disconnected.');
    });
    ws.on('error', () => {});
  });
});

// keep the tunnel alive through proxies and detect a dead PC connection
setInterval(() => {
  if (!host) return;
  if (!host.isAlive) { host.terminate(); return; }
  host.isAlive = false;
  host.ping();
}, 25_000);

server.headersTimeout = 30_000;
server.requestTimeout = 0; // streaming answers stay open
server.listen(PORT, () => console.log(`Local AI relay listening on ${PORT}`));
