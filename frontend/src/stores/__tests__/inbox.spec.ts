import { beforeEach, describe, expect, it, vi } from 'vitest'
import { createPinia, setActivePinia } from 'pinia'
import type { InboxItemDto, InboxSummaryDto } from '@/types/models'

const sessionMock = new Map<string, string>()
Object.defineProperty(globalThis, 'sessionStorage', {
  value: {
    getItem: (key: string) => sessionMock.get(key) ?? null,
    setItem: (key: string, value: string) => {
      sessionMock.set(key, value)
    },
    removeItem: (key: string) => {
      sessionMock.delete(key)
    },
    clear: () => sessionMock.clear(),
  },
  configurable: true,
})

const mockGetSummary = vi.fn()
const mockGetPage = vi.fn()
const mockMarkRead = vi.fn()
const mockMarkAll = vi.fn()
const mockHubStart = vi.fn()
const mockHubStop = vi.fn()

vi.mock('@/services/api', () => ({
  ApiError: class ApiError extends Error {},
  api: {
    getInboxSummary: (...args: unknown[]) => mockGetSummary(...args),
    getInboxPage: (...args: unknown[]) => mockGetPage(...args),
    markInboxItemRead: (...args: unknown[]) => mockMarkRead(...args),
    markAllInboxRead: (...args: unknown[]) => mockMarkAll(...args),
  },
}))

vi.mock('@/services/inboxHub', () => ({
  inboxHub: {
    start: (...args: unknown[]) => mockHubStart(...args),
    stop: (...args: unknown[]) => mockHubStop(...args),
  },
}))

import { mergeInboxPage, upsertInboxItem, useInboxStore } from '@/stores/inbox'

const SUMMARY: InboxSummaryDto = {
  tenants: [
    { tenantId: 't1', tenantName: 'Alpha', unreadNotifications: 2, openTasks: 1 },
    { tenantId: 't2', tenantName: 'Beta', unreadNotifications: 3, openTasks: 0 },
  ],
}

function item(partial: Partial<InboxItemDto> & { id: string }): InboxItemDto {
  return {
    kind: 'notification',
    type: 'Mention',
    tenantId: 't1',
    projectId: 'p1',
    projectName: 'Workspace',
    targetType: 'Element',
    targetId: 'e1',
    targetLabel: 'Order Service',
    actorUserId: 'u2',
    actorDisplayName: 'Bob',
    excerpt: 'Hallo @Alice',
    dueDate: null,
    count: null,
    createdAt: '2026-11-30T10:00:00Z',
    isRead: false,
    ...partial,
  }
}

async function loadedStore() {
  mockGetSummary.mockResolvedValue(SUMMARY)
  const store = useInboxStore()
  store.setPreferredTenant('t1')
  await store.refreshSummary()
  return store
}

