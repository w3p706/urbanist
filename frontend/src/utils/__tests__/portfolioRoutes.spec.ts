import { describe, expect, it } from 'vitest'
import {
  legacyPortfolioTarget,
  mapLegacyAssessmentTab,
  portfolioBaseRedirect,
  portfolioSubpageOfRoute,
  resolveApplicationDetailTab,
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

  it('maps the tabs of the old dialog to the tabs of the detail page', () => {
    expect(mapLegacyAssessmentTab('metadata')).toBe('data')
    expect(mapLegacyAssessmentTab('recommendation')).toBe('scores')
    expect(mapLegacyAssessmentTab('exceptions')).toBe('target')
    expect(mapLegacyAssessmentTab('history')).toBe('history')
    expect(mapLegacyAssessmentTab(undefined)).toBe('scores')
    expect(resolveApplicationDetailTab('nonsense')).toBe('scores')
  })

  it('knows the sub page of every portfolio route', () => {
    expect(portfolioSubpageOfRoute('project-portfolio-application')).toBe('applications')
    expect(portfolioSubpageOfRoute('project-portfolio-technology')).toBe('technologies')
    expect(portfolioSubpageOfRoute('project-quality')).toBeNull()
  })
})
