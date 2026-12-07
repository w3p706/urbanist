import { describe, expect, it } from 'vitest'
import {
  elementHasNotationSection,
  mapLegacyDetailTab,
  resolveElementDetailTabs,
  resolveInitialTab,
  type ElementDetailContext,
} from '@/utils/elementDetailTabs'

const none = { hasApplicationPortfolioItem: false }

function ids(ctx: ElementDetailContext) {
  return resolveElementDetailTabs(ctx).map((t) => t.id)
}

describe('elementDetailTabs', () => {
  it('offers overview and relations for ordinary elements', () => {
    expect(ids({ elementType: 'ArchiMate_BusinessActor', ...none })).toEqual(['overview', 'relations'])
  })

  it('adds the model tab only if the element has notation or catalog content', () => {
    expect(ids({ elementType: 'UML_Class', ...none, hasModelSections: true })).toEqual(['overview', 'relations', 'model'])
    expect(ids({ elementType: 'UML_Class', ...none, hasModelSections: false })).toEqual(['overview', 'relations'])
  })

  it('orders the tabs of an application by task', () => {
    const tabs = resolveElementDetailTabs({ elementType: 'ArchiMate_ApplicationComponent', hasApplicationPortfolioItem: true })
    expect(tabs.map((t) => t.id)).toEqual(['overview', 'operations', 'relations', 'target', 'assessment', 'history'])
    expect(tabs.find((t) => t.id === 'operations')?.panel).toEqual({ kind: 'application', tab: 'data' })
    expect(tabs.find((t) => t.id === 'assessment')?.panel).toEqual({ kind: 'application', tab: 'scores' })
    expect(tabs.find((t) => t.id === 'relations')).toMatchObject({
      sections: ['usage'],
      panel: { kind: 'application', tab: 'relations' },
    })
  })

  it('leaves out the portfolio tabs for applications outside the portfolio', () => {
    expect(ids({ elementType: 'ArchiMate_ApplicationComponent', ...none })).toEqual(['overview', 'relations'])
  })

  it('has no operations tab for capabilities and puts the impact chain under relations', () => {
    const tabs = resolveElementDetailTabs({
      elementType: 'ArchiMate_Capability',
      hasApplicationPortfolioItem: false,
      hasCapabilityPortfolioItem: true,
    })
    expect(tabs.map((t) => t.id)).toEqual(['overview', 'relations', 'target', 'assessment', 'history'])
    expect(tabs.find((t) => t.id === 'relations')?.panel).toEqual({ kind: 'capability', tab: 'lineage' })
    expect(tabs.find((t) => t.id === 'target')?.panel).toEqual({ kind: 'capability', tab: 'target' })
  })

  it('offers operations, relations and history for technologies', () => {
    for (const elementType of ['ArchiMate_SystemSoftware', 'ArchiMate_Node', 'ArchiMate_TechnologyService'] as const) {
      const tabs = resolveElementDetailTabs({ elementType, ...none, hasTechnologyPortfolioItem: true })
      expect(tabs.map((t) => t.id)).toEqual(['overview', 'operations', 'relations', 'history'])
      expect(tabs[1].panel).toEqual({ kind: 'technology', tab: 'standard' })
      expect(tabs[2].panel).toEqual({ kind: 'technology', tab: 'usage' })
    }
  })

  it('names the operations tab of data objects "Schutz & Aufbewahrung" and has no history', () => {
    for (const elementType of ['ArchiMate_BusinessObject', 'ArchiMate_DataObject'] as const) {
      const tabs = resolveElementDetailTabs({ elementType, ...none, hasDataPortfolioItem: true })
      expect(tabs.map((t) => t.id)).toEqual(['overview', 'operations', 'relations'])
      expect(tabs[1]).toMatchObject({ label: 'Schutz & Aufbewahrung', panel: { kind: 'data', tab: 'compliance' } })
      expect(tabs[2].panel).toEqual({ kind: 'data', tab: 'lineage' })
    }
  })

  it('shows the synchronization points of an implementation event as its own tab', () => {
    const tabs = resolveElementDetailTabs({ elementType: 'ArchiMate_ImplementationEvent', ...none })
    expect(tabs.map((t) => t.id)).toEqual(['overview', 'relations', 'target'])
    expect(tabs[2]).toMatchObject({ label: 'Synchronisation', sections: ['sync'] })
  })

  it('keeps tabs without content out of the list', () => {
    const tabs = resolveElementDetailTabs({ elementType: 'ArchiMate_BusinessActor', ...none })
    expect(tabs.every((t) => t.sections.length > 0 || t.panel)).toBe(true)
  })

  it('maps legacy tab ids onto the new ones', () => {
    expect(mapLegacyDetailTab('properties')).toBe('overview')
    expect(mapLegacyDetailTab('application:data')).toBe('operations')
    expect(mapLegacyDetailTab('application:scores')).toBe('assessment')
    expect(mapLegacyDetailTab('capability:assessment')).toBe('assessment')
    expect(mapLegacyDetailTab('capability:lineage')).toBe('relations')
    expect(mapLegacyDetailTab('capability:target')).toBe('target')
    expect(mapLegacyDetailTab('scores')).toBe('assessment')
    expect(mapLegacyDetailTab('data')).toBe('operations')
    expect(mapLegacyDetailTab('standard')).toBe('operations')
    expect(mapLegacyDetailTab('usage')).toBe('relations')
    expect(mapLegacyDetailTab('lineage')).toBe('relations')
    expect(mapLegacyDetailTab('compliance')).toBe('operations')
    expect(mapLegacyDetailTab('history')).toBe('history')
    expect(mapLegacyDetailTab('relations')).toBe('relations')
    expect(mapLegacyDetailTab('nonsense')).toBeNull()
    expect(mapLegacyDetailTab(null)).toBeNull()
  })

  it('resolves the requested tab only if the element has it', () => {
    const tabs = resolveElementDetailTabs({ elementType: 'ArchiMate_ApplicationComponent', hasApplicationPortfolioItem: true })
    expect(resolveInitialTab(tabs, 'application:scores')).toBe('assessment')
    expect(resolveInitialTab(tabs, 'assessment')).toBe('assessment')
    const plain = resolveElementDetailTabs({ elementType: 'ArchiMate_BusinessActor', ...none })
    expect(resolveInitialTab(plain, 'application:scores')).toBe('overview')
    expect(resolveInitialTab(tabs, null)).toBe('overview')
    expect(resolveInitialTab([], 'history')).toBe('overview')
  })

  it('knows which elements have a notation section', () => {
    expect(elementHasNotationSection({ elementType: 'UML_Class' })).toBe(true)
    expect(elementHasNotationSection({ elementType: 'BPMN_Task' })).toBe(true)
    expect(elementHasNotationSection({ elementType: 'ArchiMate_BusinessActor' })).toBe(false)
    expect(elementHasNotationSection({ elementType: 'ArchiMate_BusinessActor', stereotype: 'x' })).toBe(true)
  })
})
