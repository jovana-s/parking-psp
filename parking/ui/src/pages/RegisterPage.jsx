import { useState } from 'react'
import { Link, useNavigate } from 'react-router'
import { api } from '../api.js'
import { useAuth } from '../auth.jsx'
import GuestPage from '../components/GuestPage.jsx'
import { errorText, t } from '../i18n/index.js'

const MIN_PASSWORD_LENGTH = 12
const MAX_PASSWORD_LENGTH = 128

export default function RegisterPage() {
  const { login } = useAuth()
  const navigate = useNavigate()
  const [form, setForm] = useState({ fullName: '', email: '', password: '', repeatPassword: '' })
  const [error, setError] = useState(null)
  const [busy, setBusy] = useState(false)

  const change = (field) => (e) => setForm({ ...form, [field]: e.target.value })

  async function submit(event) {
    event.preventDefault()
    if (form.password !== form.repeatPassword) {
      setError(t('register.passwordsDiffer'))
      return
    }

    setBusy(true)
    setError(null)
    try {
      const { fullName, email, password } = form
      await api('/auth/register', { method: 'POST', body: { fullName, email, password } })
      // The new user is logged in right away.
      await login(email, password)
      navigate('/', { replace: true })
    } catch (err) {
      setError(errorText(err))
      setBusy(false)
    }
  }

  return (
    <GuestPage title={t('register.title')}>
      <form onSubmit={submit}>
        {error && <p className="error" role="alert">{error}</p>}
        <div className="field">
          <label htmlFor="fullName">{t('fields.fullName')}</label>
          <input id="fullName" autoComplete="name" required maxLength={200} value={form.fullName}
            onChange={change('fullName')} />
        </div>
        <div className="field">
          <label htmlFor="email">{t('fields.email')}</label>
          <input id="email" type="email" autoComplete="email" required value={form.email} onChange={change('email')} />
        </div>
        <div className="field">
          <label htmlFor="password">{t('fields.password')}</label>
          <input id="password" type="password" autoComplete="new-password" required
            minLength={MIN_PASSWORD_LENGTH} maxLength={MAX_PASSWORD_LENGTH} value={form.password}
            onChange={change('password')} />
          <span className="hint">{t('register.passwordHint', { min: MIN_PASSWORD_LENGTH })}</span>
        </div>
        <div className="field">
          <label htmlFor="repeatPassword">{t('fields.repeatPassword')}</label>
          <input id="repeatPassword" type="password" autoComplete="new-password" required
            value={form.repeatPassword} onChange={change('repeatPassword')} />
        </div>
        <button type="submit" className="full" disabled={busy}>{t('register.submit')}</button>
      </form>
      <p className="muted switch">
        {t('register.haveAccount')} <Link to="/login">{t('register.toLogin')}</Link>
      </p>
    </GuestPage>
  )
}
