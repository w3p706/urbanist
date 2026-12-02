/**
 * Decodes the `exp` claim of a JWT (in milliseconds since epoch) without external dependencies.
 * Returns `null` if the string is not a structural JWT with a numeric `exp` claim.
 */
export function parseJwtExpMs(token: string): number | null {
  if (!token) return null
  const parts = token.split('.')
  if (parts.length !== 3 || !parts[1]) return null

  try {
    const normalized = parts[1].replace(/-/g, '+').replace(/_/g, '/')
    const padded = normalized + '='.repeat((4 - (normalized.length % 4)) % 4)
    const json = atob(padded)
    const payload = JSON.parse(json) as { exp?: unknown }
    if (typeof payload.exp !== 'number' || !Number.isFinite(payload.exp)) return null
    return payload.exp * 1000
  } catch {
    return null
  }
}

/**
 * Returns `true` when a JWT is already expired or will expire within `bufferMs` (default: 2 minutes).
 * Non-JWT test tokens without an `exp` claim return `false` so unit tests remain unaffected.
 */
export function isJwtExpiringSoon(
  token: string,
  bufferMs = 120_000,
  nowMs = Date.now(),
): boolean {
  if (!token) return true
  const expMs = parseJwtExpMs(token)
  if (expMs === null) return false
  return nowMs + bufferMs >= expMs
}

/**
 * Returns `true` when a structural JWT has definitively passed its `exp` timestamp (plus optional skew).
 */
export function isJwtExpired(token: string, skewMs = 0, nowMs = Date.now()): boolean {
  if (!token) return true
  const expMs = parseJwtExpMs(token)
  if (expMs === null) return false
  return nowMs >= expMs + skewMs
}
