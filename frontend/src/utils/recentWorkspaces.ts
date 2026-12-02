/**
 * "Zuletzt geöffnet" list of the workspace menu (GL-12/GL-13).
 *
 * Stored in `localStorage` under a key made of user id and tenant id: survives tabs and sessions without mixing up
 * several accounts or tenants in the same browser.
 */
export interface RecentWorkspace {
  id: string
  name: string
  openedAt: number
}

const KEY_PREFIX = 'ea_recent_workspaces'
/** More than the 8 shown entries, so removing the current one or stale ones still leaves 8. */
const MAX_STORED = 12
export const MAX_RECENT_SHOWN = 8

export function recentWorkspacesKey(userId: string, tenantId: string): string {
  return `${KEY_PREFIX}:${userId}:${tenantId}`
}

function isRecent(value: unknown): value is RecentWorkspace {
  if (!value || typeof value !== 'object') return false
  const v = value as Record<string, unknown>
  return typeof v.id === 'string' && typeof v.name === 'string' && typeof v.openedAt === 'number'
}

export function loadRecentWorkspaces(userId: string, tenantId: string): RecentWorkspace[] {
  if (!userId || !tenantId) return []
  try {
    const raw = localStorage.getItem(recentWorkspacesKey(userId, tenantId))
    if (!raw) return []
    const parsed: unknown = JSON.parse(raw)
    if (!Array.isArray(parsed)) return []
    return parsed.filter(isRecent).sort((a, b) => b.openedAt - a.openedAt)
  } catch {
    return []
  }
}

function save(userId: string, tenantId: string, items: RecentWorkspace[]) {
  try {
    localStorage.setItem(recentWorkspacesKey(userId, tenantId), JSON.stringify(items.slice(0, MAX_STORED)))
  } catch {
    // Storage full or unavailable: the list is a convenience only.
  }
}

/** Moves (or adds) the workspace to the top and refreshes its name. */
export function recordWorkspaceOpened(
  userId: string,
  tenantId: string,
  workspace: { id: string; name: string },
  now: number = Date.now(),
): RecentWorkspace[] {
  if (!userId || !tenantId || !workspace.id) return []
  const rest = loadRecentWorkspaces(userId, tenantId).filter((w) => w.id !== workspace.id)
  const next = [{ id: workspace.id, name: workspace.name, openedAt: now }, ...rest].slice(0, MAX_STORED)
  save(userId, tenantId, next)
  return next
}

export function removeRecentWorkspaces(userId: string, tenantId: string, ids: Iterable<string>): RecentWorkspace[] {
  const drop = new Set(ids)
  const next = loadRecentWorkspaces(userId, tenantId).filter((w) => !drop.has(w.id))
  save(userId, tenantId, next)
  return next
}

/** Menu entries: newest first, without the currently open workspace, at most 8. */
export function recentForMenu(
  userId: string,
  tenantId: string,
  currentWorkspaceId: string | null,
): RecentWorkspace[] {
  return loadRecentWorkspaces(userId, tenantId)
    .filter((w) => w.id !== currentWorkspaceId)
    .slice(0, MAX_RECENT_SHOWN)
}
