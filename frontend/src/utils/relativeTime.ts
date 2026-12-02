/** Short German relative time ("vor 3 Min."), falling back to a date for older entries. */
export function formatRelativeTime(iso: string, now: number = Date.now()): string {
  const then = new Date(iso).getTime()
  if (Number.isNaN(then)) return ''
  const seconds = Math.max(0, Math.round((now - then) / 1000))
  if (seconds < 45) return 'gerade eben'
  const minutes = Math.round(seconds / 60)
  if (minutes < 60) return `vor ${minutes} Min.`
  const hours = Math.round(minutes / 60)
  if (hours < 24) return `vor ${hours} Std.`
  const days = Math.round(hours / 24)
  if (days < 7) return days === 1 ? 'vor 1 Tag' : `vor ${days} Tagen`
  return new Date(then).toLocaleDateString('de-DE')
}

/** Due date label for acceptance criteria; `overdue` is true when the date lies before today. */
export function formatDueDate(isoDate: string | null, today: Date = new Date()): { label: string; overdue: boolean } | null {
  if (!isoDate) return null
  const parts = isoDate.split('-').map(Number)
  if (parts.length !== 3 || parts.some(Number.isNaN)) return null
  const due = new Date(parts[0], parts[1] - 1, parts[2])
  const startOfToday = new Date(today.getFullYear(), today.getMonth(), today.getDate())
  return { label: due.toLocaleDateString('de-DE'), overdue: due.getTime() < startOfToday.getTime() }
}
