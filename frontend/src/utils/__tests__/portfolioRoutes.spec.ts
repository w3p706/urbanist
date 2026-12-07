import { describe, expect, it } from 'vitest'
import {
  dataObjectDetailLocation,
  isPortfolioDetailRoute,
  legacyPortfolioTarget,
  detailTabRedirect,
  portfolioBaseRedirect,
  portfolioSubpageOfRoute,
  resolveDetailTabParam,
} from '@/utils/portfolioRoutes'

describe('old portfolio links are rewritten once (PF-01, A-02)', () => {
  it('maps the stewardship section with missing data to the application list', () => {
    expect(legacyPortfolioTarget({ section: 'stewardship', missing: '1' })).toEqual({
      sub: 'applications',
      query: { missing: '1' },
    })
  })

  it('maps list=technologies and keeps unrelated parameters', () => {
    expect(legacyPortfolioTarget({ section: 'stewardship', list: 'technologies', elementId: 'E1' })).toEqual({
      sub: 'technologies',
      query: { elementId: 'E1' },
    })
  })

  it('maps the assessment section to the overview', () => {
    expect(legacyPortfolioTarget({ section: 'assessment' }).sub).toBe('overview')
  })

  it('redirects the base route to the overview, or to the page an old link stood for', () => {
    expect(portfolioBaseRedirect({ params: { projectId: 'p1' }, query: {} })).toMatchObject({
      name: 'project-portfolio-overview',
      params: { projectId: 'p1' },
    })
    expect(
      portfolioBaseRedirect({ params: { projectId: 'p1' }, query: { section: 'stewardship', missing: '1' } }),
    ).toMatchObject({ name: 'project-portfolio-applications', query: { missing: '1' } })
  })

  it('maps the tabs of the old dialog and the old detail links to the new tab ids', () => {
    expect(resolveDetailTabParam('metadata')).toBe('operations')
    expect(resolveDetailTabParam('recommendation')).toBe('assessment')
    expect(resolveDetailTabParam('exceptions')).toBe('target')
    expect(resolveDetailTabParam('history')).toBe('history')
    expect(resolveDetailTabParam(undefined)).toBeNull()
    expect(resolveDetailTabParam('nonsense')).toBeNull()
  })

  it('redirects old detail links once and leaves current ones alone', () => {
    expect(detailTabRedirect('scores')).toBe('assessment')
    expect(detailTabRedirect('data')).toBe('operations')
    expect(detailTabRedirect('standard')).toBe('operations')
    expect(detailTabRedirect('usage')).toBe('relations')
    expect(detailTabRedirect('lineage')).toBe('relations')
    expect(detailTabRedirect('compliance')).toBe('operations')
    expect(detailTabRedirect('nonsense')).toBeNull()
    expect(detailTabRedirect('assessment')).toBeUndefined()
    expect(detailTabRedirect('overview')).toBeUndefined()
    expect(detailTabRedirect(undefined)).toBeUndefined()
  })

  it('knows the sub page of every portfolio route', () => {
    expect(portfolioSubpageOfRoute('project-portfolio-application')).toBe('applications')
    expect(portfolioSubpageOfRoute('project-portfolio-technology')).toBe('technologies')
    expect(portfolioSubpageOfRoute('project-quality')).toBeNull()
  })
})

describe('data sub page (Portfolio › Daten)', () => {
  it('knows the sub page of the list and of the detail route', () => {
    expect(portfolioSubpageOfRoute('project-portfolio-data')).toBe('data')
    expect(portfolioSubpageOfRoute('project-portfolio-data-object')).toBe('data')
    expect(isPortfolioDetailRoute('project-portfolio-data-object')).toBe(true)
    expect(isPortfolioDetailRoute('project-portfolio-data')).toBe(false)
  })

  it('keeps the tab in the detail location and omits the first tab', () => {
    expect(dataObjectDetailLocation('p1', 'e1')).toMatchObject({ params: { projectId: 'p1', elementId: 'e1' } })
    expect(dataObjectDetailLocation('p1', 'e1', 'overview')).toMatchObject({ params: { projectId: 'p1', elementId: 'e1' } })
    expect(dataObjectDetailLocation('p1', 'e1', 'operations', { q: 'x' })).toMatchObject({
      params: { tab: 'operations' },
      query: { q: 'x' },
    })
  })
})
