import { describe, expect, it } from 'vitest'
import {
  buildRadialActions,
  clampMenuCenter,
  layoutPills,
  layoutRadialButtons,
  nextEnabledIndex,
  shouldShowNodeGear,
  type RadialActionContext,
} from '@/utils/radialMenu'

const editor: RadialActionContext = {
  canEditElement: true,
  canComment: true,
  canEditViewContent: true,
  hasStagedAiDraft: false,
  otherViewCount: 2,
  impactActiveForElement: false,
}

describe('buildRadialActions', () => {
  it('gives editors all six actions with the destructive one last', () => {
    const actions = buildRadialActions(editor)
    expect(actions.map((a) => a.id)).toEqual(['edit', 'comments', 'views', 'impact', 'ai', 'remove'])
    expect(actions.at(-1)).toMatchObject({ id: 'remove', destructive: true, disabled: false })
    expect(actions[0].label).toBe('Bearbeiten …')
  })

  it('limits viewers to read-only actions', () => {
    const actions = buildRadialActions({
      ...editor,
      canEditElement: false,
      canComment: false,
      canEditViewContent: false,
    })
    expect(actions.map((a) => a.id)).toEqual(['edit', 'views', 'impact', 'ai'])
    expect(actions[0].label).toBe('Details ansehen …')
  })

  it('lets commenters see comments but not remove nodes', () => {
    const ids = buildRadialActions({ ...editor, canEditElement: false, canEditViewContent: false }).map((a) => a.id)
    expect(ids).toContain('comments')
    expect(ids).not.toContain('remove')
  })

  it('disables removal while an AI draft is staged and views without other views', () => {
    const actions = buildRadialActions({ ...editor, hasStagedAiDraft: true, otherViewCount: 0 })
    expect(actions.find((a) => a.id === 'remove')?.disabled).toBe(true)
    const views = actions.find((a) => a.id === 'views')
    expect(views).toMatchObject({ disabled: true, hasSubmenu: false, disabledReason: 'In keiner anderen View' })
  })

  it('turns the impact action into an "off" toggle when active', () => {
    const inactive = buildRadialActions(editor).find((a) => a.id === 'impact')
    expect(inactive).toMatchObject({ hasSubmenu: true })
    expect(inactive?.active).toBeFalsy()
    const active = buildRadialActions({ ...editor, impactActiveForElement: true }).find((a) => a.id === 'impact')
    expect(active).toMatchObject({ active: true, label: 'Auswirkung ausblenden' })
    expect(active?.hasSubmenu).toBeFalsy()
  })
})

describe('layoutRadialButtons', () => {
  it('places the first button at 12 o\'clock and spaces buttons evenly', () => {
    const slots = layoutRadialButtons(4, 100, 100, 60)
    expect(slots.map((s) => s.midDeg)).toEqual([0, 90, 180, 270])
    expect(slots[0].center.x).toBeCloseTo(100)
    expect(slots[0].center.y).toBeCloseTo(40)
    expect(slots[1].center.x).toBeCloseTo(160)
    expect(slots[2].center.y).toBeCloseTo(160)
  })

  it('returns no slots for zero actions', () => {
    expect(layoutRadialButtons(0, 0, 0, 60)).toEqual([])
  })
})

describe('clampMenuCenter', () => {
  const vp = { width: 800, height: 600 }
  it('keeps the menu inside all four edges', () => {
    expect(clampMenuCenter({ x: 5, y: 5 }, 90, vp)).toEqual({ x: 98, y: 98 })
    expect(clampMenuCenter({ x: 795, y: 595 }, 90, vp)).toEqual({ x: 702, y: 502 })
    expect(clampMenuCenter({ x: 400, y: 300 }, 90, vp)).toEqual({ x: 400, y: 300 })
  })

  it('centres the menu when the viewport is smaller than the menu', () => {
    expect(clampMenuCenter({ x: 10, y: 10 }, 90, { width: 120, height: 100 })).toEqual({ x: 60, y: 50 })
  })
})

describe('layoutPills', () => {
  const opts = { pillHeight: 28, gap: 6, offset: 10, maxPillWidth: 240 }

  it('places pills on the side the segment points to, hugging the ring', () => {
    const layout = layoutPills({ x: 400, y: 300 }, 80, 90, 3, { width: 1200, height: 800 }, opts)
    expect(layout.side).toBe('right')
    expect(layout.items).toHaveLength(3)
    // The middle pill is closest to the ring's widest point, so it sits furthest out.
    expect(layout.items[1].x).toBeGreaterThan(layout.items[0].x)
    expect(layout.items[1].x).toBeGreaterThan(layout.items[2].x)
    for (const item of layout.items) expect(item.x).toBeGreaterThan(400)
  })

  it('flips to the other side when there is no room', () => {
    const layout = layoutPills({ x: 1100, y: 300 }, 80, 90, 2, { width: 1200, height: 800 }, opts)
    expect(layout.side).toBe('left')
    for (const item of layout.items) expect(item.x).toBeLessThan(1100)
    const left = layoutPills({ x: 100, y: 300 }, 80, 270, 2, { width: 1200, height: 800 }, opts)
    expect(left.side).toBe('right')
  })

  it('clamps the stack vertically into the viewport', () => {
    const layout = layoutPills({ x: 400, y: 20 }, 80, 0, 5, { width: 1200, height: 800 }, opts)
    expect(layout.items[0].y).toBeGreaterThanOrEqual(8)
    const bottom = layoutPills({ x: 400, y: 790 }, 80, 180, 5, { width: 1200, height: 800 }, opts)
    expect(bottom.items.at(-1)!.y + 28).toBeLessThanOrEqual(792)
  })
})

describe('shouldShowNodeGear', () => {
  it('requires a minimum on-screen size', () => {
    expect(shouldShowNodeGear({ width: 120, height: 60 })).toBe(true)
    expect(shouldShowNodeGear({ width: 60, height: 60 })).toBe(false)
    expect(shouldShowNodeGear({ width: 200, height: 20 })).toBe(false)
    expect(shouldShowNodeGear({ width: 110, height: 60 })).toBe(false)
  })
})

describe('nextEnabledIndex', () => {
  const list = [{ disabled: false }, { disabled: true }, { disabled: false }, { disabled: false }]
  it('skips disabled entries and wraps around', () => {
    expect(nextEnabledIndex(list, 0, 1)).toBe(2)
    expect(nextEnabledIndex(list, 3, 1)).toBe(0)
    expect(nextEnabledIndex(list, 0, -1)).toBe(3)
    expect(nextEnabledIndex(list, 2, -1)).toBe(0)
  })

  it('handles lists without other enabled entries', () => {
    expect(nextEnabledIndex([{ disabled: false }], 0, 1)).toBe(0)
    expect(nextEnabledIndex([], 0, 1)).toBe(-1)
  })
})
