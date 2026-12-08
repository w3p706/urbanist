import { describe, expect, it } from 'vitest'
import {
  areaForShortcut,
  areaRoute,
  canAccessArea,
  isEditableTarget,
  quickSearchAction,
  resolveArea,
  resolveQualityTab,
  resolveSettingsTab,
  shortcutLabel,
  shortcutNumberFromCode,
  visibleAreas,
  type ShortcutEventLike,
} from '@/utils/workspaceAreas'

const editor = { canComment: true, canManageProject: true }
const sharedEditor = { canComment: true, canManageProject: false }
const commenter = { canComment: true, canManageProject: false }
const viewer = { canComment: false, canManageProject: false }
const noFlags = () => false
const allFlags = () => true

const keys = (permissions: typeof editor, flags = noFlags) => visibleAreas(permissions, flags).map((a) => a.key)

describe('resolveArea', () => {
  it('reads the area from the route meta and falls back to the model', () => {
    expect(resolveArea({ area: 'portfolio' })).toBe('portfolio')
    expect(resolveArea({ area: 'quality' })).toBe('quality')
    expect(resolveArea({ area: 'settings' })).toBe('settings')
    expect(resolveArea({})).toBe('model')
    expect(resolveArea(undefined)).toBe('model')
    expect(resolveArea({ area: 'unknown' })).toBe('model')
  })

  it('resolves tabs with a default for missing or unknown values', () => {
    expect(resolveQualityTab(undefined)).toBe('ownership')
    expect(resolveQualityTab('consistency')).toBe('consistency')
    expect(resolveQualityTab('reviews')).toBe('reviews')
    expect(resolveQualityTab('x')).toBe('ownership')
    expect(resolveSettingsTab(undefined)).toBe('general')
    expect(resolveSettingsTab('general')).toBe('general')
    expect(resolveSettingsTab('access')).toBe('access')
    expect(resolveSettingsTab('portfolio')).toBe('portfolio')
    expect(resolveSettingsTab('data')).toBe('data')
    expect(resolveSettingsTab('x')).toBe('general')
  })
})

describe('visibility of the areas per role (R-01 … R-03)', () => {
  it('shows all areas to editors of the owner team', () => {
    expect(keys(editor)).toEqual(['model', 'portfolio', 'transformation', 'quality', 'comments', 'settings'])
  })

  it('hides Einstellungen without canManageProject, without leaving a gap', () => {
    expect(keys(sharedEditor)).toEqual(['model', 'portfolio', 'transformation', 'quality', 'comments'])
    expect(keys(commenter)).toEqual(['model', 'portfolio', 'transformation', 'quality', 'comments'])
  })

  it('hides Kommentare and Einstellungen from viewers', () => {
    expect(keys(viewer)).toEqual(['model', 'portfolio', 'transformation', 'quality'])
    expect(canAccessArea('comments', viewer)).toBe(false)
    expect(canAccessArea('settings', viewer)).toBe(false)
    expect(canAccessArea('quality', viewer)).toBe(true)
  })

  it('follows a role change without further input', () => {
    // Editor → Commenter loses Einstellungen, Commenter → Viewer loses Kommentare
    expect(keys(editor)).toContain('settings')
    expect(keys(commenter)).not.toContain('settings')
    expect(keys(viewer)).not.toContain('comments')
  })

  it('shows Transformation to every role without a feature flag (REQ-IA-06 TR-01, A-01)', () => {
    for (const permissions of [editor, sharedEditor, commenter, viewer]) {
      expect(keys(permissions, noFlags)).toContain('transformation')
      expect(canAccessArea('transformation', permissions)).toBe(true)
    }
    expect(keys(editor, allFlags)).toEqual(keys(editor, noFlags))
  })

  it('does not show a counter anywhere (BN-20): definitions carry no count source', () => {
    for (const area of visibleAreas(editor, allFlags)) {
      expect(Object.keys(area)).not.toContain('count')
      expect(Object.keys(area)).not.toContain('badge')
    }
  })
})

