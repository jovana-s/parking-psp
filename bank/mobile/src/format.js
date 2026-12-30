import { locale } from './i18n'

/** "117,46 RSD". Payments by QR code are always in RSD. */
export function money(amount) {
  return `${new Intl.NumberFormat(locale, { minimumFractionDigits: 2, maximumFractionDigits: 2 }).format(amount)} RSD`
}

/** Local time of day from a UTC time, e.g. "14:30". */
export function clock(utc) {
  return new Intl.DateTimeFormat(locale, { hour: '2-digit', minute: '2-digit' }).format(new Date(utc))
}

/** The usual way to write an account number: bank, account and control number. */
export function accountNumber(digits) {
  return `${digits.slice(0, 3)}-${digits.slice(3, 16)}-${digits.slice(16)}`
}
