import { describe, expect, it } from 'vitest'
import type { ApplicationPortfolioItemDto, PortfolioCriterionDto } from '@/types/models'
import {
  calculatePortfolioAssessment,
  classifyPortfolioScores,
  computePortfolioSummary,
} from '@/utils/portfolioCalculator'

describe('portfolioCalculator', () => {
  const criteria: PortfolioCriterionDto[] = [
    { id: 'b1', dimension: 'Business', name: 'Anforderungen', description: '', weight: 0.1, sortOrder: 0 },
    { id: 'b2', dimension: 'Business', name: 'Nutzen', description: '', weight: 0.2, sortOrder: 1 },
    { id: 't1', dimension: 'Technical', name: 'Wartbarkeit', description: '', weight: 2.0, sortOrder: 0 },
    { id: 't2', dimension: 'Technical', name: 'Nullgewicht', description: '', weight: 0, sortOrder: 1 },
  ]

  it('handles IEEE-754 decimal weights cleanly without boundary drift at threshold 3.0', () => {
    const result = calculatePortfolioAssessment(
      criteria,
      [
        { criterionId: 'b1', score: 3 },
        { criterionId: 'b2', score: 3 },
        { criterionId: 't1', score: 3 },
      ],
      3.0,
      3.0,
    )

    expect(result.businessScore).toBe(3)
    expect(result.technicalScore).toBe(3)
    expect(result.autoRecommendation).toBe('Invest')
  })

  it('excludes unrated criteria and treats zero-weight-only dimensions as unrated', () => {
    const result = calculatePortfolioAssessment(
      criteria,
      [
        { criterionId: 'b1', score: 5 },
        { criterionId: 't2', score: 5 },
      ],
      3.0,
      3.0,
    )

    expect(result.businessScore).toBe(5)
    expect(result.ratedBusinessCount).toBe(1)
    expect(result.technicalScore).toBeNull()
    expect(result.autoRecommendation).toBe('Unclassified')
  })

  it('uses unrounded dimension scores for all four quadrants and independent thresholds', () => {
    expect(classifyPortfolioScores(2.99, 3.0, 3.0, 3.0)).toBe('Sustain')
    expect(classifyPortfolioScores(3.0, 2.99, 3.0, 3.0)).toBe('Migrate')
    expect(classifyPortfolioScores(2.99, 2.99, 3.0, 3.0)).toBe('Retire')
    expect(classifyPortfolioScores(3.0, 3.0, 3.0, 3.0)).toBe('Invest')
    expect(classifyPortfolioScores(3.4, 2.6, 3.5, 2.5)).toBe('Sustain')
    expect(classifyPortfolioScores(null, 4.0, 3.0, 3.0)).toBe('Unclassified')
  })

  it('computes summary counts accurately including manual overrides and due reviews', () => {
    const base: ApplicationPortfolioItemDto = {
      elementId: 'e1',
      packageId: 'p1',
      packagePath: 'Apps',
      title: 'App 1',
      alias: '',
      description: '',
      businessScore: 4,
      technicalScore: 2,
      ratedBusinessCriteriaCount: 1,
      totalBusinessCriteriaCount: 1,
      ratedTechnicalCriteriaCount: 1,
      totalTechnicalCriteriaCount: 1,
      autoRecommendation: 'Migrate',
      manualRecommendation: 'Invest',
      manualJustification: 'Priorität',
      effectiveRecommendation: 'Invest',
      hasManualOverride: true,
      annualOperatingCost: 50000,
      businessCriticality: 'High',
      lifecycleStatus: 'Active',
      organizationalUnit: 'IT',
      applicationCategory: 'Kern',
      owner: 'Alice',
      isReviewDue: true,
      canEdit: true,
      scores: [],
    }
    const unclassified: ApplicationPortfolioItemDto = {
      ...base,
      elementId: 'e2',
      businessScore: null,
      technicalScore: null,
      autoRecommendation: 'Unclassified',
      manualRecommendation: null,
      manualJustification: '',
      effectiveRecommendation: 'Unclassified',
      hasManualOverride: false,
      isReviewDue: false,
    }

    const summary = computePortfolioSummary([base, unclassified])
    expect(summary.totalApplications).toBe(2)
    expect(summary.classifiedCount).toBe(1)
    expect(summary.unclassifiedCount).toBe(1)
    expect(summary.investCount).toBe(1)
    expect(summary.manualOverrideCount).toBe(1)
    expect(summary.reviewDueCount).toBe(1)
  })
})
