import { useState } from 'react'
import { Link } from 'react-router'
import { useAuth } from '../auth.jsx'
import GuestPage from '../components/GuestPage.jsx'
import { errorText, t } from '../i18n/index.js'

export default function LoginPage() {
  const { login } = useAuth()
  const [email, setEmail] = useState('')
  const [password, setPassword] = useState('')
  const [error, setError] = useState(null)
  const [busy, setBusy] = useState(false)

  async function submit(event) {
    event.preventDefault()
    setBusy(true)
    setError(null)
    try {
      // Once logged in, GuestOnly in App.jsx leads to the page the user wanted to open.
      await login(email, password)
    } catch (err) {
      setError(errorText(err))
      setBusy(false)
    }
  }

  return (
    <GuestPage title={t('login.title')}>
      <form onSubmit={submit}>
        {error && <p className="error" role="alert">{error}</p>}
        <div className="field">
          <label htmlFor="email">{t('fields.email')}</label>
          <input id="email" type="email" autoComplete="email" required value={email}
            onChange={(e) => setEmail(e.target.value)} />
        </div>
        <div className="field">
          <label htmlFor="password">{t('fields.password')}</label>
          <input id="password" type="password" autoComplete="current-password" required value={password}
            onChange={(e) => setPassword(e.target.value)} />
        </div>
        <button type="submit" className="full" disabled={busy}>{t('login.submit')}</button>
      </form>
      <p className="muted switch">
        {t('login.noAccount')} <Link to="/register">{t('login.toRegister')}</Link>
      </p>
    </GuestPage>
  )
}
