import { defineStore } from 'pinia'
import { computed, ref } from 'vue'
import { api } from '@/services/api'
import { inboxHub } from '@/services/inboxHub'
import { useAuthStore } from '@/stores/auth'
import type {
  InboxItemDto,
  InboxItemsReadEventDto,
  InboxTenantSummaryDto,
  ProjectAccessChangedEventDto,
} from '@/types/models'

const ACTIVE_TENANT_KEY = 'ea_active_tenant_id'
const SUMMARY_REFRESH_DELAY_MS = 300

function readStoredTenantId(): string | null {
  try {
    return sessionStorage.getItem(ACTIVE_TENANT_KEY)
  } catch {
    return null
  }
}

/** Upsert by id, spread-first so new DTO fields are never dropped; new items go to the front (newest first). */
export function upsertInboxItem(list: InboxItemDto[], incoming: InboxItemDto): InboxItemDto[] {
  const index = list.findIndex((i) => i.id === incoming.id)
  if (index >= 0) {
    const next = list.slice()
    next[index] = { ...list[index], ...incoming }
    return next
  }
  return [incoming, ...list].sort((a, b) => b.createdAt.localeCompare(a.createdAt))
}

/** Appends a page to the list without duplicating entries that were already delivered live. */
export function mergeInboxPage(list: InboxItemDto[], page: InboxItemDto[]): InboxItemDto[] {
  const next = list.slice()
  for (const item of page) {
    const index = next.findIndex((i) => i.id === item.id)
    if (index >= 0) next[index] = { ...next[index], ...item }
    else next.push(item)
  }
  return next
}

/**
 * Inbox of the global bar. Notifications are persisted events (mention / reply, can be marked as read);
 * tasks are states computed by the server (open acceptance criteria, overdue reviews).
 * All SignalR handlers are idempotent (upsert by id, a read item is never counted twice).
 */
