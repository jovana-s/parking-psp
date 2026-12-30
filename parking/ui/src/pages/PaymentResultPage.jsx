import { useEffect, useState } from 'react'
import { Link, useSearchParams } from 'react-router'
import { api } from '../api.js'
import { dateTime, money } from '../format.js'
import { errorText, t, tOr } from '../i18n/index.js'

const CHECK_EVERY_MS = 2000
const MAX_CHECKS = 30

/**
 * Where the PSP sends the driver after the payment (/payments/success, /failed or /error). The address can be typed by
 * anyone, so it only says which order it is about. What is shown always comes from the API.
 */
export default function PaymentResultPage() {
  const [searchParams] = useSearchParams()
  const orderId = searchParams.get('merchantOrderId') ?? ''
  const [payment, setPayment] = useState(null)
  const [error, setError] = useState(null)
  const [gaveUp, setGaveUp] = useState(false)

  // The driver can arrive before the PSP's message about the outcome, so the page asks until the outcome is
  // known. In the same way it waits for the money to be returned.
  useEffect(() => {
    let timer
    let current = true
    let checks = 0

    async function check() {
      try {
        const result = await api(`/payments/${encodeURIComponent(orderId)}`)
        if (!current) return
        setPayment(result)
        if (result.status !== 'PendingPayment' && result.refundStatus !== 'Requested') return
        checks += 1
        if (checks < MAX_CHECKS) timer = setTimeout(check, CHECK_EVERY_MS)
        else setGaveUp(true)
      } catch (err) {
        if (current) setError(errorText(err))
      }
    }

    check()
    return () => {
      current = false
      clearTimeout(timer)
    }
  }, [orderId])

  if (error) return <p className="error" role="alert">{error}</p>
  if (!payment) return <p className="muted">{t('common.loading')}</p>

  const view = viewOf(payment, gaveUp)
  const texts = payment.type === 'Extension' ? 'payment.extension' : 'payment'
  const link = linkOf(payment)

  return (
    <>
      <h1>{t('payment.title')}</h1>
      <div className="card narrow-card" aria-live="polite">
        <h2 className={view.className}>{t(`${texts}.${view.text}.title`)}</h2>
        <p>{t(`${texts}.${view.text}.text`, { until: payment.endsAt ? dateTime(payment.endsAt) : '' })}</p>
        <p className="muted">
          {payment.plate}, {tOr(`zones.names.${payment.zoneCode}`, payment.zoneName)},{' '}
          {t('newSession.minutes', { minutes: payment.minutes })}, {money(payment.amount, payment.currency)}
        </p>
        <Link className="button" to={link.to}>{t(link.text)}</Link>
      </div>
    </>
  )
}

/** After a payment that did not succeed the driver can try again. An extension only while the parking still runs. */
function linkOf(payment) {
  const notPaid = payment.status === 'Failed' || payment.status === 'Expired'
  if (notPaid && payment.type === 'New') return { to: '/sessions/new', text: 'payment.tryAgain' }
  if (notPaid && payment.sessionStatus === 'Active') return { to: `/sessions/${payment.sessionId}/extend`, text: 'payment.tryAgain' }
  return { to: '/sessions', text: 'payment.toSessions' }
}

function viewOf(payment, gaveUp) {
  switch (payment.status) {
    case 'Paid':
      // Paid, but the parking could not be given (e.g. the confirmation came after the paid time), so the money is returned.
      return payment.refundStatus === 'None'
        ? { text: 'paid', className: 'success' }
        : { text: `refund${payment.refundStatus}`, className: payment.refundStatus === 'Completed' ? 'success' : 'error' }
    case 'Failed':
      return { text: 'failed', className: 'error' }
    case 'Expired':
      return { text: 'expired', className: 'error' }
    default:
      return { text: gaveUp ? 'late' : 'checking', className: 'muted' }
  }
}
