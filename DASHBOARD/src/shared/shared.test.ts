import { describe, expect, it } from 'vitest';
import { SseParser, toChatEvent } from './sse';
import { parseBlocks, parseInline } from './format';

describe('SseParser', () => {
  it('parses events split across chunks and CRLF endings', () => {
    const p = new SseParser();
    expect(p.push('event: tok')).toEqual([]);
    expect(p.push('en\r\ndata: {"text":"Hel')).toEqual([]);
    const out = p.push('lo"}\r\n\r\nevent: done\ndata: {"finishReason":"stop"}\n\n');
    expect(out).toEqual([
      { event: 'token', data: '{"text":"Hello"}' },
      { event: 'done', data: '{"finishReason":"stop"}' },
    ]);
  });

  it('joins multi-line data and ignores comments', () => {
    const p = new SseParser();
    expect(p.push(': keep-alive\n\ndata: a\ndata: b\n\n')).toEqual([{ event: 'message', data: 'a\nb' }]);
  });

  it('maps known events and drops malformed JSON', () => {
    expect(toChatEvent({ event: 'token', data: '{"text":"x"}' })).toEqual({ type: 'token', text: 'x' });
    expect(toChatEvent({ event: 'token', data: '{bad' })).toBeNull();
    expect(toChatEvent({ event: 'other', data: '{}' })).toBeNull();
  });
});

describe('format', () => {
  it('keeps HTML as plain text (rendered escaped by React)', () => {
    const blocks = parseBlocks('<script>alert(1)</script> **bold** `code`');
    expect(blocks).toHaveLength(1);
    const b = blocks[0];
    if (b.kind !== 'paragraph') throw new Error('expected paragraph');
    expect(b.lines[0]).toEqual([
      { kind: 'text', text: '<script>alert(1)</script> ' },
      { kind: 'bold', text: 'bold' },
      { kind: 'text', text: ' ' },
      { kind: 'code', text: 'code' },
    ]);
  });

  it('parses code fences, lists and an unterminated (streaming) fence', () => {
    const blocks = parseBlocks('Intro\n\n- one\n- two\n\n```js\nconst a = 1;\n');
    expect(blocks.map((b) => b.kind)).toEqual(['paragraph', 'list', 'code']);
    const code = blocks[2];
    if (code.kind !== 'code') throw new Error('expected code');
    expect(code.text).toBe('const a = 1;\n');
  });

  it('inline parser leaves single asterisks alone', () => {
    expect(parseInline('2 * 3 = 6')).toEqual([{ kind: 'text', text: '2 * 3 = 6' }]);
  });
});
