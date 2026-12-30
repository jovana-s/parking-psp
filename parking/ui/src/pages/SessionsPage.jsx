import { useEffect, useState } from 'react'
import { Link } from 'react-router'
import { api } from '../api.js'
import { dateTime, duration, money } from '../format.js'
import { errorText, t, tOr } from '../i18n/index.js'

export default function SessionsPage() {
  const [sessions, setSessions] = useState(null)
  const [error, setError] = useState(null)
  const now = useNow()

  useEffect(() => {
    api('/sessions').then(setSessions).catch((err) => setError(errorText(err)))
  }, [])

  if (error) return <p className="error">{error}</p>
  if (!sessions) return <p className="muted">{t('common.loading')}</p>

  // A session whose time ran out while the page is open moves to the history without reloading.
  const isRunning = (s) => s.status === 'Active' && new Date(s.endsAt) > now
  const active = sessions.filter(isRunning)
  // The time can run out while an extension is being paid. The outcome decides whether the parking goes on.
  const isWaiting = (s) => s.status === 'Pending' || (!isRunning(s) && isBeingExtended(s))
  const pending = sessions.filter(isWaiting)
  const history = sessions.filter((s) => !isRunning(s) && !isWaiting(s))

  return (
    <>
      <h1>{t('sessions.title')}</h1>

      {sessions.length === 0 && (
        <div className="card">
          <p>{t('sessions.empty')}</p>
          <Link className="button" to="/sessions/new">{t('nav.newSession')}</Link>
        </div>
      )}

      {active.length > 0 && (
        <section>
          <h2>{t('sessions.active')}</h2>
          {active.map((s) => (
            <article key={s.id} className="card session active-session">
              <SessionHeader session={s} />
              <div className="remaining">
                <span className="muted">{t('sessions.remaining')}</span>
                <strong>{duration(new Date(s.endsAt) - now)}</strong>
              </div>
              <p className="muted">{t('sessions.until', { time: dateTime(s.endsAt) })}</p>
              {!isBeingExtended(s) && (
                <Link className="button" to={`/sessions/${s.id}/extend`}>{t('sessions.extend')}</Link>
              )}
              <Orders orders={s.orders} />
            </article>
          ))}
        </section>
      )}

      {pending.length > 0 && (
        <section>
          <h2>{t('sessions.pending')}</h2>
          {pending.map((s) => (
            <article key={s.id} className="card session">
              <SessionHeader session={s} status="Pending" />
              <p className="muted">{t(s.status === 'Pending' ? 'sessions.pendingHint' : 'sessions.extensionPendingHint')}</p>
              <Orders orders={s.orders} />
            </article>
          ))}
        </section>
      )}

      {history.length > 0 && (
        <section>
          <h2>{t('sessions.history')}</h2>
          {history.map((s) => (
            <article key={s.id} className="card session">
              <SessionHeader session={s} status={s.status === 'Active' ? 'Expired' : s.status} />
              {s.startsAt && (
                <p className="muted">{dateTime(s.startsAt)} – {dateTime(s.endsAt)}</p>
              )}
              <Orders orders={s.orders} />
            </article>
          ))}
        </section>
      )}
    </>
  )
}

function isBeingExtended(session) {
  return session.orders.some((o) => o.type === 'Extension' && o.status === 'PendingPayment')
}

function SessionHeader({ session, status = session.status }) {
  return (
    <div className="session-head">
      <span className="plate">{session.plate}</span>
      <span>{tOr(`zones.names.${session.zoneCode}`, session.zoneName)}</span>
      <span className={`badge status-${status.toLowerCase()}`}>{t(`sessions.status.${status}`)}</span>
    </div>
  )
}

/** The payments of a session: the first purchase and every extension. */
function Orders({ orders }) {
  return (
    <ul className="orders">
      {orders.map((o, index) => (
        <li key={index}>
          <span>{t(`sessions.orderType.${o.type}`)}, {t('newSession.minutes', { minutes: o.minutes })}</span>
          <span>{money(o.amount, o.currency)}</span>
          <span className="muted">{o.paymentUrl
              ? <a href={o.paymentUrl}>{t('sessions.continuePayment')}</a>
              : t(o.refundStatus === 'None' ? `sessions.orderStatus.${o.status}` : `sessions.refundStatus.${o.refundStatus}`)}</span>
        </li>
      ))}
    </ul>
  )
}

/** The current time, refreshed every second for the countdown. */
function useNow() {
  const [now, setNow] = useState(() => new Date())
  useEffect(() => {
    const timer = setInterval(() => setNow(new Date()), 1000)
    return () => clearInterval(timer)
  }, [])
  return now
}
