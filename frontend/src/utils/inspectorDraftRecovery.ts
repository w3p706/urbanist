import { isMacPlatform } from '@/utils/workspaceAreas'

/**
 * Unsaved inspector input whose automatic save on leaving failed (validation or server error). The inspector selects
 * the entity again and restores the input from here, so it is never silently lost – even when the form component was
 * unmounted in between (e.g. element → relationship).
 */
const failedDrafts = new Map<string, unknown>()

export function stashFailedDraft(key: string, draft: unknown): void {
  failedDrafts.set(key, draft)
}

/** Returns and forgets the stashed draft for `key`, if any. */
export function takeFailedDraft<T>(key: string): T | null {
  if (!failedDrafts.has(key)) return null
  const draft = failedDrafts.get(key) as T
  failedDrafts.delete(key)
  return draft
}

/** True for ⌘S (macOS) / Ctrl+S, without other modifiers. */
export function isSaveShortcut(event: KeyboardEvent): boolean {
  return (
    (event.metaKey || event.ctrlKey) &&
    !event.altKey &&
    !event.shiftKey &&
    event.key.toLowerCase() === 's'
  )
}

/** Label of the save shortcut for hints: ⌘S on macOS, Strg+S elsewhere. */
export function saveShortcutLabel(mac = isMacPlatform()): string {
  return mac ? '⌘S' : 'Strg+S'
}
