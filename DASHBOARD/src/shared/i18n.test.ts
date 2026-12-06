import { describe, expect, it } from 'vitest';
import { ar, en } from './strings';
import { formatBytes, translate } from './i18n';
import { codeMessage } from './errors';

const placeholders = (s: string) => [...s.matchAll(/\{(\w+)\}/g)].map((m) => m[1]).sort();

describe('translations', () => {
  it('Arabic has every English key, with text', () => {
    for (const k of Object.keys(en) as (keyof typeof en)[]) {
      expect(ar[k], k).toBeTruthy();
    }
    expect(Object.keys(ar).sort()).toEqual(Object.keys(en).sort());
  });

  it('Arabic keeps the same {placeholders} as English', () => {
    for (const k of Object.keys(en) as (keyof typeof en)[]) {
      expect(placeholders(ar[k]), k).toEqual(placeholders(en[k]));
    }
  });

  it('fills placeholders and falls back to the key', () => {
    expect(translate('en', 'models.download', { size: '1 GB' })).toBe('Download · 1 GB');
    expect(translate('ar', 'models.download', { size: '1 GB' })).toBe('تنزيل · 1 GB');
    expect(translate('en', 'no.such.key' as never)).toBe('no.such.key');
  });

  it('formats sizes with Arabic units and Latin digits', () => {
    expect(formatBytes('en', 1536 * 1024 * 1024)).toBe('1.5 GB');
    expect(formatBytes('ar', 1536 * 1024 * 1024)).toBe('1.5 غ.ب');
    expect(formatBytes('ar', null)).toBe('—');
  });

  it('translates known error codes and keeps the server text for unknown ones', () => {
    const t = (k: keyof typeof en, v?: Record<string, string | number>) => translate('ar', k, v);
    expect(codeMessage(t, 'NOT_ENOUGH_DISK', 'Not enough disk')).toBe(ar['err.NOT_ENOUGH_DISK']);
    expect(codeMessage(t, 'SOMETHING_NEW', 'Server text')).toBe('Server text');
    expect(codeMessage(t, null, null)).toBe(ar['err.generic']);
  });
});
