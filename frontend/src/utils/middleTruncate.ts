/** Shortens long names in the middle ("Kundenverwa…ndlung") so both the start and the end stay recognisable. */
export function middleTruncate(text: string, maxLength = 36): string {
  if (maxLength < 5 || text.length <= maxLength) return text
  const keep = maxLength - 1
  const head = Math.ceil(keep / 2)
  const tail = Math.floor(keep / 2)
  return `${text.slice(0, head)}…${text.slice(text.length - tail)}`
}
