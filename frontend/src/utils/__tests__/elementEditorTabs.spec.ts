import { describe, expect, it } from 'vitest'
import { resolveElementEditorTabs, resolveInitialEditorTab } from '@/utils/elementEditorTabs'
import { APPLICATION_DETAIL_TABS, CAPABILITY_DETAIL_TABS } from '@/utils/portfolioRoutes'

describe('elementEditorTabs', () => {
  it('offers only the general properties for ordinary elements', () => {
    const tabs = resolveElementEditorTabs({ elementType: 'ArchiMate_BusinessActor', hasApplicationPortfolioItem: false })
    expect(tabs.map((t) => t.id)).toEqual(['properties'])
  })

  it('adds the application detail tabs for applications in the portfolio', () => {
    const tabs = resolveElementEditorTabs({
      elementType: 'ArchiMate_ApplicationComponent',
      hasApplicationPortfolioItem: true,
    })
    expect(tabs[0].id).toBe('properties')
    expect(tabs.slice(1).map((t) => t.panelTab)).toEqual([...APPLICATION_DETAIL_TABS])
    expect(tabs.slice(1).every((t) => t.panel === 'application' && t.id === `application:${t.panelTab}`)).toBe(true)
  })

  it('leaves out the portfolio tabs for applications outside the portfolio', () => {
    const tabs = resolveElementEditorTabs({
      elementType: 'ArchiMate_ApplicationComponent',
      hasApplicationPortfolioItem: false,
    })
    expect(tabs.map((t) => t.id)).toEqual(['properties'])
  })

  it('resolves the requested tab only if the element has it', () => {
    const tabs = resolveElementEditorTabs({
      elementType: 'ArchiMate_ApplicationComponent',
      hasApplicationPortfolioItem: true,
    })
    const requested = `application:${APPLICATION_DETAIL_TABS[1]}`
    expect(resolveInitialEditorTab(tabs, requested)).toBe(requested)
    expect(resolveInitialEditorTab(tabs, 'application:unknown')).toBe('properties')
    expect(resolveInitialEditorTab(tabs, null)).toBe('properties')
    expect(resolveInitialEditorTab([], 'properties')).toBe('properties')
  })

  it('adds capability detail tabs for ArchiMate capabilities in the portfolio', () => {
    const tabs = resolveElementEditorTabs({
      elementType: 'ArchiMate_Capability',
      hasApplicationPortfolioItem: false,
      hasCapabilityPortfolioItem: true,
    })
    expect(tabs[0].id).toBe('properties')
    expect(tabs.slice(1).map((t) => t.panelTab)).toEqual([...CAPABILITY_DETAIL_TABS])
    expect(tabs.slice(1).every((t) => t.panel === 'capability' && t.id === `capability:${t.panelTab}`)).toBe(true)
  })
})
