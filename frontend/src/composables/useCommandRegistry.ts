import { getCurrentScope, onScopeDispose, shallowReactive } from 'vue'

/**
 * Registry of the actions the quick search offers after `>`. Every component registers the actions whose logic lives
 * there (the canvas its export and layout, the workspace view its dialogs and areas) and takes them back when it
 * goes away, so an action is only listed while the place that can run it exists.
 */

export type CommandGroup = 'View' | 'Erstellen' | 'Auswahl' | 'Workspace' | 'Navigation'

export const COMMAND_GROUP_ORDER: readonly CommandGroup[] = [
  'View',
  'Erstellen',
  'Auswahl',
  'Workspace',
  'Navigation',
]

export interface CommandAction {
  id: string
  label: string
  /** Extra words the filter also matches (`pdf`, `export`, `drucken` all find «Als PDF exportieren»). */
  keywords: readonly string[]
  group: CommandGroup
  /** Shown on the right of the row, if the action has a keyboard shortcut. */
  shortcut?: string
  /** Evaluated when the list is built, so it follows the state of the workspace. Unavailable actions are hidden. */
  available: () => boolean
  /**
   * Runs the action after the search has closed. A returned text is shown as a toast; actions that report their
   * own result return nothing.
   */
  run: () => void | string | Promise<void | string>
}

/** A provider is read inside a computed, so reactive state used by it keeps the list up to date. */
export type CommandProvider = () => readonly CommandAction[]

const providers = shallowReactive(new Set<CommandProvider>())

export function registerCommands(provider: CommandProvider): () => void {
  providers.add(provider)
  return () => {
    providers.delete(provider)
  }
}

/** Registers for the lifetime of the calling component (or effect scope). */
export function useRegisterCommands(provider: CommandProvider): () => void {
  const unregister = registerCommands(provider)
  if (getCurrentScope()) onScopeDispose(unregister)
  return unregister
}

/** All registered actions that are available right now (later registrations win on the same id). */
export function listAvailableCommands(): CommandAction[] {
  const byId = new Map<string, CommandAction>()
  for (const provider of providers) {
    for (const action of provider()) {
      if (action.available()) byId.set(action.id, action)
    }
  }
  return [...byId.values()]
}

export function useCommandRegistry() {
  return { register: registerCommands, list: listAvailableCommands }
}

// --- Filter and order ------------------------------------------------------------------------------------------

function score(action: CommandAction, tokens: readonly string[]): number {
  const label = action.label.toLowerCase()
  const keywords = action.keywords.map((k) => k.toLowerCase())
  const group = action.group.toLowerCase()
  let total = 0
  for (const token of tokens) {
    if (label.startsWith(token)) total += 100
    else if (label.split(/\s+/).some((word) => word.startsWith(token))) total += 80
    else if (label.includes(token)) total += 60
    else if (keywords.some((k) => k.startsWith(token))) total += 50
    else if (keywords.some((k) => k.includes(token))) total += 35
    else if (group.includes(token)) total += 15
    else return 0
  }
  return total
}

/**
 * Filters over label, keywords and group. Without text the actions keep the order of the groups. The ids in `recent`
 * (newest first) come first and are flagged, but only while no text is typed.
 */
export function filterCommands(
  actions: readonly CommandAction[],
  text: string,
  recent: readonly string[] = [],
): { action: CommandAction; recent: boolean }[] {
  const tokens = text.toLowerCase().split(/\s+/).filter(Boolean)
  if (tokens.length > 0) {
    return actions
      .map((action) => ({ action, value: score(action, tokens) }))
      .filter((entry) => entry.value > 0)
      .sort((a, b) => b.value - a.value || a.action.label.localeCompare(b.action.label, 'de'))
      .map((entry) => ({ action: entry.action, recent: false }))
  }

  const byId = new Map(actions.map((a) => [a.id, a]))
  const recentActions = recent.map((id) => byId.get(id)).filter((a): a is CommandAction => Boolean(a))
  const recentIds = new Set(recentActions.map((a) => a.id))
  const rest = actions
    .filter((a) => !recentIds.has(a.id))
    .map((action, index) => ({ action, index }))
    .sort(
      (a, b) =>
        COMMAND_GROUP_ORDER.indexOf(a.action.group) - COMMAND_GROUP_ORDER.indexOf(b.action.group) ||
        a.index - b.index,
    )
    .map((entry) => entry.action)
  return [
    ...recentActions.map((action) => ({ action, recent: true })),
    ...rest.map((action) => ({ action, recent: false })),
  ]
}

// --- Recently used (per browser) ------------------------------------------------------------------------------

export const RECENT_COMMANDS_KEY = 'ea_recent_commands'
export const RECENT_COMMANDS_LIMIT = 5

export function loadRecentCommandIds(storage: Pick<Storage, 'getItem'> | undefined = safeStorage()): string[] {
  try {
    const parsed: unknown = JSON.parse(storage?.getItem(RECENT_COMMANDS_KEY) ?? '[]')
    if (!Array.isArray(parsed)) return []
    return parsed.filter((id): id is string => typeof id === 'string').slice(0, RECENT_COMMANDS_LIMIT)
  } catch {
    return []
  }
}

export function rememberCommandId(
  id: string,
  storage: Pick<Storage, 'getItem' | 'setItem'> | undefined = safeStorage(),
): string[] {
  const next = [id, ...loadRecentCommandIds(storage).filter((existing) => existing !== id)].slice(
    0,
    RECENT_COMMANDS_LIMIT,
  )
  try {
    storage?.setItem(RECENT_COMMANDS_KEY, JSON.stringify(next))
  } catch {
    // Storage full or blocked: the list is a convenience only
  }
  return next
}

function safeStorage(): Storage | undefined {
  try {
    return globalThis.localStorage
  } catch {
    return undefined
  }
}
