import { describe, expect, it } from 'vitest';
import type { ModelDef, ModelView } from '../types';
import { translate, formatBytes } from '../../shared/i18n';
import { ar, en } from '../../shared/strings';
import { diskNeeded, emptyFilters, etaSeconds, filterModels, fitExplanation, modelName, normalize, sizeBucket, sortForDiscover, strengths } from './modelLogic';

const GB = 1 << 30;
function model(id: string, over: Partial<ModelDef> = {}): ModelDef {
  return {
    id, tier: 'fast', displayName: id, description: '', fileName: id + '.gguf', downloadUrl: '', sha256: '', sizeBytes: GB,
    minRamBytes: 4 * GB, recommendedRamBytes: 8 * GB, contextLength: 8192, family: 'Qwen', parameters: '1.5B', quantization: 'Q4_K_M',
    license: 'apache-2.0', origin: 'catalog', localPath: null, isExternal: false,
    details: { provider: 'Alibaba', uses: ['chat'], arabic: 'yes', sourceUrl: null, estimated: false, text: {} },
    ...over,
  };
}
const view = (m: ModelDef, over: Partial<ModelView> = {}): ModelView => ({
  model: m, state: 'notInstalled', partialBytes: 0, active: false, loaded: false, job: null,
  fit: { modelId: m.id, suitability: 'good', runsOnGpu: false, reason: '', neededBytes: GB, availableBytes: 8 * GB, basis: 'cpu' },
  ...over,
});
const useLabel = (u: string) => [en[('use.' + u) as keyof typeof en] ?? u, ar[('use.' + u) as keyof typeof ar] ?? u];

const coder = model('coder', {
  sizeBytes: 4.4 * GB,
  details: {
    provider: 'Alibaba', uses: ['coding'], arabic: 'limited', sourceUrl: null, estimated: false,
    text: { en: { displayName: 'Coder', description: 'Writes code', strengths: ['Good at code'], limitations: [] }, ar: { displayName: 'المبرمج', description: null, strengths: [], limitations: [] } },
  },
});
const llama = model('llama', { family: 'Llama', details: { provider: 'Meta', uses: ['chat', 'writing'], arabic: 'no', sourceUrl: null, estimated: false, text: {} } });
const fast = model('fast', { sizeBytes: 1.1 * GB, details: { provider: 'Alibaba', uses: ['chat', 'fast'], arabic: 'yes', sourceUrl: null, estimated: false, text: {} } });
const views = [view(coder), view(llama, { state: 'installed' }), view(fast, { fit: { ...view(fast).fit!, suitability: 'tooLarge' } })];

describe('model text', () => {
  it('uses the Arabic name when there is one and falls back to English', () => {
    expect(modelName(coder, 'ar')).toBe('المبرمج');
    expect(modelName(coder, 'en')).toBe('Coder');
    expect(strengths(coder, 'ar')).toEqual(['Good at code']);
  });

  it('normalizes Arabic spelling variants', () => {
    expect(normalize('البرمجة')).toBe(normalize('البرمجه'));
    expect(normalize('أداة')).toBe('اداه');
  });
});

describe('filters', () => {
  const ids = (f = emptyFilters) => filterModels(views, f, useLabel).map((v) => v.model.id);
  it('finds models by use in either language, by provider and by family', () => {
    expect(ids({ ...emptyFilters, query: 'برمجة' })).toEqual(['coder']);
    expect(ids({ ...emptyFilters, query: 'coding' })).toEqual(['coder']);
    expect(ids({ ...emptyFilters, query: 'llama' })).toEqual(['llama']);
    expect(ids({ ...emptyFilters, query: 'meta' })).toEqual(['llama']);
  });
  it('filters by use, size, provider, fit, Arabic and installed state', () => {
    expect(ids({ ...emptyFilters, use: 'fast' })).toEqual(['fast']);
    expect(ids({ ...emptyFilters, size: 'l' })).toEqual(['coder']);
    expect(ids({ ...emptyFilters, provider: 'Meta' })).toEqual(['llama']);
    expect(ids({ ...emptyFilters, fitsOnly: true })).toEqual(['coder', 'llama']);
    expect(ids({ ...emptyFilters, arabicOnly: true })).toEqual(['fast']);
    expect(ids({ ...emptyFilters, installedOnly: true })).toEqual(['llama']);
  });
  it('buckets sizes', () => {
    expect(sizeBucket(1.9 * GB)).toBe('s');
    expect(sizeBucket(3 * GB)).toBe('m');
    expect(sizeBucket(4.5 * GB)).toBe('l');
  });
});

describe('downloads and fits', () => {
  it('needs the remaining bytes plus headroom', () => {
    expect(diskNeeded(view(coder, { partialBytes: GB }), 512 << 20)).toBeCloseTo(3.4 * GB + (512 << 20), 0);
  });
  it('computes time left only with a real speed', () => {
    expect(etaSeconds(50, 150, 10)).toBe(10);
    expect(etaSeconds(50, 150, null)).toBeNull();
  });
  it('explains a fit with the real numbers', () => {
    const i18n = { t: (k: keyof typeof en, v?: Record<string, string | number>) => translate('en', k, v), bytes: (n: number | null | undefined) => formatBytes('en', n) };
    const gpu = { ...view(coder).fit!, basis: 'gpu' as const, neededBytes: 5 * GB, availableBytes: 8 * GB };
    expect(fitExplanation(i18n, gpu, coder)).toBe('Runs on the graphics card: needs 5.0 GB of 8.0 GB video memory.');
    const big = { ...gpu, suitability: 'tooLarge' as const, availableBytes: 2 * GB };
    expect(fitExplanation(i18n, big, coder)).toBe('Needs at least 4.0 GB of memory; this computer has 2.0 GB.');
  });
  it('puts the active and installed models first', () => {
    const order = sortForDiscover([view(coder), view(llama, { state: 'installed', active: true }), view(fast)], 'fast').map((v) => v.model.id);
    expect(order[0]).toBe('llama');
    expect(order[1]).toBe('fast');
  });
});
