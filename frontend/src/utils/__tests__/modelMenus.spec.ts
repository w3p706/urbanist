import { describe, expect, it } from 'vitest'
import {
  ARRANGE_MENU_REASONS,
  INSERT_MENU_REASONS,
  NEW_MENU_REASONS,
  arrangeMenuEntries,
  insertMenuEntries,
  newMenuEntries,
  type ArrangeMenuState,
  type InsertMenuState,
  type NewMenuState,
} from '@/utils/modelMenus'

const editor: NewMenuState = {
  canEdit: true,
  canManageProject: true,
  hasModelRoot: true,
  canCreatePackage: true,
}

function byId<T extends { id: string }>(entries: T[], id: string): T {
  const entry = entries.find((e) => e.id === id)
  if (!entry) throw new Error(`entry ${id} missing`)
  return entry
}

describe('newMenuEntries (MO-02)', () => {
  it('is not shown without the right to edit (R-01)', () => {
    expect(newMenuEntries({ ...editor, canEdit: false })).toEqual([])
  })

  it('lists the entries in order with a separator before the catalog', () => {
    const entries = newMenuEntries(editor)
    expect(entries.map((e) => e.id)).toEqual(['model', 'package', 'view', 'element', 'catalog'])
    expect(byId(entries, 'catalog').separatorBefore).toBe(true)
  })

  it('disables package, view and element without a model and names the reason (A-09)', () => {
    const entries = newMenuEntries({ ...editor, hasModelRoot: false })
    for (const id of ['package', 'view', 'element']) {
      expect(byId(entries, id).disabled).toBe(true)
      expect(byId(entries, id).reason).toBe(NEW_MENU_REASONS.needsModel)
    }
    expect(byId(entries, 'model').disabled).toBe(false)
    expect(byId(entries, 'catalog').disabled).toBe(false)
  })

  it('needs the right to manage the workspace for new models', () => {
    const entry = byId(newMenuEntries({ ...editor, canManageProject: false }), 'model')
    expect(entry.disabled).toBe(true)
    expect(entry.reason).toBe(NEW_MENU_REASONS.needsManage)
  })

  it('disables Package when the marked package is not maintained by the person', () => {
    const entry = byId(newMenuEntries({ ...editor, canCreatePackage: false }), 'package')
    expect(entry.disabled).toBe(true)
    expect(entry.reason).toBe(NEW_MENU_REASONS.needsPackageRight)
  })

  it('includes View aus JSON importieren when a model root and editable package exist', () => {
    const entries = newMenuEntries({ ...editor, hasEditablePackage: true })
    expect(entries.map((e) => e.id)).toEqual(['model', 'package', 'view', 'element', 'catalog', 'import-view'])
    expect(byId(entries, 'import-view').disabled).toBe(false)
    expect(newMenuEntries({ ...editor, hasModelRoot: false, hasEditablePackage: true }).some((e) => e.id === 'import-view')).toBe(false)
  })
})

describe('insertMenuEntries (MO-11)', () => {
  const base: InsertMenuState = { canEditViewContent: true, hasStagedAiDraft: false, nodeCount: 2 }

  it('is not shown without the right to edit the view content', () => {
    expect(insertMenuEntries({ ...base, canEditViewContent: false })).toEqual([])
  })

  it('lists three placing entries and the relationship after a separator (A-02)', () => {
    const entries = insertMenuEntries(base)
    expect(entries.map((e) => e.id)).toEqual(['new-element', 'existing-element', 'catalog', 'relationship'])
    expect(byId(entries, 'relationship').separatorBefore).toBe(true)
    expect(entries.every((e) => !e.disabled)).toBe(true)
  })

  it('disables the relationship below two representations (A-03)', () => {
    const entry = byId(insertMenuEntries({ ...base, nodeCount: 1 }), 'relationship')
    expect(entry.disabled).toBe(true)
    expect(entry.reason).toBe(INSERT_MENU_REASONS.needsTwoNodes)
  })

  it('disables everything while an AI draft preview is active', () => {
    const entries = insertMenuEntries({ ...base, hasStagedAiDraft: true })
    expect(entries.every((e) => e.disabled)).toBe(true)
  })
})

describe('arrangeMenuEntries', () => {
  const base: ArrangeMenuState = {
    canEditViewContent: true,
    hasStagedAiDraft: false,
    isBusy: false,
    nodeCount: 2,
  }

  it('is not shown without the right to edit the view content', () => {
    expect(arrangeMenuEntries({ ...base, canEditViewContent: false })).toEqual([])
  })

  it('lists align-rows before ai-layout and enables both with >= 2 nodes', () => {
    const entries = arrangeMenuEntries(base)
    expect(entries.map((e) => e.id)).toEqual(['align-rows', 'ai-layout'])
    expect(entries.every((e) => !e.disabled)).toBe(true)
  })

  it('disables both entries below two representations', () => {
    const entries = arrangeMenuEntries({ ...base, nodeCount: 1 })
    expect(entries.every((e) => e.disabled && e.reason === ARRANGE_MENU_REASONS.needsTwoNodes)).toBe(true)
  })

  it('disables both entries while an AI draft preview is active', () => {
    const entries = arrangeMenuEntries({ ...base, hasStagedAiDraft: true })
    expect(entries.every((e) => e.disabled && e.reason === ARRANGE_MENU_REASONS.stagedDraft)).toBe(true)
  })

  it('disables both entries while a layout operation is running', () => {
    const entries = arrangeMenuEntries({ ...base, isBusy: true })
    expect(entries.every((e) => e.disabled && e.reason === ARRANGE_MENU_REASONS.busy)).toBe(true)
  })
})
