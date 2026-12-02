import { describe, expect, it } from 'vitest'
import { inboxItemRoute, inboxItemTitle } from '@/utils/inboxLinks'
import { middleTruncate } from '@/utils/middleTruncate'
import { formatDueDate, formatRelativeTime } from '@/utils/relativeTime'
import type { InboxItemDto } from '@/types/models'

function base(partial: Partial<InboxItemDto>): InboxItemDto {
  return {
    id: 'x',
    kind: 'notification',
    type: 'Mention',
    tenantId: 't',
    projectId: 'p1',
    projectName: 'W',
    targetType: 'Element',
    targetId: 'e1',
    targetLabel: 'E',
    actorUserId: 'u',
    actorDisplayName: 'Bob',
    excerpt: null,
    dueDate: null,
    count: null,
    createdAt: '2026-11-30T10:00:00Z',
    isRead: false,
    ...partial,
  }
}

describe('inbox deep links (GL-43)', () => {
  it('opens comment threads with the same query as the digest e-mail', () => {
    expect(inboxItemRoute(base({ type: 'Mention' }))).toEqual({
      name: 'workspace',
      params: { projectId: 'p1' },
      query: { commentTargetType: 'Element', commentTargetId: 'e1' },
    })
    expect((inboxItemRoute(base({ type: 'ThreadReply', targetType: 'View', targetId: 'v1' })) as { query: unknown }).query).toEqual({
      commentTargetType: 'View',
      commentTargetId: 'v1',
    })
  })

  it('opens acceptance criteria in the tab "Übergänge" of the transformation area (REQ-IA-06 TR-43)', () => {
    expect(inboxItemRoute(base({ type: 'AcceptanceCriterion', kind: 'task', targetId: 'event1' }))).toEqual({
      name: 'project-transformation',
      params: { projectId: 'p1', tab: 'transitions' },
      query: { syncPointId: 'event1' },
    })
  })

  it('opens overdue reviews in the filtered ownership list of the quality area', () => {
    expect(inboxItemRoute(base({ type: 'OverdueReviews', kind: 'task' }))).toEqual({
      name: 'project-quality',
      params: { projectId: 'p1', tab: 'ownership' },
      query: { filter: 'overdue-reviews' },
    })
  })

  it('titles entries by type', () => {
    expect(inboxItemTitle(base({ type: 'Mention' }))).toBe('Bob hat dich erwähnt')
    expect(inboxItemTitle(base({ type: 'ThreadReply' }))).toBe('Bob hat geantwortet')
    expect(inboxItemTitle(base({ type: 'OverdueReviews', count: 5 }))).toBe('5 Reviews überfällig')
    expect(inboxItemTitle(base({ type: 'OverdueReviews', count: 1 }))).toBe('1 Review überfällig')
  })
})

describe('shell helpers', () => {
  it('truncates long names in the middle and keeps short ones', () => {
    expect(middleTruncate('Kurz', 36)).toBe('Kurz')
    const result = middleTruncate('Architektur-Workspace für die Energiehandel-Anwendungslandschaft', 20)
    expect(result).toHaveLength(20)
    expect(result).toContain('…')
    expect(result.startsWith('Architektu')).toBe(true)
    expect(result.endsWith('schaft')).toBe(true)
  })

  it('formats relative times in German', () => {
    const now = Date.parse('2026-11-30T12:00:00Z')
    expect(formatRelativeTime('2026-11-30T11:59:50Z', now)).toBe('gerade eben')
    expect(formatRelativeTime('2026-11-30T11:57:00Z', now)).toBe('vor 3 Min.')
    expect(formatRelativeTime('2026-11-30T09:00:00Z', now)).toBe('vor 3 Std.')
    expect(formatRelativeTime('2026-11-28T12:00:00Z', now)).toBe('vor 2 Tagen')
    expect(formatRelativeTime('not a date', now)).toBe('')
  })

  it('flags overdue due dates', () => {
    const today = new Date(2026, 10, 30)
    expect(formatDueDate('2026-11-29', today)?.overdue).toBe(true)
    expect(formatDueDate('2026-11-30', today)?.overdue).toBe(false)
    expect(formatDueDate('2027-03-31', today)?.overdue).toBe(false)
    expect(formatDueDate(null, today)).toBeNull()
  })
})
