import { Link, NavLink, Outlet } from 'react-router'
import { useAuth } from '../auth.jsx'
import Logo from './Logo.jsx'
import { t } from '../i18n/index.js'

/** Header with navigation for logged-in users, and the current page below it. */
export default function Layout() {
  const { user, logout } = useAuth()

  return (
    <>
      <header className="header">
        <div className="header-inner">
          <Link to="/" className="brand"><Logo /></Link>
          <nav className="nav">
            <NavLink to="/sessions/new">{t('nav.newSession')}</NavLink>
            <NavLink to="/sessions" end>{t('nav.sessions')}</NavLink>
            <NavLink to="/vehicles">{t('nav.vehicles')}</NavLink>
            <NavLink to="/zones">{t('nav.zones')}</NavLink>
          </nav>
          <div className="user">
            <span className="muted">{user.fullName}</span>
            <button type="button" className="link" onClick={logout}>{t('nav.logout')}</button>
          </div>
        </div>
      </header>
      <main className="page">
        <Outlet />
      </main>
    </>
  )
}
