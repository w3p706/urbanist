/**
 * Sections of the properties tab and where their open/closed state is kept (REQ-IA-02 MO-40, MO-41).
 * The state is stored per person and element type in `localStorage`.
 */

export type InspectorSectionId =
  | 'identity'
  | 'description'
  | 'ownership'
  | 'notation'
  | 'data'
  | 'sync'
  | 'catalog'
  | 'tags'
  | 'usage'
  | 'status'
  | 'layout'

/** Names shared by elements, relationships and views so that people find their way everywhere (MO-43). */
export const INSPECTOR_SECTION_LABELS: Record<InspectorSectionId, string> = {
  identity: 'Identität',
  description: 'Beschreibung & Notizen',
  ownership: 'Verantwortung',
  notation: 'Notation',
  data: 'Fachdaten',
  sync: 'Synchronisation',
  catalog: 'Katalog',
  tags: 'Tags',
  usage: 'Verwendung',
  status: 'Status & Schreibschutz',
  layout: 'Layout',
}

/** Order of the sections of an element (MO-40). */
export const ELEMENT_SECTION_ORDER: readonly InspectorSectionId[] = [
  'identity',
  'usage',
  'description',
  'ownership',
  'notation',
  'data',
  'sync',
  'catalog',
  'tags',
  'layout',
]

/** Order of the sections of a relationship (MO-43). */
export const RELATIONSHIP_SECTION_ORDER: readonly InspectorSectionId[] = [
  'identity',
  'description',
  'notation',
  'layout',
]

/** Order of the sections of a view (MO-43). */
export const VIEW_SECTION_ORDER: readonly InspectorSectionId[] = [
  'identity',
  'description',
  'ownership',
  'status',
]

export type InspectorSectionState = Partial<Record<InspectorSectionId, boolean>>

/** 1–8 are open by default, the layout is closed (MO-41). */
export function defaultSectionOpen(id: InspectorSectionId): boolean {
  return id !== 'layout'
}

export function isSectionOpen(state: InspectorSectionState, id: InspectorSectionId): boolean {
  return state[id] ?? defaultSectionOpen(id)
}

export function sectionStorageKey(userId: string | null | undefined, typeKey: string): string {
  return `ea-inspector-sections:${userId ?? 'anonymous'}:${typeKey}`
}

type StorageLike = Pick<Storage, 'getItem' | 'setItem'>

function resolveStorage(storage?: StorageLike): StorageLike | null {
  if (storage) return storage
  try {
    return typeof localStorage === 'undefined' ? null : localStorage
  } catch {
    return null
  }
}

export function loadSectionState(
  userId: string | null | undefined,
  typeKey: string,
  storage?: StorageLike,
): InspectorSectionState {
  const store = resolveStorage(storage)
  if (!store) return {}
  try {
    const raw = store.getItem(sectionStorageKey(userId, typeKey))
    if (!raw) return {}
    const parsed: unknown = JSON.parse(raw)
    if (!parsed || typeof parsed !== 'object' || Array.isArray(parsed)) return {}
    const result: InspectorSectionState = {}
    for (const id of Object.keys(INSPECTOR_SECTION_LABELS) as InspectorSectionId[]) {
      const value = (parsed as Record<string, unknown>)[id]
      if (typeof value === 'boolean') result[id] = value
    }
    return result
  } catch {
    return {}
  }
}

export function saveSectionState(
  userId: string | null | undefined,
  typeKey: string,
  state: InspectorSectionState,
  storage?: StorageLike,
): void {
  const store = resolveStorage(storage)
  if (!store) return
  try {
    store.setItem(sectionStorageKey(userId, typeKey), JSON.stringify(state))
  } catch {
    // Full or blocked storage: the state then only lives until the page is reloaded.
  }
}
