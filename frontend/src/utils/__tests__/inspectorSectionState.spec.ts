import { describe, expect, it } from 'vitest'
import {
  defaultSectionOpen,
  ELEMENT_SECTION_ORDER,
  INSPECTOR_SECTION_LABELS,
  isSectionOpen,
  loadSectionState,
  saveSectionState,
  sectionStorageKey,
} from '@/utils/inspectorSectionState'

function memoryStorage() {
  const map = new Map<string, string>()
  return {
    getItem: (key: string) => map.get(key) ?? null,
    setItem: (key: string, value: string) => void map.set(key, value),
  }
}

describe('inspector section state (MO-41)', () => {
  it('opens sections 1–8 and closes the layout by default', () => {
    for (const id of ELEMENT_SECTION_ORDER) {
      expect(defaultSectionOpen(id)).toBe(id !== 'layout')
    }
  })

  it('orders the element sections as in MO-40', () => {
    expect(ELEMENT_SECTION_ORDER.map((id) => INSPECTOR_SECTION_LABELS[id])).toEqual([
      'Identität',
      'Verwendung',
      'Beschreibung & Notizen',
      'Verantwortung',
      'Notation',
      'Fachdaten',
      'Synchronisation',
      'Katalog',
      'Tags',
      'Layout',
    ])
  })

  it('falls back to the defaults without a stored state', () => {
    const storage = memoryStorage()
    const state = loadSectionState('u1', 'ArchiMate_ApplicationComponent', storage)
    expect(isSectionOpen(state, 'tags')).toBe(true)
    expect(isSectionOpen(state, 'layout')).toBe(false)
  })

  it('keeps the state per person and element type (A-15)', () => {
    const storage = memoryStorage()
    saveSectionState('u1', 'ArchiMate_ApplicationComponent', { tags: false }, storage)

    const sameType = loadSectionState('u1', 'ArchiMate_ApplicationComponent', storage)
    expect(isSectionOpen(sameType, 'tags')).toBe(false)

    const otherType = loadSectionState('u1', 'ArchiMate_BusinessActor', storage)
    expect(isSectionOpen(otherType, 'tags')).toBe(true)

    const otherPerson = loadSectionState('u2', 'ArchiMate_ApplicationComponent', storage)
    expect(isSectionOpen(otherPerson, 'tags')).toBe(true)
  })

  it('builds the key from user id and element type', () => {
    expect(sectionStorageKey('u1', 'View')).toContain('u1')
    expect(sectionStorageKey('u1', 'View')).toContain('View')
  })

  it('ignores corrupt storage content', () => {
    const storage = memoryStorage()
    storage.setItem(sectionStorageKey('u1', 'View'), '{not json')
    expect(loadSectionState('u1', 'View', storage)).toEqual({})
    storage.setItem(sectionStorageKey('u1', 'View'), JSON.stringify({ tags: 'yes', layout: true, unknown: false }))
    expect(loadSectionState('u1', 'View', storage)).toEqual({ layout: true })
  })
})
