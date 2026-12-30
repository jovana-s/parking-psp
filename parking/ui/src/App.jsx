import { Navigate, Outlet, Route, Routes, useLocation } from 'react-router'
import { useAuth } from './auth.jsx'
import Layout from './components/Layout.jsx'
import { t } from './i18n/index.js'
import NotFound from './pages/NotFound.jsx'
import ExtendSessionPage from './pages/ExtendSessionPage.jsx'
import LoginPage from './pages/LoginPage.jsx'
import NewSessionPage from './pages/NewSessionPage.jsx'
import PaymentResultPage from './pages/PaymentResultPage.jsx'
import RegisterPage from './pages/RegisterPage.jsx'
import SessionsPage from './pages/SessionsPage.jsx'
import VehiclesPage from './pages/VehiclesPage.jsx'
import ZonesPage from './pages/ZonesPage.jsx'

export default function App() {
  const { loading } = useAuth()

  if (loading) {
    return <p className="page muted">{t('common.loading')}</p>
  }

  return (
    <Routes>
      <Route element={<GuestOnly />}>
        <Route path="/login" element={<LoginPage />} />
        <Route path="/register" element={<RegisterPage />} />
      </Route>
      <Route element={<RequireLogin />}>
        <Route element={<Layout />}>
          <Route path="/" element={<Navigate to="/sessions" replace />} />
          <Route path="/sessions" element={<SessionsPage />} />
          <Route path="/sessions/new" element={<NewSessionPage />} />
          <Route path="/sessions/:sessionId/extend" element={<ExtendSessionPage />} />
          <Route path="/payments/:outcome" element={<PaymentResultPage />} />
          <Route path="/vehicles" element={<VehiclesPage />} />
          <Route path="/zones" element={<ZonesPage />} />
        </Route>
      </Route>
      <Route path="*" element={<NotFound />} />
    </Routes>
  )
}

/** Pages for logged-in users: anyone else is sent to the login page, and back here after logging in. */
function RequireLogin() {
  const { user } = useAuth()
  const location = useLocation()
  return user ? <Outlet /> : <Navigate to="/login" replace state={{ from: location.pathname + location.search }} />
}

/** The login and registration pages make no sense once logged in: the user goes on to the page they wanted to open. */
function GuestOnly() {
  const { user } = useAuth()
  const location = useLocation()
  return user ? <Navigate to={location.state?.from ?? '/'} replace /> : <Outlet />
}