describe('keyboard shortcuts (BN-06)', () => {
  const visible = visibleAreas(editor, noFlags)
  const event = (over: Partial<ShortcutEventLike>): ShortcutEventLike => ({
    altKey: true,
    ctrlKey: false,
    metaKey: false,
    shiftKey: false,
    code: 'Digit2',
    target: { tagName: 'DIV' } as unknown as EventTarget,
    ...over,
  })

  it('maps ⌥1 … ⌥6 by KeyboardEvent.code, not by the typed character', () => {
    expect(shortcutNumberFromCode('Digit1')).toBe(1)
    expect(shortcutNumberFromCode('Numpad6')).toBe(6)
    expect(shortcutNumberFromCode('KeyA')).toBeNull()
    expect(shortcutNumberFromCode('Digit0')).toBeNull()
    expect(areaForShortcut(event({ code: 'Digit1' }), visible)).toBe('model')
    expect(areaForShortcut(event({ code: 'Digit2' }), visible)).toBe('portfolio')
    expect(areaForShortcut(event({ code: 'Digit3' }), visible)).toBe('transformation')
    expect(areaForShortcut(event({ code: 'Digit4' }), visible)).toBe('quality')
    expect(areaForShortcut(event({ code: 'Digit5' }), visible)).toBe('comments')
    expect(areaForShortcut(event({ code: 'Digit6' }), visible)).toBe('settings')
  })

  it('needs exactly the Alt key', () => {
    expect(areaForShortcut(event({ altKey: false }), visible)).toBeNull()
    expect(areaForShortcut(event({ ctrlKey: true }), visible)).toBeNull()
    expect(areaForShortcut(event({ metaKey: true }), visible)).toBeNull()
    expect(areaForShortcut(event({ shiftKey: true }), visible)).toBeNull()
  })

  it('does not fire while typing in an input, a textarea, a select or a contenteditable (A-04)', () => {
    for (const tagName of ['INPUT', 'TEXTAREA', 'SELECT']) {
      expect(areaForShortcut(event({ target: { tagName } as unknown as EventTarget }), visible)).toBeNull()
    }
    expect(
      areaForShortcut(event({ target: { tagName: 'DIV', isContentEditable: true } as unknown as EventTarget }), visible),
    ).toBeNull()
    expect(
      isEditableTarget({ tagName: 'DIV', getAttribute: () => 'true' } as unknown as EventTarget),
    ).toBe(true)
    expect(isEditableTarget({ tagName: 'DIV', getAttribute: () => 'false' } as unknown as EventTarget)).toBe(false)
    expect(isEditableTarget(null)).toBe(false)
  })

  it('ignores the shortcut of an area that is not visible', () => {
    // Einstellungen (6) is hidden by the role, Kommentare (5) as well
    expect(areaForShortcut(event({ code: 'Digit3' }), visible)).toBe('transformation')
    expect(areaForShortcut(event({ code: 'Digit6' }), visibleAreas(viewer, noFlags))).toBeNull()
    expect(areaForShortcut(event({ code: 'Digit5' }), visibleAreas(viewer, noFlags))).toBeNull()
  })

  it('formats the tooltip hint per platform', () => {
    expect(shortcutLabel(2, true)).toBe('⌥2')
    expect(shortcutLabel(2, false)).toBe('Alt+2')
  })
})

describe('area routes', () => {
  it('links to the model through the last active view (BN-12)', () => {
    expect(areaRoute('model', 'p1', { shortCode: 'abc123' })).toEqual({
      name: 'view-share',
      params: { shortCode: 'abc123' },
      query: undefined,
    })
    expect(areaRoute('model', 'p1')).toEqual({ name: 'workspace', params: { projectId: 'p1' }, query: undefined })
  })

  it('opens the quality area with an explicit tab so that a new tab shows …/quality/ownership (A-13)', () => {
    expect(areaRoute('quality', 'p1')).toEqual({
      name: 'project-quality',
      params: { projectId: 'p1', tab: 'ownership' },
      query: undefined,
    })
    expect(areaRoute('quality', 'p1', { tab: 'reviews' }).valueOf()).toMatchObject({ params: { tab: 'reviews' } })
    expect(areaRoute('settings', 'p1')).toMatchObject({ name: 'project-settings', params: { tab: 'general' } })
    expect(areaRoute('settings', 'p1', { tab: 'access' })).toEqual({
      name: 'project-settings',
      params: { projectId: 'p1', tab: 'access' },
      query: undefined,
    })
    expect(areaRoute('settings', 'p1', { tab: 'data' })).toEqual({
      name: 'project-settings',
      params: { projectId: 'p1', tab: 'data' },
      query: undefined,
    })
  })

  it('opens the transformation area with an explicit tab (REQ-IA-06 TR-02, BN-13)', () => {
    expect(areaRoute('transformation', 'p1')).toEqual({
      name: 'project-transformation',
      params: { projectId: 'p1', tab: 'roadmap' },
      query: undefined,
    })
    expect(areaRoute('transformation', 'p1', { tab: 'transitions', query: { syncPointId: 's1' } })).toEqual({
      name: 'project-transformation',
      params: { projectId: 'p1', tab: 'transitions' },
      query: { syncPointId: 's1' },
    })
  })

  it('reopens the last visited portfolio sub page, the overview by default (REQ-IA-08 PF-01, BN-13)', () => {
    expect(areaRoute('portfolio', 'p1')).toMatchObject({ name: 'project-portfolio', params: { projectId: 'p1' } })
    expect(areaRoute('portfolio', 'p1', { tab: 'overview' })).toMatchObject({ name: 'project-portfolio' })
    expect(areaRoute('portfolio', 'p1', { tab: 'applications' })).toMatchObject({ name: 'project-portfolio-applications' })
    expect(areaRoute('portfolio', 'p1', { tab: 'technologies' })).toMatchObject({ name: 'project-portfolio-technologies' })
  })
})

describe('quick search outside the model (BN-32)', () => {
  it('selects an element without switching the area', () => {
    for (const area of ['portfolio', 'quality', 'comments', 'transformation'] as const) {
      expect(quickSearchAction('Element', area)).toEqual({ switchToModel: false, revealInTree: false })
    }
  })

  it('keeps the model behaviour: select and reveal in the explorer', () => {
    expect(quickSearchAction('Element', 'model')).toEqual({ switchToModel: false, revealInTree: true })
    expect(quickSearchAction('View', 'model')).toEqual({ switchToModel: false, revealInTree: true })
  })

  it('opens the model for views, packages and "show in view"', () => {
    expect(quickSearchAction('View', 'quality').switchToModel).toBe(true)
    expect(quickSearchAction('Package', 'portfolio').switchToModel).toBe(true)
    expect(quickSearchAction('Element', 'quality', { showInView: true }).switchToModel).toBe(true)
    expect(quickSearchAction('Element', 'model', { showInView: true }).switchToModel).toBe(false)
  })
})
