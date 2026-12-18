/**
 * A new random key for one payment attempt. crypto.randomUUID() exists only on secure pages
 * (HTTPS or localhost), so there is a fallback for other addresses.
 */
export function newIdempotencyKey() {
  if (crypto.randomUUID) {
    return crypto.randomUUID()
  }
  const bytes = crypto.getRandomValues(new Uint8Array(16))
  return Array.from(bytes, (b) => b.toString(16).padStart(2, '0')).join('')
}
