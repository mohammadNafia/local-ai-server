import type { I18n, Key, Lang } from '../../shared/i18n';
import type { Fit, ModelDef, ModelView, UseCaseChoice } from '../types';

/** Pure rules behind the Models page: localized text, search and filters, disk needs and plain-language fit explanations. */

export const USES = ['chat', 'coding', 'fast', 'writing', 'reasoning'] as const;
export type Use = (typeof USES)[number];

const text = (m: ModelDef, lang: Lang) => m.details?.text?.[lang] ?? null;
const enText = (m: ModelDef) => m.details?.text?.en ?? null;

export const modelName = (m: ModelDef, lang: Lang) => text(m, lang)?.displayName || enText(m)?.displayName || m.displayName || m.id;
export const modelDescription = (m: ModelDef, lang: Lang) => text(m, lang)?.description || enText(m)?.description || m.description || '';
export const strengths = (m: ModelDef, lang: Lang) => {
  const own = text(m, lang)?.strengths;
  return own && own.length ? own : (enText(m)?.strengths ?? []);
};
export const limitations = (m: ModelDef, lang: Lang) => {
  const own = text(m, lang)?.limitations;
  return own && own.length ? own : (enText(m)?.limitations ?? []);
};
/** Uses of a model; a model the catalog says nothing about is treated as a general chat model. */
export const usesOf = (m: ModelDef): string[] => (m.details?.uses?.length ? m.details.uses : ['chat']);
export const providerOf = (m: ModelDef) => m.details?.provider || m.family || '—';

export type SizeBucket = 'all' | 's' | 'm' | 'l';
const GB = 1 << 30;
export function sizeBucket(bytes: number): Exclude<SizeBucket, 'all'> {
  if (bytes < 2 * GB) return 's';
  if (bytes <= 4 * GB) return 'm';
  return 'l';
}

export type Filters = {
  query: string;
  use: 'all' | Use;
  size: SizeBucket;
  provider: string; // 'all' or a provider name
  fitsOnly: boolean;
  arabicOnly: boolean;
  installedOnly: boolean;
};
export const emptyFilters: Filters = { query: '', use: 'all', size: 'all', provider: 'all', fitsOnly: false, arabicOnly: false, installedOnly: false };
export const filtersActive = (f: Filters) => JSON.stringify(f) !== JSON.stringify(emptyFilters);

/**
 * Search matches name, description, provider, family and uses in both languages, so "برمجة", "coding" and "Qwen" all find the coding
 * models. Arabic letters are normalized (أ/إ/آ → ا, ة → ه, ى → ي) and diacritics removed.
 */
export function normalize(s: string): string {
  return s
    .toLowerCase()
    .normalize('NFKD')
    .replace(/[ً-ٰٟـ]/g, '')
    .replace(/[أإآ]/g, 'ا')
    .replace(/ة/g, 'ه')
    .replace(/ى/g, 'ي')
    .replace(/[̀-ͯ]/g, '')
    .trim();
}

export function searchText(m: ModelDef, useLabel: (u: string) => string[]): string {
  const parts = [
    m.id, m.displayName, m.description, m.family, m.parameters, m.quantization, providerOf(m),
    ...Object.values(m.details?.text ?? {}).flatMap((t) => [t.displayName ?? '', t.description ?? '', ...t.strengths]),
    ...usesOf(m).flatMap(useLabel),
    m.details?.arabic === 'yes' ? 'arabic عربي العربية' : '',
  ];
  return normalize(parts.join(' '));
}

export function filterModels(views: ModelView[], f: Filters, useLabel: (u: string) => string[]): ModelView[] {
  const words = normalize(f.query).split(/\s+/).filter(Boolean);
  return views.filter((v) => {
    const m = v.model;
    if (f.use !== 'all' && !usesOf(m).includes(f.use)) return false;
    if (f.size !== 'all' && sizeBucket(m.sizeBytes) !== f.size) return false;
    if (f.provider !== 'all' && providerOf(m) !== f.provider) return false;
    if (f.fitsOnly && v.fit?.suitability === 'tooLarge') return false;
    if (f.arabicOnly && m.details?.arabic !== 'yes') return false;
    if (f.installedOnly && v.state !== 'installed') return false;
    if (words.length) {
      const hay = searchText(m, useLabel);
      if (!words.every((w) => hay.includes(w))) return false;
    }
    return true;
  });
}

export const providers = (views: ModelView[]) => [...new Set(views.map((v) => providerOf(v.model)))].sort();

/** Free space a download needs: what is left to download plus the headroom the server keeps free. */
export const diskNeeded = (v: ModelView, headroom: number) => Math.max(0, v.model.sizeBytes - v.partialBytes) + headroom;

/** Seconds left at the current speed, or null when unknown. */
export function etaSeconds(done: number, total: number, perSecond: number | null): number | null {
  if (!perSecond || perSecond <= 0 || total <= done) return null;
  return Math.round((total - done) / perSecond);
}

/** One sentence that explains a fit with this computer's own numbers. */
export function fitExplanation(i18n: Pick<I18n, 't' | 'bytes'>, fit: Fit | UseCaseChoice, model?: ModelDef): string {
  const { t, bytes } = i18n;
  const need = bytes(fit.neededBytes);
  const have = bytes(fit.availableBytes);
  if (fit.suitability === 'tooLarge') return t('models.fit.tooLargeWhy', { min: bytes(model?.minRamBytes ?? fit.neededBytes), have });
  if (fit.basis === 'gpu') return t('models.fit.gpu', { need, have });
  if (fit.basis === 'cpuNoAvx2') return t('models.fit.noAvx2');
  if (fit.suitability === 'possible' && model) return t('models.fit.cpuSlow', { rec: bytes(model.recommendedRamBytes), have });
  return t('models.fit.cpu', { need, have });
}

/** Why a model is recommended for a use case (fit in plain words). */
export function recommendationReason(i18n: Pick<I18n, 't' | 'bytes'>, c: UseCaseChoice): string {
  const { t, bytes } = i18n;
  const v = { need: bytes(c.neededBytes), have: bytes(c.availableBytes) };
  if (c.basis === 'gpu') return t('rec.why.gpu', v);
  if (c.basis === 'cpuNoAvx2') return t('rec.why.noAvx2');
  return c.suitability === 'good' ? t('rec.why.cpu', v) : t('rec.why.cpuTight', v);
}

export const fitKey: Record<Fit['suitability'], Key> = { good: 'models.fit.good', possible: 'models.fit.possible', tooLarge: 'models.fit.tooLarge' };
export const fitTone: Record<Fit['suitability'], string> = { good: 'ok', possible: 'warn', tooLarge: 'err' };

/** Order for the Discover grid: active first, then installed, then the recommended model, then fits, then size. */
export function sortForDiscover(views: ModelView[], recommendedId: string | null): ModelView[] {
  const rank = (v: ModelView) =>
    (v.active ? 0 : 10) + (v.state === 'installed' ? 0 : 5) + (v.model.id === recommendedId ? -3 : 0) +
    (v.fit?.suitability === 'good' ? 0 : v.fit?.suitability === 'possible' ? 1 : 3);
  return [...views].sort((a, b) => rank(a) - rank(b) || a.model.sizeBytes - b.model.sizeBytes);
}
