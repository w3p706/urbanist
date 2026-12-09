/**
 * Shared avatar look for people: a stable colour per user id and two-letter initials.
 * Used by the presence chips, comment threads and the @mention suggestions.
 */

/** Calm, distinct hues; deliberately no violet/indigo (see design tokens in main.css). */
export const AVATAR_COLORS = ['#0284c7', '#0f766e', '#d97706', '#db2777', '#4d7c0f', '#475569'] as const

/** Stable colour for a user id: the same person gets the same colour everywhere. */
export function avatarColorFor(userId: string): string {
  let hash = 0
  for (let i = 0; i < userId.length; i++) {
    hash = (hash * 31 + userId.charCodeAt(i)) % 997
  }
  return AVATAR_COLORS[Math.abs(hash) % AVATAR_COLORS.length]
}

/** First letters of first and last word, or the first two letters of a single name. */
export function avatarInitials(name: string): string {
  const parts = name.trim().split(/\s+/)
  if (parts.length >= 2) return (parts[0][0] + parts[1][0]).toUpperCase()
  return name.trim().slice(0, 2).toUpperCase() || '?'
}
