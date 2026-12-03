/**
 * Extracts a sensitive token from `window.location.hash` (`#token=...`), falling back
 * to legacy query parameters (`?token=...`) or legacy `/export/view/:token` path segments,
 * and immediately scrubs the token from the browser's URL and history state.
 */
export function parseTokenFromHash(hash: string): string {
  if (!hash) return ''
  const raw = hash.startsWith('#') ? hash.slice(1) : hash
  if (!raw) return ''
  if (raw.includes('=')) {
    const params = new URLSearchParams(raw)
    return (params.get('token') ?? '').trim()
  }
  return ''
}

export function consumeLocationToken(options?: { legacyPathToken?: string }): string {
  if (typeof window === 'undefined') {
    return options?.legacyPathToken?.trim() ?? ''
  }

  const url = new URL(window.location.href)
  const hashToken = parseTokenFromHash(url.hash)
  const queryToken = (url.searchParams.get('token') ?? '').trim()
  const legacyPathToken = (options?.legacyPathToken ?? '').trim()

  const resolvedToken = hashToken || queryToken || legacyPathToken
  if (!resolvedToken) {
    return ''
  }

  let changed = false

  if (url.hash) {
    const rawHash = url.hash.startsWith('#') ? url.hash.slice(1) : url.hash
    if (rawHash.includes('=')) {
      const hashParams = new URLSearchParams(rawHash)
      if (hashParams.has('token')) {
        hashParams.delete('token')
        const remainingHash = hashParams.toString()
        url.hash = remainingHash ? `#${remainingHash}` : ''
        changed = true
      }
    }
  }

  if (url.searchParams.has('token')) {
    url.searchParams.delete('token')
    changed = true
  }

  if (legacyPathToken && url.pathname.startsWith('/export/view/')) {
    url.pathname = '/export/view'
    changed = true
  }

  if (changed) {
    const cleanUrl = `${url.pathname}${url.search}${url.hash}`
    window.history.replaceState(window.history.state, '', cleanUrl)
  }

  return resolvedToken
}
