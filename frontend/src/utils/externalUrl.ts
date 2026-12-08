export const MAX_EXTERNAL_URL_LENGTH = 2048

export type ExternalUrlNormalizationResult =
  | { ok: true; value: string | null }
  | { ok: false; error: string }

const SCHEME_PREFIX_RE = /^[a-zA-Z][a-zA-Z0-9+.-]*:/

/**
 * Normalizes and validates an optional external link for a model element.
 * Empty strings map to `null`; missing schemes default to `https://`;
 * only `http:` and `https:` URLs with a non-empty host and length <= 2048 are accepted.
 */
export function normalizeExternalUrl(raw: string): ExternalUrlNormalizationResult {
  const trimmed = raw.trim()
  if (!trimmed) {
    return { ok: true, value: null }
  }

  if (/[\r\n\t]/.test(trimmed)) {
    return { ok: false, error: 'Link muss eine gültige http://- oder https://-URL sein.' }
  }

  const candidate = SCHEME_PREFIX_RE.test(trimmed) ? trimmed : `https://${trimmed}`
  if (/^https?:\/\/\//i.test(candidate)) {
    return { ok: false, error: 'Link muss eine gültige http://- oder https://-URL sein.' }
  }
  if (candidate.length > MAX_EXTERNAL_URL_LENGTH) {
    return {
      ok: false,
      error: `Link darf maximal ${MAX_EXTERNAL_URL_LENGTH} Zeichen lang sein.`,
    }
  }

  try {
    const parsed = new URL(candidate)
    if ((parsed.protocol !== 'http:' && parsed.protocol !== 'https:') || !parsed.hostname) {
      return { ok: false, error: 'Link muss eine gültige http://- oder https://-URL sein.' }
    }
  } catch {
    return { ok: false, error: 'Link muss eine gültige http://- oder https://-URL sein.' }
  }

  return { ok: true, value: candidate }
}

/**
 * Defense-in-depth check before binding an external URL to `<a :href>`.
 */
export function isSafeExternalUrl(url: string | null | undefined): boolean {
  if (!url) return false
  const trimmed = url.trim()
  if (!trimmed || trimmed.length > MAX_EXTERNAL_URL_LENGTH || /[\r\n\t]/.test(trimmed) || /^https?:\/\/\//i.test(trimmed)) {
    return false
  }
  try {
    const parsed = new URL(trimmed)
    return (parsed.protocol === 'http:' || parsed.protocol === 'https:') && Boolean(parsed.hostname)
  } catch {
    return false
  }
}

/**
 * Formats an external URL for compact display by removing the leading `http://` or `https://`
 * scheme and a single trailing slash.
 */
export function formatExternalUrlLabel(url: string): string {
  return url
    .trim()
    .replace(/^https?:\/\//i, '')
    .replace(/\/$/, '')
}
