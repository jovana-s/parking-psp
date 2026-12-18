import { useEffect, useState } from 'react'
import { api } from '../api.js'
import { errorText, t } from '../i18n/index.js'

export default function VehiclesPage() {
  const [vehicles, setVehicles] = useState(null)
  const [loadError, setLoadError] = useState(null)
  const [plate, setPlate] = useState('')
  const [error, setError] = useState(null)
  const [busy, setBusy] = useState(false)

  useEffect(() => {
    api('/vehicles').then(setVehicles).catch((err) => setLoadError(errorText(err)))
  }, [])

  async function add(event) {
    event.preventDefault()
    setBusy(true)
    setError(null)
    try {
      const vehicle = await api('/vehicles', { method: 'POST', body: { plate } })
      setVehicles([...vehicles, vehicle].sort((a, b) => a.plate.localeCompare(b.plate)))
      setPlate('')
    } catch (err) {
      setError(errorText(err))
    } finally {
      setBusy(false)
    }
  }

  return (
    <>
      <h1>{t('vehicles.title')}</h1>

      <form className="card" onSubmit={add}>
        <h2>{t('vehicles.addTitle')}</h2>
        {error && <p className="error" role="alert">{error}</p>}
        <div className="field">
          <label htmlFor="plate">{t('fields.plate')}</label>
          <div className="row">
            <input id="plate" required maxLength={20} placeholder="BG 123-AB" value={plate}
              onChange={(e) => setPlate(e.target.value)} />
            <button type="submit" disabled={busy || vehicles === null}>{t('vehicles.add')}</button>
          </div>
        </div>
      </form>

      <div className="card">
        {loadError && <p className="error">{loadError}</p>}
        {!loadError && vehicles === null && <p className="muted">{t('common.loading')}</p>}
        {vehicles?.length === 0 && <p className="muted">{t('vehicles.empty')}</p>}
        {vehicles?.length > 0 && (
          <ul className="list">
            {vehicles.map((v) => <li key={v.id} className="plate">{v.plate}</li>)}
          </ul>
        )}
      </div>
    </>
  )
}
