/** An error answer of the API: status, stable code (e.g. "plate_taken") and the English message. */
export class ApiError extends Error {
  constructor(status, code, message) {
    super(message)
    this.status = status
    this.code = code
  }
}

let onUnauthorized = () => {}

/** Called when the login has expired, so the app can show the login page. */
export function setUnauthorizedHandler(handler) {
  onUnauthorized = handler
}

/**
 * Calls the Parking API. The login cookie is sent by the browser automatically.
 * Returns the JSON answer, or throws ApiError.
 */
export async function api(path, { method = 'GET', body, headers = {} } = {}) {
  let response
  try {
    response = await fetch(`/api${path}`, {
      method,
      headers: body === undefined ? headers : { 'Content-Type': 'application/json', ...headers },
      body: body === undefined ? undefined : JSON.stringify(body),
    })
  } catch {
    throw new ApiError(0, 'network', 'The server is not reachable.')
  }

  if (response.status === 204) {
    return null
  }

  const data = await response.json().catch(() => null)

  if (!response.ok) {
    if (response.status === 401 && !path.startsWith('/auth/')) {
      onUnauthorized()
    }
    throw new ApiError(response.status, data?.code ?? 'unknown', data?.title ?? response.statusText)
  }

  return data
}
