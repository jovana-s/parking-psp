import { t } from '../i18n/index.js'

/** The app's sign: a white "P" on a dark blue square, like a parking sign. */
export default function Logo() {
  return (
    <span className="logo">
      <svg viewBox="0 0 32 32" width="28" height="28" aria-hidden="true">
        <rect width="32" height="32" rx="7" fill="currentColor" />
        <path d="M11 25V7h6.5a5.5 5.5 0 0 1 0 11H11" fill="none" stroke="#fff" strokeWidth="3.2" strokeLinejoin="round" />
      </svg>
      <span>{t('app.title')}</span>
    </span>
  )
}
