import { useEffect, useState } from 'react'
import { Link } from 'react-router'
import { api } from '../api.js'
import { byKindAndCode, days, money, time, zoneName } from '../format.js'
import { errorText, t } from '../i18n/index.js'

export default function ZonesPage() {
  const [zones, setZones] = useState(null)
  const [error, setError] = useState(null)

  useEffect(() => {
    api('/zones').then((list) => setZones(list.sort(byKindAndCode))).catch((err) => setError(errorText(err)))
  }, [])

  return (
    <>
      <h1>{t('zones.title')}</h1>
      {error && <p className="error">{error}</p>}
      {!error && zones === null && <p className="muted">{t('common.loading')}</p>}
      <div className="grid">
        {zones?.map((zone) => <ZoneCard key={zone.id} zone={zone} />)}
      </div>
    </>
  )
}

function ZoneCard({ zone }) {
  return (
    <section className="card zone">
      <div className="zone-head">
        <h2>{zoneName(zone)}</h2>
        <span className="badge">{t(`zones.kind.${zone.kind}`)}</span>
      </div>

      <dl className="facts">
        <dt>{t('zones.price')}</dt>
        <dd>
          {zone.tariffs.map((tariff) => (
            <div key={`${tariff.from}-${tariff.to}`}>
              {money(tariff.price, zone.currency)}
              {tariff.unitMinutes === 60 ? t('zones.perHour') : t('zones.perMinutes', { minutes: tariff.unitMinutes })}
              {zone.tariffs.length > 1 && <span className="muted"> ({time(tariff.from)}–{time(tariff.to)})</span>}
            </div>
          ))}
        </dd>

        <dt>{t('zones.billing')}</dt>
        <dd>{days(zone.billingDays)}, {time(zone.billingStart)}–{time(zone.billingEnd)}</dd>

        <dt>{t('zones.duration')}</dt>
        <dd>{t('zones.durationValue', { min: zone.minMinutes, max: zone.maxMinutes, step: zone.stepMinutes })}</dd>

        <dt>{t('zones.extension')}</dt>
        <dd>
          {zone.extensionAllowed
            ? t('zones.extensionValue', { count: zone.maxExtensions, minutes: zone.maxExtensionMinutes })
            : t('zones.extensionNotAllowed')}
        </dd>
      </dl>

      <Link className="button" to={`/sessions/new?zone=${zone.id}`}>{t('zones.park')}</Link>
    </section>
  )
}
