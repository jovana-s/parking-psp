import { useEffect, useMemo, useState } from 'react'
import { Link, useSearchParams } from 'react-router'
import { api } from '../api.js'
import { byKindAndCode, clock, money, zoneName } from '../format.js'
import { newIdempotencyKey } from '../idempotency.js'
import { errorText, t } from '../i18n/index.js'

export default function NewSessionPage() {
  const [searchParams] = useSearchParams()
  const [zones, setZones] = useState(null)
  const [vehicles, setVehicles] = useState(null)
  const [loadError, setLoadError] = useState(null)

  const [zoneId, setZoneId] = useState(searchParams.get('zone') ?? '')
  const [vehicleId, setVehicleId] = useState('')
  const [minutes, setMinutes] = useState(0)

  const [quote, setQuote] = useState(null)
  const [quoteError, setQuoteError] = useState(null)
  const [payError, setPayError] = useState(null)
  const [paying, setPaying] = useState(false)

  useEffect(() => {
    Promise.all([api('/zones'), api('/vehicles')])
      .then(([zoneList, vehicleList]) => {
        zoneList.sort(byKindAndCode)
        setZones(zoneList)
        setVehicles(vehicleList)
        setZoneId((current) => (zoneList.some((z) => z.id === current) ? current : zoneList[0]?.id ?? ''))
        setVehicleId(vehicleList[0]?.id ?? '')
      })
      .catch((err) => setLoadError(errorText(err)))
  }, [])

  const zone = zones?.find((z) => z.id === zoneId)

  // The allowed durations of the chosen zone: min, min + step, ... max.
  const durations = useMemo(() => {
    if (!zone) return []
    const list = []
    for (let m = zone.minMinutes; m <= zone.maxMinutes; m += zone.stepMinutes) list.push(m)
    return list
  }, [zone])

  // A new zone starts with its shortest duration.
  useEffect(() => {
    if (zone) setMinutes(zone.minMinutes)
  }, [zone])

  // The price is asked from the server every time the zone or the duration changes.
  useEffect(() => {
    if (!zone || !durations.includes(minutes)) return
    let current = true
    setQuote(null)
    setQuoteError(null)
    setPayError(null)
    api(`/zones/${zone.id}/price?minutes=${minutes}`)
      .then((q) => current && setQuote(q))
      .catch((err) => current && setQuoteError(errorText(err)))
    return () => {
      current = false
    }
  }, [zone, minutes, durations])

  // One key per choice: a double click repeats the same request, a different choice is a new request.
  // After a payment that ended without success the same choice is a new request too.
  const [endedPayments, setEndedPayments] = useState(0)
  const idempotencyKey = useMemo(
    () => newIdempotencyKey(),
    [zoneId, vehicleId, minutes, quote?.amount, endedPayments],
  )

  async function pay(event) {
    event.preventDefault()
    setPaying(true)
    setPayError(null)
    try {
      const session = await api('/sessions', {
        method: 'POST',
        headers: { 'Idempotency-Key': idempotencyKey },
        body: { zoneId, vehicleId, minutes, expectedAmount: quote.amount },
      })
      // To the PSP, where the driver chooses how to pay.
      window.location.assign(session.paymentUrl)
    } catch (err) {
      setPayError(errorText(err))
      setPaying(false)
      if (err.code === 'payment_ended') setEndedPayments((count) => count + 1)
      if (err.code === 'price_changed') {
        // Show the new price; the driver confirms it with another click.
        api(`/zones/${zoneId}/price?minutes=${minutes}`).then(setQuote).catch(() => {})
      }
    }
  }

  if (loadError) return <p className="error">{loadError}</p>
  if (!zones || !vehicles) return <p className="muted">{t('common.loading')}</p>

  return (
    <>
      <h1>{t('newSession.title')}</h1>

      {vehicles.length === 0 ? (
        <div className="card">
          <p>{t('newSession.noVehicles')}</p>
          <Link className="button" to="/vehicles">{t('newSession.addVehicle')}</Link>
        </div>
      ) : (
        <form className="card narrow-card" onSubmit={pay}>
          <div className="field">
            <label htmlFor="zone">{t('fields.zone')}</label>
            <select id="zone" value={zoneId} onChange={(e) => setZoneId(e.target.value)}>
              {zones.map((z) => <option key={z.id} value={z.id}>{zoneName(z)}</option>)}
            </select>
          </div>

          <div className="field">
            <label htmlFor="vehicle">{t('fields.vehicle')}</label>
            <select id="vehicle" value={vehicleId} onChange={(e) => setVehicleId(e.target.value)}>
              {vehicles.map((v) => <option key={v.id} value={v.id}>{v.plate}</option>)}
            </select>
          </div>

          <div className="field">
            <label htmlFor="minutes">{t('fields.duration')}</label>
            <select id="minutes" value={minutes} onChange={(e) => setMinutes(Number(e.target.value))}>
              {durations.map((m) => <option key={m} value={m}>{t('newSession.minutes', { minutes: m })}</option>)}
            </select>
          </div>

          <div className="price-box" aria-live="polite">
            {quoteError && <p className="error">{quoteError}</p>}
            {!quoteError && !quote && <p className="muted">{t('newSession.calculating')}</p>}
            {quote && (
              <>
                <div className="price">{money(quote.amount, quote.currency)}</div>
                <div className="muted">
                  {t('newSession.period', { from: clock(quote.startsAtUtc), to: clock(quote.endsAtUtc) })}
                </div>
              </>
            )}
          </div>

          {payError && <p className="error" role="alert">{payError}</p>}
          <button type="submit" className="full" disabled={!quote || paying}>
            {paying ? t('newSession.redirecting') : t('newSession.pay')}
          </button>
          <p className="hint center">{t('newSession.payHint')}</p>
        </form>
      )}
    </>
  )
}
