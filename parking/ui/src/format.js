import { locale, t, tOr } from './i18n/index.js'

const WEEK = ['Mon', 'Tue', 'Wed', 'Thu', 'Fri', 'Sat', 'Sun']

/** "120 RSD", "2 EUR", "110,50 RSD" in the format of the UI language. */
export function money(amount, currency) {
  return new Intl.NumberFormat(locale, {
    style: 'currency',
    currency,
    currencyDisplay: 'code',
    minimumFractionDigits: 0,
    maximumFractionDigits: 2,
  }).format(amount)
}

/** Name of a zone in the UI language. */
export function zoneName(zone) {
  return tOr(`zones.names.${zone.code}`, zone.name)
}

/** Zones first, then locations; each group by code. */
export function byKindAndCode(a, b) {
  return (a.kind === b.kind ? 0 : a.kind === 'Zone' ? -1 : 1) || a.code.localeCompare(b.code)
}

/** Local time of day from a UTC time, e.g. "14:30". */
export function clock(utc) {
  return new Intl.DateTimeFormat(locale, { hour: '2-digit', minute: '2-digit' }).format(new Date(utc))
}

/** Date and time from a UTC time, e.g. "18. 12. 14:30". */
export function dateTime(utc) {
  return new Intl.DateTimeFormat(locale, { day: 'numeric', month: 'numeric', hour: '2-digit', minute: '2-digit' }).format(new Date(utc))
}

/** Remaining time from milliseconds: "1 h 05 min" or "4 min 07 s". */
export function duration(ms) {
  const total = Math.max(0, Math.floor(ms / 1000))
  const hours = Math.floor(total / 3600)
  const minutes = Math.floor((total % 3600) / 60)
  const seconds = total % 60
  const pad = (n) => String(n).padStart(2, '0')
  return hours > 0 ? `${hours} h ${pad(minutes)} min` : `${minutes} min ${pad(seconds)} s`
}

/** "07:00:00" from the API becomes "07:00". */
export function time(value) {
  return value.slice(0, 5)
}

/** ["Mon", ..., "Sat"] becomes "pon–sub"; all seven days become "svaki dan". */
export function days(list) {
  if (list.length === 7) {
    return t('days.everyDay')
  }

  // Consecutive days are joined into ranges.
  const indexes = list.map((d) => WEEK.indexOf(d)).sort((a, b) => a - b)
  const ranges = []
  for (const index of indexes) {
    const last = ranges.at(-1)
    if (last && index === last[1] + 1) {
      last[1] = index
    } else {
      ranges.push([index, index])
    }
  }

  return ranges
    .map(([from, to]) => (from === to ? t(`days.${WEEK[from]}`) : `${t(`days.${WEEK[from]}`)}–${t(`days.${WEEK[to]}`)}`))
    .join(', ')
}
