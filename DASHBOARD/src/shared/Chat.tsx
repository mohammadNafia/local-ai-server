import { useCallback, useEffect, useRef, useState } from 'react';
import { ApiError, request } from './api';
import { streamChat, type ChatUsage } from './sse';
import { FormattedText } from './Message';
import { codeMessage, errorMessage } from './errors';
import { useI18n, type Key } from './i18n';
import { List } from './icons';

export type Conversation = { id: string; title: string; modelId: string | null; createdAt: string; updatedAt: string };
type Msg = { role: 'user' | 'assistant' | 'system'; content: string; status?: string; usage?: ChatUsage; error?: string; stopped?: boolean };

/** Where a chat talks to: the device API (Bearer token) or the host's admin API (X-Admin-Key). */
export type ChatBackend = {
  headers: () => Record<string, string>;
  listUrl: string;
  conversationUrl: (id: string) => string;
  clearUrl?: (id: string) => string;
  streamUrl: string;
  cancelUrl: (requestId: string) => string;
  onAuthError?: (e: ApiError) => void;
};

type Phase = 'idle' | 'sending' | 'queued' | 'loading' | 'generating';

export function Chat({ backend, disabledReason }: { backend: ChatBackend; disabledReason?: string | null }) {
  const { t, ms, num, relative } = useI18n();
  const [conversations, setConversations] = useState<Conversation[]>([]);
  const [current, setCurrent] = useState<string | null>(null);
  const [messages, setMessages] = useState<Msg[]>([]);
  const [input, setInput] = useState('');
  const [phase, setPhase] = useState<Phase>('idle');
  const [position, setPosition] = useState(0);
  const [error, setError] = useState<string | null>(null);
  const [drawer, setDrawer] = useState(false);
  const requestId = useRef<string | null>(null);
  const abort = useRef<AbortController | null>(null);
  const bottom = useRef<HTMLDivElement>(null);

  const handle = useCallback(
    (e: unknown) => {
      if (e instanceof ApiError && e.status === 401) backend.onAuthError?.(e);
      setError(errorMessage(t, e));
    },
    [backend, t],
  );

  const loadList = useCallback(async () => {
    try {
      setConversations(await request<Conversation[]>(backend.listUrl, { headers: backend.headers() }));
    } catch (e) {
      handle(e);
    }
  }, [backend, handle]);

  useEffect(() => {
    loadList();
  }, [loadList]);

  useEffect(() => {
    bottom.current?.scrollIntoView({ block: 'end' });
  }, [messages]);

  async function open(id: string) {
    if (phase !== 'idle') return;
    setDrawer(false);
    setError(null);
    try {
      const r = await request<{ conversation: Conversation; messages: Msg[] }>(backend.conversationUrl(id), { headers: backend.headers() });
      setCurrent(id);
      setMessages(r.messages.filter((m) => m.role !== 'system'));
    } catch (e) {
      handle(e);
    }
  }

  function newChat() {
    if (phase !== 'idle') return;
    setCurrent(null);
    setMessages([]);
    setError(null);
    setDrawer(false);
  }

  async function remove(id: string) {
    if (!confirm(t('chat.deleteConfirm'))) return;
    try {
      await request(backend.conversationUrl(id), { method: 'DELETE', headers: backend.headers() });
      if (current === id) newChat();
      loadList();
    } catch (e) {
      handle(e);
    }
  }

  async function clear() {
    if (!current || !backend.clearUrl || !confirm(t('chat.clearConfirm'))) return;
    try {
      await request(backend.clearUrl(current), { method: 'POST', headers: backend.headers() });
      setMessages([]);
    } catch (e) {
      handle(e);
    }
  }

  const patchLast = (f: (m: Msg) => Msg) => setMessages((list) => list.map((m, i) => (i === list.length - 1 ? f(m) : m)));

  async function send() {
    const text = input.trim();
    if (!text || phase !== 'idle') return;
    setError(null);
    setInput('');
    setMessages((l) => [...l, { role: 'user', content: text }, { role: 'assistant', content: '' }]);
    setPhase('sending');
    const ctrl = new AbortController();
    abort.current = ctrl;
    requestId.current = null;
    let convId = current;
    try {
      await streamChat(
        backend.streamUrl,
        backend.headers(),
        { conversationId: current, message: text },
        (ev) => {
          switch (ev.type) {
            case 'accepted':
              requestId.current = ev.requestId;
              if (ev.conversationId && !convId) {
                convId = ev.conversationId;
                setCurrent(ev.conversationId);
              }
              break;
            case 'queued':
              setPhase('queued');
              setPosition(ev.position);
              break;
            case 'started':
              setPhase(ev.loadingModel ? 'loading' : 'generating');
              break;
            case 'token':
              setPhase('generating');
              patchLast((m) => ({ ...m, content: m.content + ev.text }));
              break;
            case 'done':
              patchLast((m) => ({ ...m, usage: ev.usage }));
              break;
            case 'error':
              if (ev.code === 'CANCELLED') patchLast((m) => ({ ...m, stopped: true }));
              else patchLast((m) => ({ ...m, error: codeMessage(t, ev.code, ev.message) }));
              break;
          }
        },
        ctrl.signal,
      );
    } catch (e) {
      if ((e as Error)?.name === 'AbortError') patchLast((m) => ({ ...m, stopped: true }));
      else {
        patchLast((m) => ({ ...m, error: errorMessage(t, e) || t('chat.failed') }));
        if (e instanceof ApiError && e.status === 401) backend.onAuthError?.(e);
      }
    } finally {
      setPhase('idle');
      abort.current = null;
      requestId.current = null;
      loadList();
    }
  }

  async function stop() {
    const id = requestId.current;
    if (id) {
      try {
        await request(backend.cancelUrl(id), { method: 'POST', headers: backend.headers() });
      } catch {
        /* the abort below also stops it */
      }
    }
    abort.current?.abort();
  }

  const busyLabels: Record<Phase, string> = {
    idle: '',
    sending: t('chat.sending'),
    queued: t('chat.queued', { n: position }),
    loading: t('chat.loadingModel'),
    generating: t('chat.answering'),
  };
  const busyLabel = busyLabels[phase];
  const examples: Key[] = ['chat.ex1', 'chat.ex2', 'chat.ex3'];

  return (
    <div className={'chat' + (drawer ? ' drawer-open' : '')}>
      <aside className="chat-list">
        <button className="btn primary block" onClick={newChat} disabled={phase !== 'idle'}>
          + {t('chat.new')}
        </button>
        <div className="chat-items">
          {conversations.length === 0 && <p className="muted small">{t('chat.none')}</p>}
          {conversations.map((c) => (
            <div key={c.id} className={'chat-item' + (c.id === current ? ' active' : '')}>
              <button className="chat-item-open" onClick={() => open(c.id)} title={c.title}>
                <span className="chat-item-title" dir="auto">{c.title}</span>
                <span className="muted small">{relative(c.updatedAt)}</span>
              </button>
              <button className="icon-btn" aria-label={t('chat.delete')} title={t('chat.delete')} onClick={() => remove(c.id)}>
                ×
              </button>
            </div>
          ))}
        </div>
      </aside>
      <section className="chat-main">
        <div className="chat-toolbar">
          <button className="btn ghost chat-drawer-btn" onClick={() => setDrawer((d) => !d)}>
            <List weight="bold" /> {t('chat.chats')}
          </button>
          <span className="chat-title" dir="auto">{conversations.find((c) => c.id === current)?.title ?? t('chat.newTitle')}</span>
          {current && backend.clearUrl && (
            <button className="btn ghost small" onClick={clear} disabled={phase !== 'idle'}>
              {t('chat.clear')}
            </button>
          )}
        </div>
        <div className="messages" aria-live="polite">
          {messages.length === 0 && (
            <div className="empty">
              <div className="empty-art" aria-hidden />
              <p className="empty-title">{t('chat.empty.title')}</p>
              <p className="muted">{t('chat.empty.body')}</p>
              {!disabledReason && (
                <div className="suggestions" aria-label={t('chat.examples')}>
                  {examples.map((k) => (
                    <button key={k} type="button" className="suggestion" onClick={() => setInput(t(k))}>
                      {t(k)}
                    </button>
                  ))}
                </div>
              )}
            </div>
          )}
          {messages.map((m, i) => (
            <div key={i} className={'msg ' + m.role}>
              <div className="bubble">
                {m.role === 'assistant' ? (
                  m.content ? (
                    <FormattedText text={m.content} />
                  ) : !m.error && !m.stopped ? (
                    <span className="typing" aria-label={t('chat.waiting')}>
                      ●●●
                    </span>
                  ) : null
                ) : (
                  <p className="pre" dir="auto">{m.content}</p>
                )}
                {m.error && <p className="msg-error">{m.error}</p>}
                {(m.stopped || m.status === 'partial') && <p className="muted small">{t('chat.stopped')}</p>}
                {m.usage && (
                  <p className="usage">
                    {t('chat.usage', {
                      first: ms(m.usage.firstTokenMs),
                      tps: num(m.usage.tokensPerSecond, 1),
                      tokens: m.usage.completionTokens ?? '—',
                      total: ms(m.usage.totalMs),
                    })}
                  </p>
                )}
              </div>
            </div>
          ))}
          <div ref={bottom} />
        </div>
        {error && <div className="alert error">{error}</div>}
        {disabledReason && <div className="alert warn">{disabledReason}</div>}
        <form
          className="composer"
          onSubmit={(e) => {
            e.preventDefault();
            send();
          }}
        >
          <textarea
            value={input}
            onChange={(e) => setInput(e.target.value)}
            onKeyDown={(e) => {
              if (e.key === 'Enter' && !e.shiftKey) {
                e.preventDefault();
                send();
              }
            }}
            placeholder={t('chat.placeholder')}
            dir="auto"
            rows={2}
            maxLength={8000}
            aria-label={t('chat.message')}
          />
          {phase === 'idle' ? (
            <button className="btn primary" type="submit" disabled={!input.trim()}>
              {t('chat.send')}
            </button>
          ) : (
            <button className="btn danger" type="button" onClick={stop}>
              {t('chat.stop')}
            </button>
          )}
        </form>
        {busyLabel && <p className="status-line">{busyLabel}</p>}
      </section>
    </div>
  );
}
