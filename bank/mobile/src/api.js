import Constants from 'expo-constants'

// In development the address of the Expo server, which passes the calls on to the bank (metro.config.js), so it does not have to
// be changed for every network. Elsewhere EXPO_PUBLIC_BANK_URL, e.g. https://bank.example.
const BANK_URL = process.env.EXPO_PUBLIC_BANK_URL ?? `http://${Constants.expoConfig?.hostUri}`
const TIMEOUT_MS = 15_000

/** An error answer of the bank: status, stable code (e.g. "payment_expired") and the English message. */
export class ApiError extends Error {
  constructor(status, code, message) {
    super(message)
    this.status = status
    this.code = code
  }
}

/** Calls the bank. Returns the JSON answer, or throws ApiError. Without an answer the code is "network". */
async function post(path, body, token) {
  const abort = new AbortController()
  const timer = setTimeout(() => abort.abort(), TIMEOUT_MS)
  try {
    const response = await fetch(`${BANK_URL}/api/v1/mobile${path}`, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json', ...(token && { Authorization: `Bearer ${token}` }) },
      body: JSON.stringify(body),
      signal: abort.signal,
    })
    const data = await response.json().catch(() => null)
    if (response.ok && data) {
      return data
    }
    if (response.status === 401 && token) {
      throw new ApiError(401, 'session_expired', 'The token is no longer valid.')
    }
    // Without a code the answer is not from the bank itself, so it is unknown what happened.
    throw new ApiError(response.status, data?.code ?? 'network', data?.title ?? 'No usable answer.')
  } catch (error) {
    throw error instanceof ApiError ? error : new ApiError(0, 'network', 'The bank is not reachable.')
  } finally {
    clearTimeout(timer)
  }
}

export const login = (username, password) => post('/login', { username, password })

/** Reads a scanned code. Changes nothing in the bank. */
export const scanQrCode = (qrText, token) => post('/qr-payments/scan', { qrText }, token)

/** Pays a scanned code. Safe to repeat after a lost answer: the bank returns the same outcome and charges nothing more. */
export const payQrCode = (qrText, token) => post('/qr-payments/pay', { qrText }, token)
