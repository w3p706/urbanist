import type { RouteLocationRaw } from 'vue-router'

/**
 * Areas of the workspace studio (REQ-IA-03). One fixed rail on the left lists the visible areas; every area has its own
 * route. The resolution of the active area, the visibility per role and the keyboard shortcuts live here as pure
 * functions so they can be tested without a DOM.
 */
export type WorkspaceArea = 'model' | 'portfolio' | 'transformation' | 'quality' | 'comments' | 'settings'

/** Permission an area needs (`meta.requires`). `read` = every member of the workspace. */
export type AreaRequirement = 'read' | 'comment' | 'manage'

export type QualityTab = 'ownership' | 'consistency' | 'reviews'
export type SettingsTab = 'general' | 'access' | 'portfolio' | 'data'

export const QUALITY_TABS: readonly QualityTab[] = ['ownership', 'consistency', 'reviews']
export const SETTINGS_TABS: readonly SettingsTab[] = ['general', 'access', 'portfolio', 'data']

export interface WorkspaceAreaDefinition {
  key: WorkspaceArea
  label: string
  routeName: string
  requires: AreaRequirement
  /** Order number: `⌥1` … `⌥6`. */
  shortcutNumber: number
  /** Placed apart at the bottom of the rail. */
  bottom?: boolean
  /** Hidden until its feature flag is set (BN-05). */
  featureFlag?: string
}

export const WORKSPACE_AREAS: readonly WorkspaceAreaDefinition[] = [
  { key: 'model', label: 'Modell', routeName: 'workspace', requires: 'read', shortcutNumber: 1 },
  { key: 'portfolio', label: 'Portfolio', routeName: 'project-portfolio', requires: 'read', shortcutNumber: 2 },
  {
    key: 'transformation',
    label: 'Transformation',
    routeName: 'project-transformation',
    requires: 'read',
    shortcutNumber: 3,
  },
  { key: 'quality', label: 'Qualität', routeName: 'project-quality', requires: 'read', shortcutNumber: 4 },
  { key: 'comments', label: 'Kommentare', routeName: 'project-comments', requires: 'comment', shortcutNumber: 5 },
  {
    key: 'settings',
    label: 'Einstellungen',
    routeName: 'project-settings',
    requires: 'manage',
    shortcutNumber: 6,
    bottom: true,
  },
]

export const AREA_NO_PERMISSION_MESSAGE = 'Für diesen Bereich fehlen dir die Rechte.'

const FEATURE_FLAG_STORAGE_PREFIX = 'ea_flag:'

/** Feature flags live in `localStorage` (`ea_flag:<name> = 1`) until a real flag service exists; no area uses one at the moment. */
export function isFeatureEnabled(flag: string): boolean {
  try {
    return globalThis.localStorage?.getItem(FEATURE_FLAG_STORAGE_PREFIX + flag) === '1'
  } catch {
    return false
  }
}

export interface AreaPermissions {
  canComment: boolean
  canManageProject: boolean
}

export function areaDefinition(area: WorkspaceArea): WorkspaceAreaDefinition {
  return WORKSPACE_AREAS.find((a) => a.key === area) ?? WORKSPACE_AREAS[0]
}

export function areaLabel(area: WorkspaceArea): string {
  return areaDefinition(area).label
}

/** Whether the person may use the area (ignores feature flags: a direct link to a flagged area still has to be allowed). */
export function canAccessArea(area: WorkspaceArea, permissions: AreaPermissions): boolean {
  const { requires } = areaDefinition(area)
  if (requires === 'comment') return permissions.canComment
  if (requires === 'manage') return permissions.canManageProject
  return true
}

/** Areas shown in the rail (R-01): only what the person may use, without gaps. */
export function visibleAreas(
  permissions: AreaPermissions,
  isFlagEnabled: (flag: string) => boolean = isFeatureEnabled,
): WorkspaceAreaDefinition[] {
  return WORKSPACE_AREAS.filter(
    (a) => canAccessArea(a.key, permissions) && (!a.featureFlag || isFlagEnabled(a.featureFlag)),
  )
}

/** Resolves the active area from `route.meta.area`; everything unknown (e.g. `/v/:shortCode`) is the model. */
export function resolveArea(meta: { area?: unknown } | null | undefined): WorkspaceArea {
  const area = meta?.area
  return WORKSPACE_AREAS.some((a) => a.key === area) ? (area as WorkspaceArea) : 'model'
}

export function resolveQualityTab(value: unknown): QualityTab {
  return QUALITY_TABS.includes(value as QualityTab) ? (value as QualityTab) : 'ownership'
}

