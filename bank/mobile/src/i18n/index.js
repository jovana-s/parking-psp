import sr from './sr'

// To switch the app to English: add en.js with the same keys and change these two lines.
const messages = sr
export const locale = 'sr-Latn-RS'

/** Text for a key such as 'login.title'. {name} placeholders are filled from params. */
export function t(key, params = {}) {
  const text = key.split('.').reduce((node, part) => node?.[part], messages)
  if (typeof text !== 'string') {
    return key
  }
  return text.replace(/\{(\w+)\}/g, (_, name) => String(params[name] ?? ''))
}

/** Message for an error thrown by the API client. */
export function errorText(error) {
  return messages.errors[error?.code] ?? messages.errors.unknown
}
