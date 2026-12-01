import { readError } from './api';

export type ChatUsage = {
  promptTokens: number | null;
  completionTokens: number | null;
  queuedMs: number;
  loadMs: number | null;
  firstTokenMs: number | null;
  totalMs: number;
  tokensPerSecond: number | null;
};

export type ChatEvent =
  | { type: 'accepted'; requestId: string; conversationId: string | null; modelId: string | null }
  | { type: 'queued'; position: number }
  | { type: 'started'; loadingModel: boolean; modelId: string }
  | { type: 'token'; text: string }
  | { type: 'done'; finishReason: string; usage: ChatUsage }
  | { type: 'error'; code: string; message: string };

/**
 * Incremental Server-Sent-Events parser: feed it decoded text chunks, it returns complete events.
 * Handles events split across chunks, CRLF line endings and multi-line data fields.
 */
export class SseParser {
  private buffer = '';

  push(chunk: string): { event: string; data: string }[] {
    this.buffer += chunk.replace(/\r\n/g, '\n');
    const out: { event: string; data: string }[] = [];
    let idx: number;
    while ((idx = this.buffer.indexOf('\n\n')) >= 0) {
      const block = this.buffer.slice(0, idx);
      this.buffer = this.buffer.slice(idx + 2);
      let event = 'message';
      const data: string[] = [];
      for (const line of block.split('\n')) {
        if (line.startsWith(':')) continue;
        const colon = line.indexOf(':');
        const field = colon < 0 ? line : line.slice(0, colon);
        let value = colon < 0 ? '' : line.slice(colon + 1);
        if (value.startsWith(' ')) value = value.slice(1);
        if (field === 'event') event = value;
        else if (field === 'data') data.push(value);
      }
      if (data.length) out.push({ event, data: data.join('\n') });
    }
    return out;
  }
}

export function toChatEvent(e: { event: string; data: string }): ChatEvent | null {
  try {
    const d = JSON.parse(e.data);
    switch (e.event) {
      case 'accepted':
      case 'queued':
      case 'started':
      case 'token':
      case 'done':
      case 'error':
        return { type: e.event, ...d } as ChatEvent;
      default:
        return null;
    }
  } catch {
    return null;
  }
}

/** POSTs a chat request and calls onEvent for each streamed event. Throws ApiError for non-2xx answers (before streaming). */
export async function streamChat(
  url: string,
  headers: Record<string, string>,
  body: unknown,
  onEvent: (e: ChatEvent) => void,
  signal: AbortSignal,
): Promise<void> {
  const res = await fetch(url, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json', Accept: 'text/event-stream', ...headers },
    body: JSON.stringify(body),
    signal,
  });
  if (!res.ok || !res.body) throw await readError(res);
  const reader = res.body.getReader();
  const decoder = new TextDecoder();
  const parser = new SseParser();
  for (;;) {
    const { value, done } = await reader.read();
    if (done) break;
    for (const raw of parser.push(decoder.decode(value, { stream: true }))) {
      const ev = toChatEvent(raw);
      if (ev) onEvent(ev);
    }
  }
}
