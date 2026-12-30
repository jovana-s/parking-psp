import { useCallback, useEffect, useMemo, useState } from 'react'
import { Link, useParams } from 'react-router'
import { api } from '../api.js'
import { clock, money } from '../format.js'
import { newIdempotencyKey } from '../idempotency.js'
import { errorText, t } from '../i18n/index.js'

/** Buys more time for a running session. The server says which durations are allowed and what each of them costs. */
export default function ExtendSessionPage() {
  const { sessionId } = useParams()
  const [options, setOptions] = useState(null)
  const [loadError, setLoadError] = useState(null)
  const [minutes, setMinutes] = useState(null)
  const [payError, setPayError] = useState(null)
  const [paying, setPaying] = useState(false)

  const loadOptions = useCallback(
    () => api(`/sessions/${sessionId}/extension-options`).then(setOptions).catch((err) => setLoadError(errorText(err))),
    [sessionId],
  )

  useEffect(() => {
    loadOptions()
  }, [loadOptions])

  // The shortest extension until the driver chooses another one.
  const option = options?.find((o) => o.minutes === minutes) ?? options?.[0]

  // One key per choice, as for a new session: a double click repeats the same request.
  const [endedPayments, setEndedPayments] = useState(0)
  const idempotencyKey = useMemo(() => newIdempotencyKey(), [sessionId, option?.minutes, option?.amount, endedPayments])

  async function pay(event) {
    event.preventDefault()
    setPaying(true)
    setPayError(null)
    try {
      const payment = await api(`/sessions/${sessionId}/extensions`, {
        method: 'POST',
        headers: { 'Idempotency-Key': idempotencyKey },
        body: { minutes: option.minutes, expectedAmount: option.amount },
      })
      // To the PSP, where the driver chooses how to pay.
      window.location.assign(payment.paymentUrl)
    } catch (err) {
      setPayError(errorText(err))
      setPaying(false)
      if (err.code === 'payment_ended') setEndedPayments((count) => count + 1)
      // Show the new price; the driver confirms it with another click.
      if (err.code === 'price_changed') loadOptions()
    }
  }

  return (
    <>
      <h1>{t('extendSession.title')}</h1>

      {loadError && (
        <div className="card narrow-card">
          <p role="alert">{loadError}</p>
          <Link className="button" to="/sessions">{t('payment.toSessions')}</Link>
        </div>
      )}

      {!loadError && !option && <p className="muted">{t('common.loading')}</p>}

      {!loadError && option && (
        <form className="card narrow-card" onSubmit={pay}>
          <p className="muted">{t('extendSession.current', { time: clock(option.startsAtUtc) })}</p>

          <div className="field">
            <label htmlFor="minutes">{t('extendSession.duration')}</label>
            <select id="minutes" value={option.minutes} onChange={(e) => setMinutes(Number(e.target.value))}>
              {options.map((o) => (
                <option key={o.minutes} value={o.minutes}>{t('newSession.minutes', { minutes: o.minutes })}</option>
              ))}
            </select>
          </div>

          <div className="price-box" aria-live="polite">
            <div className="price">{money(option.amount, option.currency)}</div>
            <div className="muted">{t('extendSession.newEnd', { time: clock(option.endsAtUtc) })}</div>
          </div>

          {payError && <p className="error" role="alert">{payError}</p>}
          <button type="submit" className="full" disabled={paying}>
            {paying ? t('newSession.redirecting') : t('extendSession.pay')}
          </button>
          <p className="hint center">{t('extendSession.hint')}</p>
        </form>
      )}
    </>
  )
}
