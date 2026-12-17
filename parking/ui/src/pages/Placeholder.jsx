import { t } from '../i18n/index.js'

/** Temporary page until the real one is built. */
export default function Placeholder({ titleKey }) {
  return <h1>{t(titleKey)}</h1>
}
