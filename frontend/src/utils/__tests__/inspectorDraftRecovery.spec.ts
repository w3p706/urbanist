import { describe, expect, it } from 'vitest'
import {
  isSaveShortcut,
  saveShortcutLabel,
  stashFailedDraft,
  takeFailedDraft,
} from '@/utils/inspectorDraftRecovery'

function key(init: Partial<KeyboardEventInit> & { key: string }) {
  return { altKey: false, ctrlKey: false, metaKey: false, shiftKey: false, ...init } as KeyboardEvent
}

describe('inspectorDraftRecovery', () => {
  it('hands a stashed draft back exactly once', () => {
    stashFailedDraft('element:a', { title: 'Entwurf' })
    expect(takeFailedDraft('element:b')).toBeNull()
    expect(takeFailedDraft<{ title: string }>('element:a')).toEqual({ title: 'Entwurf' })
    expect(takeFailedDraft('element:a')).toBeNull()
  })

  it('recognises ⌘S / Ctrl+S only without other modifiers', () => {
    expect(isSaveShortcut(key({ key: 's', metaKey: true }))).toBe(true)
    expect(isSaveShortcut(key({ key: 'S', ctrlKey: true }))).toBe(true)
    expect(isSaveShortcut(key({ key: 's' }))).toBe(false)
    expect(isSaveShortcut(key({ key: 's', metaKey: true, shiftKey: true }))).toBe(false)
    expect(isSaveShortcut(key({ key: 's', ctrlKey: true, altKey: true }))).toBe(false)
    expect(isSaveShortcut(key({ key: 'z', metaKey: true }))).toBe(false)
  })

  it('labels the shortcut per platform', () => {
    expect(saveShortcutLabel(true)).toBe('⌘S')
    expect(saveShortcutLabel(false)).toBe('Strg+S')
  })
})
