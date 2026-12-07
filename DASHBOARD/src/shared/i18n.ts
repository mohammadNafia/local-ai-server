import { useMemo, useSyncExternalStore } from 'react';
import { ar, en, type Strings } from './strings';

/**
 * English / Arabic for every screen. The choice is saved in this browser (localStorage) and applied to <html lang dir>, so the whole
 * layout mirrors for Arabic. Numbers keep Latin digits in both languages so sizes, model names ("4B", "Q4_K_M") and percentages read the
 * same way everywhere.
 */
export type Lang = 'en' | 'ar';
const KEY = 'lai.lang';
const listeners = new Set<() => void>();

function initial(): Lang {
  try {
    const saved = localStorage.getItem(KEY);
    if (saved === 'en' || saved === 'ar') return saved;
  } catch {
    /* storage blocked */
  }
  return typeof navigator !== 'undefined' && navigator.language?.toLowerCase().startsWith('ar') ? 'ar' : 'en';
}

let current: Lang = initial();
apply(current);

function apply(lang: Lang) {
  if (typeof document === 'undefined') return;
  document.documentElement.lang = lang;
  document.documentElement.dir = lang === 'ar' ? 'rtl' : 'ltr';
}

export function setLang(lang: Lang) {
  current = lang;
  try {
    localStorage.setItem(KEY, lang);
  } catch {
    /* storage blocked: still switch for this visit */
  }
  apply(lang);
  listeners.forEach((l) => l());
}

export const getLang = () => current;

const subscribe = (l: () => void) => {
  listeners.add(l);
  return () => listeners.delete(l);
};

export type Key = keyof Strings;
export type Vars = Record<string, string | number>;

const dicts: Record<Lang, Strings> = { en, ar };

/** Translates a key, filling {placeholders}. Unknown keys fall back to English, then to the key itself. */
export function translate(lang: Lang, key: Key, vars?: Vars): string {
  let s: string = dicts[lang][key] ?? en[key] ?? String(key);
  if (vars) for (const [k, v] of Object.entries(vars)) s = s.split(`{${k}}`).join(String(v));
  return s;
}

const locale = (lang: Lang) => (lang === 'ar' ? 'ar-u-nu-latn' : 'en');

export function formatBytes(lang: Lang, n: number | null | undefined): string {
  if (n == null || isNaN(n)) return '—';
  const units = lang === 'ar' ? ['بايت', 'ك.ب', 'م.ب', 'غ.ب', 'ت.ب'] : ['B', 'KB', 'MB', 'GB', 'TB'];
  let i = 0;
  let v = n;
  while (v >= 1024 && i < units.length - 1) {
    v /= 1024;
    i++;
  }
  return `${v.toFixed(v >= 10 || i === 0 ? 0 : 1)} ${units[i]}`;
}

export function formatRelative(lang: Lang, iso: string | null | undefined): string {
  if (!iso) return translate(lang, 'time.never');
  const s = Math.round((new Date(iso).getTime() - Date.now()) / 1000);
  const abs = Math.abs(s);
  if (abs < 10) return translate(lang, 'time.justNow');
  const rtf = new Intl.RelativeTimeFormat(locale(lang), { numeric: 'auto' });
  if (abs < 60) return rtf.format(s, 'second');
  if (abs < 3600) return rtf.format(Math.round(s / 60), 'minute');
  if (abs < 86400) return rtf.format(Math.round(s / 3600), 'hour');
  return rtf.format(Math.round(s / 86400), 'day');
}

export function formatDuration(lang: Lang, seconds: number): string {
  const d = Math.floor(seconds / 86400);
  const h = Math.floor((seconds % 86400) / 3600);
  const m = Math.floor((seconds % 3600) / 60);
  const u = lang === 'ar' ? { d: 'ي', h: 'س', m: 'د', s: 'ث' } : { d: 'd', h: 'h', m: 'm', s: 's' };
  if (d) return `${d}${u.d} ${h}${u.h}`;
  if (h) return `${h}${u.h} ${m}${u.m}`;
  if (m) return `${m}${u.m} ${seconds % 60}${u.s}`;
  return `${seconds}${u.s}`;
}

export function formatMs(lang: Lang, v: number | null | undefined): string {
  if (v == null) return '—';
  return v >= 1000 ? `${(v / 1000).toFixed(1)} ${lang === 'ar' ? 'ث' : 's'}` : `${Math.round(v)} ${lang === 'ar' ? 'م.ث' : 'ms'}`;
}

export function formatNumber(lang: Lang, v: number | null | undefined, digits = 0): string {
  if (v == null) return '—';
  return new Intl.NumberFormat(locale(lang), { maximumFractionDigits: digits, minimumFractionDigits: digits }).format(v);
}

export function formatDateTime(lang: Lang, iso: string | null | undefined, timeOnly = false): string {
  if (!iso) return '—';
  const d = new Date(iso);
  return timeOnly ? d.toLocaleTimeString(locale(lang)) : d.toLocaleString(locale(lang));
}

export function formatDate(lang: Lang, iso: string | null | undefined): string {
  if (!iso) return '—';
  return new Date(iso).toLocaleDateString(locale(lang), { year: 'numeric', month: 'long', day: 'numeric' });
}

/**
 * Everything a component needs for text: re-renders when the language changes. The functions keep their identity while the language
 * stays the same, so they are safe in hook dependency lists (a new `t` on every render once made the device app refetch in a loop).
 */
export function useI18n() {
  const lang = useSyncExternalStore(subscribe, getLang, getLang);
  return useMemo(() => forLang(lang), [lang]);
}

function forLang(lang: Lang) {
  return {
    lang,
    dir: (lang === 'ar' ? 'rtl' : 'ltr') as 'rtl' | 'ltr',
    setLang,
    t: (key: Key, vars?: Vars) => translate(lang, key, vars),
    bytes: (n: number | null | undefined) => formatBytes(lang, n),
    relative: (iso: string | null | undefined) => formatRelative(lang, iso),
    duration: (s: number) => formatDuration(lang, s),
    ms: (v: number | null | undefined) => formatMs(lang, v),
    num: (v: number | null | undefined, digits = 0) => formatNumber(lang, v, digits),
    dateTime: (iso: string | null | undefined, timeOnly = false) => formatDateTime(lang, iso, timeOnly),
    date: (iso: string | null | undefined) => formatDate(lang, iso),
  };
}

export type I18n = ReturnType<typeof useI18n>;