export function resolveSettingsTab(value: unknown): SettingsTab {
  return SETTINGS_TABS.includes(value as SettingsTab) ? (value as SettingsTab) : 'general'
}

/** Route of an area. `shortCode` (the last active view) is only used for the model (BN-12). */
export function areaRoute(
  area: WorkspaceArea,
  projectId: string,
  options: { shortCode?: string | null; tab?: string | null; query?: Record<string, string> } = {},
): RouteLocationRaw {
  const query = options.query && Object.keys(options.query).length > 0 ? options.query : undefined
  switch (area) {
    case 'model':
      return options.shortCode
        ? { name: 'view-share', params: { shortCode: options.shortCode }, query }
        : { name: 'workspace', params: { projectId }, query }
    case 'portfolio':
      // `tab` carries the last visited sub page (REQ-IA-08 PF-01, BN-13); the base route leads to the overview.
      return options.tab === 'applications' || options.tab === 'technologies' || options.tab === 'capabilities' || options.tab === 'data'
        ? { name: `project-portfolio-${options.tab}`, params: { projectId }, query }
        : { name: 'project-portfolio', params: { projectId }, query }
    case 'transformation':
      // `tab` carries the last visited tab (REQ-IA-06 TR-02, BN-13); the base route opens the roadmap.
      return { name: 'project-transformation', params: { projectId, tab: options.tab || 'roadmap' }, query }
    case 'quality':
      return { name: 'project-quality', params: { projectId, tab: options.tab || QUALITY_TABS[0] }, query }
    case 'comments':
      return { name: 'project-comments', params: { projectId }, query }
    case 'settings':
      return { name: 'project-settings', params: { projectId, tab: options.tab || SETTINGS_TABS[0] }, query }
  }
}

/** Number of the area for `⌥n` from `KeyboardEvent.code` (`Digit1` / `Numpad1`), `null` for other keys. */
export function shortcutNumberFromCode(code: string): number | null {
  const match = /^(?:Digit|Numpad)([1-9])$/.exec(code)
  return match ? Number(match[1]) : null
}

/** True while typing: a shortcut must not swallow characters of an input, a textarea, a select or a `contenteditable`. */
export function isEditableTarget(target: EventTarget | null): boolean {
  const el = target as { tagName?: string; isContentEditable?: boolean; getAttribute?: (name: string) => string | null } | null
  if (!el || typeof el.tagName !== 'string') return false
  const tag = el.tagName.toUpperCase()
  if (tag === 'INPUT' || tag === 'TEXTAREA' || tag === 'SELECT') return true
  if (el.isContentEditable) return true
  const attr = el.getAttribute?.('contenteditable')
  return attr !== null && attr !== undefined && attr !== 'false'
}

export interface ShortcutEventLike {
  altKey: boolean
  ctrlKey: boolean
  metaKey: boolean
  shiftKey: boolean
  code: string
  target: EventTarget | null
}

/**
 * Area addressed by a keyboard event (BN-06): `⌥1` … `⌥6` by `KeyboardEvent.code`, not while typing, and only for
 * visible areas.
 */
export function areaForShortcut(
  event: ShortcutEventLike,
  visible: readonly WorkspaceAreaDefinition[],
): WorkspaceArea | null {
  if (!event.altKey || event.ctrlKey || event.metaKey || event.shiftKey) return null
  if (isEditableTarget(event.target)) return null
  const number = shortcutNumberFromCode(event.code)
  if (number === null) return null
  return visible.find((a) => a.shortcutNumber === number)?.key ?? null
}

/** `⌥n` on macOS, `Alt+n` elsewhere (tooltip text, BN-03). */
export function shortcutLabel(number: number, isMac: boolean): string {
  return isMac ? `⌥${number}` : `Alt+${number}`
}

export function isMacPlatform(): boolean {
  if (typeof navigator === 'undefined') return false
  return /Mac|iPhone|iPad/i.test(navigator.platform || navigator.userAgent || '')
}

export type QuickSearchHitType = 'Element' | 'View' | 'Package'

/**
 * What the quick search does with a hit (BN-32). Outside the model an element is only selected, so that the context
 * panel shows it and the person stays in the area. Views and packages (and "show in view") belong to the model: the
 * studio switches there.
 */
export function quickSearchAction(
  hit: QuickSearchHitType,
  area: WorkspaceArea,
  options: { showInView?: boolean } = {},
): { switchToModel: boolean; revealInTree: boolean } {
  const inModel = area === 'model'
  if (hit === 'Element') {
    const needsModel = !inModel && Boolean(options.showInView)
    return { switchToModel: needsModel, revealInTree: inModel || needsModel }
  }
  return { switchToModel: !inModel, revealInTree: true }
}
