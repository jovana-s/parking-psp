import { Link } from 'react-router'
import { t } from '../i18n/index.js'

export default function NotFound() {
  return (
    <main className="page">
      <h1>{t('notFound.title')}</h1>
      <Link to="/">{t('notFound.back')}</Link>
    </main>
  )
}