describe('inbox store', () => {
  beforeEach(() => {
    setActivePinia(createPinia())
    sessionMock.clear()
    vi.clearAllMocks()
    vi.useRealTimers()
  })

  it('counts unread notifications plus open tasks of the active tenant only', async () => {
    const store = await loadedStore()
    expect(store.activeTenantId).toBe('t1')
    expect(store.unreadCount).toBe(2)
    expect(store.taskCount).toBe(1)
    expect(store.badgeCount).toBe(3)
    // Unread entries of other tenants only mark the tenant menu (GL-44)
    expect(store.otherTenantsUnread).toBe(3)
    expect(store.unreadForTenant('t2')).toBe(3)
  })

  it('falls back to the only tenant, but never guesses between several', async () => {
    mockGetSummary.mockResolvedValue({ tenants: [SUMMARY.tenants[0]] })
    const single = useInboxStore()
    await single.refreshSummary()
    expect(single.activeTenantId).toBe('t1')

    setActivePinia(createPinia())
    mockGetSummary.mockResolvedValue(SUMMARY)
    const multi = useInboxStore()
    await multi.refreshSummary()
    expect(multi.activeTenantId).toBeNull()
    expect(multi.badgeCount).toBe(0)
  })

  it('applies live notifications idempotently (upsert by id, counted once)', async () => {
    vi.useFakeTimers()
    const store = await loadedStore()
    mockGetPage.mockResolvedValue({ items: [], nextCursor: null })
    await store.loadNotifications(true)

    const created = item({ id: 'n1' })
    store.applyCreated(created)
    store.applyCreated({ ...created })
    store.applyCreated({ ...created, excerpt: 'geändert' })

    expect(store.notifications).toHaveLength(1)
    expect(store.notifications[0].excerpt).toBe('geändert')
    expect(store.unreadCount).toBe(3) // 2 + exactly one new

    // The authoritative REST summary replaces optimistic counters
    mockGetSummary.mockResolvedValue({
      tenants: [{ ...SUMMARY.tenants[0], unreadNotifications: 3 }, SUMMARY.tenants[1]],
    })
    await vi.advanceTimersByTimeAsync(400)
    expect(store.unreadCount).toBe(3)
  })

  it('ignores live tasks (they are computed, not pushed)', async () => {
    const store = await loadedStore()
    store.applyCreated(item({ id: 'task-reviews:p1', kind: 'task', type: 'OverdueReviews' }))
    expect(store.unreadCount).toBe(2)
  })

  it('marks one item read optimistically and calls the API once', async () => {
    const store = await loadedStore()
    mockGetPage.mockResolvedValue({ items: [item({ id: 'n1' }), item({ id: 'n2' })], nextCursor: null })
    mockMarkRead.mockResolvedValue(undefined)
    await store.loadNotifications(true)

    await store.markRead('n1')
    await store.markRead('n1') // already read: no second request, no second decrement

    expect(mockMarkRead).toHaveBeenCalledTimes(1)
    expect(store.notifications.find((n) => n.id === 'n1')?.isRead).toBe(true)
    expect(store.unreadCount).toBe(1)
  })

  it('reverts the optimistic read state when the request fails', async () => {
    const store = await loadedStore()
    mockGetPage.mockResolvedValue({ items: [item({ id: 'n1' })], nextCursor: null })
    mockMarkRead.mockRejectedValue(new Error('offline'))
    await store.loadNotifications(true)

    await store.markRead('n1')

    expect(store.notifications[0].isRead).toBe(false)
    expect(store.unreadCount).toBe(2)
  })

  it('syncs read state from another tab without double counting', async () => {
    const store = await loadedStore()
    mockGetPage.mockResolvedValue({ items: [item({ id: 'n1' }), item({ id: 'n2' })], nextCursor: null })
    await store.loadNotifications(true)

    store.applyRead({ ids: ['n1'], tenantId: null, all: false })
    store.applyRead({ ids: ['n1'], tenantId: null, all: false })
    expect(store.unreadCount).toBe(1)
    expect(store.notifications.filter((n) => n.isRead)).toHaveLength(1)

    store.applyRead({ ids: null, tenantId: 't1', all: true })
    expect(store.unreadCount).toBe(0)
    expect(store.notifications.every((n) => n.isRead)).toBe(true)
    // other tenants stay untouched
    expect(store.unreadForTenant('t2')).toBe(3)
  })

  it('marks everything of the active tenant as read', async () => {
    const store = await loadedStore()
    mockGetPage.mockResolvedValue({ items: [item({ id: 'n1' }), item({ id: 'n2' })], nextCursor: null })
    mockMarkAll.mockResolvedValue(undefined)
    await store.loadNotifications(true)

    await store.markAllRead()

    expect(mockMarkAll).toHaveBeenCalledWith('t1')
    expect(store.unreadCount).toBe(0)
    expect(store.unreadForTenant('t2')).toBe(3)
  })

  it('removes a workspace\'s mentions on downgrade to Viewer and restores them on upgrade (R-01)', async () => {
    vi.useFakeTimers()
    const store = await loadedStore()
    mockGetPage.mockResolvedValue({
      items: [item({ id: 'n1', projectId: 'p1' }), item({ id: 'n2', projectId: 'p2', isRead: true })],
      nextCursor: null,
    })
    await store.loadNotifications(true)
    expect(store.notifications).toHaveLength(2)

    store.applyAccessChange({ projectId: 'p1', role: 'Viewer' })
    expect(store.notifications.map((n) => n.id)).toEqual(['n2'])
    expect(store.unreadCount).toBe(1)

    // Upgrade: the server list contains the mention again
    mockGetPage.mockClear()
    mockGetPage.mockResolvedValue({ items: [item({ id: 'n1', projectId: 'p1' }), item({ id: 'n2', projectId: 'p2', isRead: true })], nextCursor: null })
    store.applyAccessChange({ projectId: 'p1', role: 'Commenter' })
    await vi.advanceTimersByTimeAsync(400)
    expect(mockGetPage).toHaveBeenCalled()
    expect(store.notifications.map((n) => n.id).sort()).toEqual(['n1', 'n2'])
  })

  it('loads further pages with the cursor and keeps entries unique', async () => {
    const store = await loadedStore()
    mockGetPage.mockResolvedValueOnce({ items: [item({ id: 'n1' })], nextCursor: '1' })
    await store.loadNotifications(true)
    expect(store.notificationsCursor).toBe('1')

    mockGetPage.mockResolvedValueOnce({ items: [item({ id: 'n1' }), item({ id: 'n2' })], nextCursor: null })
    await store.loadNotifications(false)

    expect(mockGetPage).toHaveBeenLastCalledWith('t1', 'notifications', '1')
    expect(store.notifications.map((n) => n.id)).toEqual(['n1', 'n2'])
    expect(store.notificationsCursor).toBeNull()
  })

  it('wires the hub handlers on start and resyncs after reconnect', async () => {
    mockGetSummary.mockResolvedValue(SUMMARY)
    const store = useInboxStore()
    store.setPreferredTenant('t1')
    await store.start()

    expect(mockHubStart).toHaveBeenCalledTimes(1)
    const handlers = mockHubStart.mock.calls[0][1]
    handlers.onCreated(item({ id: 'live' }))
    expect(store.unreadCount).toBe(3)

    mockGetSummary.mockClear()
    handlers.onResync()
    expect(mockGetSummary).toHaveBeenCalled()

    await store.stop()
    expect(mockHubStop).toHaveBeenCalled()
    expect(store.tenants).toEqual([])
  })
})

describe('inbox list helpers', () => {
  it('upsert is spread-first: unknown future DTO fields survive a merge', () => {
    const existing = { ...item({ id: 'n1' }), futureField: 'keep' } as InboxItemDto
    const next = upsertInboxItem([existing], item({ id: 'n1', isRead: true }))
    expect(next).toHaveLength(1)
    expect(next[0].isRead).toBe(true)
    expect((next[0] as unknown as Record<string, unknown>).futureField).toBe('keep')
  })

  it('upsert sorts new entries newest first', () => {
    const older = item({ id: 'a', createdAt: '2026-11-30T09:00:00Z' })
    const newer = item({ id: 'b', createdAt: '2026-11-30T11:00:00Z' })
    expect(upsertInboxItem([older], newer).map((i) => i.id)).toEqual(['b', 'a'])
  })

  it('mergeInboxPage appends unseen entries and refreshes known ones', () => {
    const merged = mergeInboxPage([item({ id: 'a' })], [item({ id: 'a', isRead: true }), item({ id: 'b' })])
    expect(merged.map((i) => i.id)).toEqual(['a', 'b'])
    expect(merged[0].isRead).toBe(true)
  })
})
