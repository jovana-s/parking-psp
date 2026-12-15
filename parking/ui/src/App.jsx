import { useEffect, useState } from 'react'

const LABELS = {
  loading: 'Checking...',
  up: 'API is running, database is reachable',
  down: 'API is unavailable',
}

export default function App() {
  const [state, setState] = useState('loading')

  useEffect(() => {
    const controller = new AbortController()

    fetch('/api/health', { signal: controller.signal })
      .then((res) => setState(res.ok ? 'up' : 'down'))
      .catch((err) => {
        if (err.name !== 'AbortError') setState('down')
      })

    return () => controller.abort()
  }, [])

  return (
    <main className="page">
      <h1>Parking system</h1>
      <p className={`status status-${state}`}>{LABELS[state]}</p>
    </main>
  )
}
