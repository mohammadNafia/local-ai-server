import { ApiError } from './api';
import { en } from './strings';
import type { I18n, Key } from './i18n';

/**
 * Turns any error into a sentence in the current language, with what to do next. Server errors carry a stable code
 * ({error:{code,message}}); a known code is translated here, an unknown one falls back to the server's own (English) message.
 */
export function errorMessage(t: I18n['t'], e: unknown): string {
  if (e instanceof ApiError) {
    if (e.code === 'SETTINGS_INVALID' || e.code === 'VALIDATION_FAILED') return t('err.SETTINGS_INVALID', { detail: e.message });
    const key = ('err.' + e.code) as Key;
    if (key in en) return t(key);
    return e.message || t('err.generic');
  }
  if (e instanceof Error && e.message) return e.message;
  return t('err.generic');
}

/** The code of an error when it has one (to decide what to show next, e.g. a "Resume" button after DOWNLOAD_FAILED). */
export const errorCode = (e: unknown): string | null => (e instanceof ApiError ? e.code : null);

/** A job or status that failed with a code and an English message: translated when the code is known. */
export function codeMessage(t: I18n['t'], code: string | null | undefined, fallback?: string | null): string {
  if (code) {
    const key = ('err.' + code) as Key;
    if (key in en) return t(key);
  }
  return fallback || t('err.generic');
}
