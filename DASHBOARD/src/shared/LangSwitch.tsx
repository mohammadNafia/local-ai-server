import { useI18n } from './i18n';
import { Globe } from './icons';

/** One button: shows the other language's own name, so an Arabic reader finds "العربية" and an English reader finds "English". */
export function LangSwitch({ className = '' }: { className?: string }) {
  const { lang, setLang, t } = useI18n();
  const other = lang === 'ar' ? 'en' : 'ar';
  return (
    <button
      type="button"
      className={'lang-switch ' + className}
      onClick={() => setLang(other)}
      lang={other}
      aria-label={`${t('lang.label')}: ${t('lang.switch')}`}
    >
      <span aria-hidden className="lang-globe">
        <Globe />
      </span>
      {t('lang.switch')}
    </button>
  );
}