export const useInboxStore = defineStore('inbox', () => {
  const tenants = ref<InboxTenantSummaryDto[]>([])
  const preferredTenantId = ref<string | null>(readStoredTenantId())

  const notifications = ref<InboxItemDto[]>([])
  const notificationsCursor = ref<string | null>(null)
  const notificationsLoaded = ref(false)
  const loadingNotifications = ref(false)

  const tasks = ref<InboxItemDto[]>([])
  const tasksCursor = ref<string | null>(null)
  const tasksLoaded = ref(false)
  const loadingTasks = ref(false)

  const error = ref<string | null>(null)
  const started = ref(false)

  let notificationsSeq = 0
  let tasksSeq = 0
  let summarySeq = 0
  let summaryTimer: ReturnType<typeof setTimeout> | null = null
  /** Live-created ids already added to the counter (a later REST summary replaces the counters anyway). */
  const countedCreatedIds = new Set<string>()

  const activeTenantId = computed<string | null>(() => {
    const list = tenants.value
    if (preferredTenantId.value && list.some((t) => t.tenantId === preferredTenantId.value)) {
      return preferredTenantId.value
    }
    return list.length === 1 ? list[0].tenantId : null
  })

  const activeSummary = computed(() => tenants.value.find((t) => t.tenantId === activeTenantId.value) ?? null)
  const unreadCount = computed(() => activeSummary.value?.unreadNotifications ?? 0)
  const taskCount = computed(() => activeSummary.value?.openTasks ?? 0)
  /** Bell counter: unread notifications + open tasks of the active tenant. */
  const badgeCount = computed(() => unreadCount.value + taskCount.value)
  const otherTenantsUnread = computed(() =>
    tenants.value
      .filter((t) => t.tenantId !== activeTenantId.value)
      .reduce((sum, t) => sum + t.unreadNotifications, 0),
  )

  function unreadForTenant(tenantId: string): number {
    return tenants.value.find((t) => t.tenantId === tenantId)?.unreadNotifications ?? 0
  }

  function setPreferredTenant(tenantId: string | null) {
    preferredTenantId.value = tenantId
  }

  function patchTenant(tenantId: string, patch: (t: InboxTenantSummaryDto) => InboxTenantSummaryDto) {
    tenants.value = tenants.value.map((t) => (t.tenantId === tenantId ? patch(t) : t))
  }

  function adjustUnread(tenantId: string, delta: number) {
    patchTenant(tenantId, (t) => ({ ...t, unreadNotifications: Math.max(0, t.unreadNotifications + delta) }))
  }

  // ------------------------------------------------------------------ loading

  async function refreshSummary(): Promise<void> {
    const seq = ++summarySeq
    try {
      const summary = await api.getInboxSummary()
      if (seq !== summarySeq) return
      tenants.value = summary.tenants
      countedCreatedIds.clear()
      error.value = null
    } catch (err) {
      if (seq !== summarySeq) return
      error.value = err instanceof Error ? err.message : 'Eingang konnte nicht geladen werden.'
    }
  }

  function scheduleSummaryRefresh() {
    if (summaryTimer) clearTimeout(summaryTimer)
    summaryTimer = setTimeout(() => {
      summaryTimer = null
      void refreshSummary()
    }, SUMMARY_REFRESH_DELAY_MS)
  }

  async function loadNotifications(reset = true): Promise<void> {
    const tenantId = activeTenantId.value
    if (!tenantId) {
      notifications.value = []
      notificationsCursor.value = null
      notificationsLoaded.value = true
      return
    }
    const seq = ++notificationsSeq
    loadingNotifications.value = true
    try {
      const page = await api.getInboxPage(tenantId, 'notifications', reset ? null : notificationsCursor.value)
      if (seq !== notificationsSeq) return
      notifications.value = reset ? page.items : mergeInboxPage(notifications.value, page.items)
      notificationsCursor.value = page.nextCursor
      notificationsLoaded.value = true
      error.value = null
    } catch (err) {
      if (seq !== notificationsSeq) return
      error.value = err instanceof Error ? err.message : 'Mitteilungen konnten nicht geladen werden.'
    } finally {
      if (seq === notificationsSeq) loadingNotifications.value = false
    }
  }

  async function loadTasks(reset = true): Promise<void> {
    const tenantId = activeTenantId.value
    if (!tenantId) {
      tasks.value = []
      tasksCursor.value = null
      tasksLoaded.value = true
      return
    }
    const seq = ++tasksSeq
    loadingTasks.value = true
    try {
      const page = await api.getInboxPage(tenantId, 'tasks', reset ? null : tasksCursor.value)
      if (seq !== tasksSeq) return
      tasks.value = reset ? page.items : mergeInboxPage(tasks.value, page.items)
      tasksCursor.value = page.nextCursor
      tasksLoaded.value = true
      error.value = null
    } catch (err) {
      if (seq !== tasksSeq) return
      error.value = err instanceof Error ? err.message : 'Aufgaben konnten nicht geladen werden.'
    } finally {
      if (seq === tasksSeq) loadingTasks.value = false
    }
  }

  /** Opening the inbox: tasks are always recomputed (GL-46), notifications are reloaded as well. */
  async function openInbox(): Promise<void> {
    await Promise.all([refreshSummary(), loadNotifications(true), loadTasks(true)])
  }

  // ------------------------------------------------------------------ read state

  async function markRead(id: string): Promise<void> {
    const item = notifications.value.find((n) => n.id === id)
    if (!item || item.isRead) return
    notifications.value = upsertInboxItem(notifications.value, { ...item, isRead: true })
    adjustUnread(item.tenantId, -1)
    try {
      await api.markInboxItemRead(id)
    } catch {
      notifications.value = upsertInboxItem(notifications.value, { ...item, isRead: false })
      adjustUnread(item.tenantId, 1)
      void refreshSummary()
    }
  }

  async function markAllRead(): Promise<void> {
    const tenantId = activeTenantId.value
    if (!tenantId) return
    const before = notifications.value
    notifications.value = before.map((n) => (n.tenantId === tenantId ? { ...n, isRead: true } : n))
    patchTenant(tenantId, (t) => ({ ...t, unreadNotifications: 0 }))
    try {
      await api.markAllInboxRead(tenantId)
    } catch {
      notifications.value = before
      void refreshSummary()
    }
  }

  // ------------------------------------------------------------------ live events

  function applyCreated(item: InboxItemDto) {
    if (item.kind !== 'notification') return
    const known = notifications.value.some((n) => n.id === item.id) || countedCreatedIds.has(item.id)
    if (!known && !item.isRead) {
      adjustUnread(item.tenantId, 1)
      countedCreatedIds.add(item.id)
    }
    if (notificationsLoaded.value && item.tenantId === activeTenantId.value) {
      notifications.value = upsertInboxItem(notifications.value, item)
    }
    scheduleSummaryRefresh()
  }

  /** Read state changed in another tab/device of the same person. */
  function applyRead(evt: InboxItemsReadEventDto) {
    let unknown = false
    if (evt.all) {
      if (evt.tenantId) {
        const tenantId = evt.tenantId
        notifications.value = notifications.value.map((n) => (n.tenantId === tenantId ? { ...n, isRead: true } : n))
        patchTenant(tenantId, (t) => ({ ...t, unreadNotifications: 0 }))
      }
    } else {
      for (const id of evt.ids ?? []) {
        const item = notifications.value.find((n) => n.id === id)
        if (!item) {
          unknown = true
          continue
        }
        if (item.isRead) continue
        notifications.value = upsertInboxItem(notifications.value, { ...item, isRead: true })
        adjustUnread(item.tenantId, -1)
      }
    }
    if (unknown) scheduleSummaryRefresh()
  }

  /** Server says access/comments changed (role, membership, deleted comments): reload what is shown. */
  function invalidate() {
    scheduleSummaryRefresh()
    if (notificationsLoaded.value) void loadNotifications(true)
    if (tasksLoaded.value) void loadTasks(true)
  }

  /** Acceptance criteria changed: only the computed tasks are affected. */
  function invalidateTasks() {
    scheduleSummaryRefresh()
    if (tasksLoaded.value) void loadTasks(true)
  }

  /** Mentions of a workspace vanish at once when the person is downgraded to Viewer (R-01). */
  function dropProject(projectId: string) {
    const removed = notifications.value.filter((n) => n.projectId === projectId)
    if (removed.length > 0) {
      notifications.value = notifications.value.filter((n) => n.projectId !== projectId)
      for (const n of removed) {
        if (!n.isRead) adjustUnread(n.tenantId, -1)
      }
    }
    scheduleSummaryRefresh()
  }

  /** `ProjectAccessChanged`: downgrade to Viewer hides the workspace's mentions, any other change restores them. */
  function applyAccessChange(evt: ProjectAccessChangedEventDto) {
    if (evt.role === 'Viewer') dropProject(evt.projectId)
    else invalidate()
  }

  // ------------------------------------------------------------------ lifecycle

  async function start(): Promise<void> {
    if (started.value) return
    started.value = true
    const auth = useAuthStore()
    await refreshSummary()
    await inboxHub.start(() => auth.getValidAccessToken(), {
      onCreated: applyCreated,
      onRead: applyRead,
      onInvalidated: invalidate,
      onResync: () => {
        void refreshSummary()
        invalidate()
      },
    })
  }

  async function ensureConnected(): Promise<void> {
    if (!started.value) return
    if (typeof inboxHub.ensureConnected === 'function') {
      await inboxHub.ensureConnected()
    }
  }

  async function stop(): Promise<void> {
    started.value = false
    if (summaryTimer) clearTimeout(summaryTimer)
    summaryTimer = null
    summarySeq++
    notificationsSeq++
    tasksSeq++
    await inboxHub.stop()
    tenants.value = []
    notifications.value = []
    notificationsCursor.value = null
    notificationsLoaded.value = false
    tasks.value = []
    tasksCursor.value = null
    tasksLoaded.value = false
    countedCreatedIds.clear()
    error.value = null
  }

  return {
    tenants,
    activeTenantId,
    activeSummary,
    notifications,
    notificationsCursor,
    notificationsLoaded,
    loadingNotifications,
    tasks,
    tasksCursor,
    tasksLoaded,
    loadingTasks,
    error,
    started,
    unreadCount,
    taskCount,
    badgeCount,
    otherTenantsUnread,
    unreadForTenant,
    setPreferredTenant,
    refreshSummary,
    loadNotifications,
    loadTasks,
    openInbox,
    markRead,
    markAllRead,
    applyCreated,
    applyRead,
    invalidate,
    invalidateTasks,
    dropProject,
    applyAccessChange,
    start,
    ensureConnected,
    stop,
  }
})
