import type {
  ApplicationCriterionScoreDto,
  ApplicationPortfolioItemDto,
  CapabilityPortfolioItemDto,
  ModelElementReviewItemDto,
  PortfolioCategoryStyleDto,
  PortfolioConfigDto,
  PortfolioCriterionDto,
  PortfolioRecommendation,
  PortfolioSummaryCountsDto,
  TechnologyPortfolioItemDto,
} from '@/types/models'

export interface PortfolioCalculationResult {
  businessScore: number | null
  technicalScore: number | null
  ratedBusinessCount: number
  totalBusinessCount: number
  ratedTechnicalCount: number
  totalTechnicalCount: number
  autoRecommendation: PortfolioRecommendation
}

const WEIGHT_SCALE = 10000

/**
 * Computes weighted arithmetic mean using integer-scaled weights (4 decimal places, matching backend decimal(10,4))
 * so IEEE-754 rounding artifacts (e.g. (0.1*3 + 0.2*3) / (0.1 + 0.2) = 2.9999999999999996) never distort threshold checks.
 */
export function calculateDimensionScore(
  criteria: PortfolioCriterionDto[],
  scoresByCriterionId: Map<string, number>,
): { score: number | null; ratedCount: number } {
  let weightedSumScaled = 0
  let totalWeightScaled = 0
  let ratedCount = 0

  for (const criterion of criteria) {
    const raw = scoresByCriterionId.get(criterion.id)
    if (raw === undefined || raw < 1 || raw > 5) {
      continue
    }

    ratedCount++

    if (!Number.isFinite(criterion.weight) || criterion.weight <= 0) {
      continue
    }

    const scaledWeight = Math.round(criterion.weight * WEIGHT_SCALE)
    if (scaledWeight <= 0) {
      continue
    }

    weightedSumScaled += scaledWeight * raw
    totalWeightScaled += scaledWeight
  }

  if (totalWeightScaled <= 0) {
    return { score: null, ratedCount }
  }

  return {
    score: weightedSumScaled / totalWeightScaled,
    ratedCount,
  }
}

export function classifyPortfolioScores(
  businessScore: number | null,
  technicalScore: number | null,
  businessThreshold: number,
  technicalThreshold: number,
): PortfolioRecommendation {
  if (businessScore === null || technicalScore === null) {
    return 'Unclassified'
  }

  const isBusinessHigh = businessScore >= businessThreshold
  const isTechnicalHigh = technicalScore >= technicalThreshold

  if (isBusinessHigh && isTechnicalHigh) return 'Invest'
  if (isBusinessHigh && !isTechnicalHigh) return 'Migrate'
  if (!isBusinessHigh && isTechnicalHigh) return 'Sustain'
  return 'Retire'
}

export function calculatePortfolioAssessment(
  criteria: PortfolioCriterionDto[],
  scores: ApplicationCriterionScoreDto[] | Map<string, number>,
  businessThreshold: number,
  technicalThreshold: number,
): PortfolioCalculationResult {
  const scoreMap =
    scores instanceof Map
      ? scores
      : new Map<string, number>(scores.map((s) => [s.criterionId, s.score]))

  const businessCriteria = criteria.filter((c) => c.dimension === 'Business')
  const technicalCriteria = criteria.filter((c) => c.dimension === 'Technical')

  const biz = calculateDimensionScore(businessCriteria, scoreMap)
  const tech = calculateDimensionScore(technicalCriteria, scoreMap)
  const autoRecommendation = classifyPortfolioScores(
    biz.score,
    tech.score,
    businessThreshold,
    technicalThreshold,
  )

  return {
    businessScore: biz.score,
    technicalScore: tech.score,
    ratedBusinessCount: biz.ratedCount,
    totalBusinessCount: businessCriteria.length,
    ratedTechnicalCount: tech.ratedCount,
    totalTechnicalCount: technicalCriteria.length,
    autoRecommendation,
  }
}

export function computePortfolioSummary(
  items: ApplicationPortfolioItemDto[],
  technologies: TechnologyPortfolioItemDto[] = [],
  modelReviews: ModelElementReviewItemDto[] = [],
  capabilities: CapabilityPortfolioItemDto[] = [],
): PortfolioSummaryCountsDto {
  let classifiedCount = 0
  let unclassifiedCount = 0
  let investCount = 0
  let migrateCount = 0
  let sustainCount = 0
  let retireCount = 0
  let manualOverrideCount = 0
  let reviewDueCount = 0
  let missingApplicationDataCount = 0
  let missingCapabilityCount = 0
  let openExceptionsCount = 0

  for (const item of items) {
    if (item.businessScore !== null && item.technicalScore !== null) {
      classifiedCount++
    } else {
      unclassifiedCount++
    }
    if (item.hasManualOverride) manualOverrideCount++
    if (item.isReviewDue) reviewDueCount++
    if ((item.missingFields?.length ?? 0) > 0) missingApplicationDataCount++
    if ((item.capabilities?.length ?? 0) === 0) missingCapabilityCount++
    if (item.exceptions) {
      openExceptionsCount += item.exceptions.filter((e) => e.isOpen).length
    }

    switch (item.effectiveRecommendation) {
      case 'Invest':
        investCount++
        break
      case 'Migrate':
        migrateCount++
        break
      case 'Sustain':
        sustainCount++
        break
      case 'Retire':
        retireCount++
        break
    }
  }

  const missingTechnologyDataCount = technologies.filter((t) => t.missingFields.length > 0).length
  const reviewedModelElementsCount = modelReviews.filter((m) => Boolean(m.lastReviewedAt)).length
  const uncoveredCapabilitiesCount = capabilities.filter((c) => c.coverageStatus === 'WhiteSpot').length
  const redundantCapabilitiesCount = capabilities.filter(
    (c) => c.coverageStatus === 'Overlap' || c.coverageStatus === 'Redundant',
  ).length
  const missingCapabilityPortfolioDataCount = capabilities.filter((c) => c.missingFields.length > 0).length

  return {
    totalApplications: items.length,
    classifiedCount,
    unclassifiedCount,
    investCount,
    migrateCount,
    sustainCount,
    retireCount,
    manualOverrideCount,
    reviewDueCount,
    missingApplicationDataCount,
    missingCapabilityCount,
    openExceptionsCount,
    technologiesCount: technologies.length,
    missingTechnologyDataCount,
    totalModelElementsCount: modelReviews.length,
    reviewedModelElementsCount,
    unreviewedModelElementsCount: modelReviews.length - reviewedModelElementsCount,
    totalCapabilities: capabilities.length,
    uncoveredCapabilitiesCount,
    redundantCapabilitiesCount,
    missingCapabilityPortfolioDataCount,
  }
}

export function getRecommendationStyle(
  recommendation: PortfolioRecommendation,
  config: PortfolioConfigDto | null,
): PortfolioCategoryStyleDto {
  switch (recommendation) {
    case 'Invest':
      return config?.invest ?? { label: 'Investieren', bgColor: '#e4f2e9', pointColor: '#26764d' }
    case 'Migrate':
      return config?.migrate ?? { label: 'Migrieren', bgColor: '#fff1d9', pointColor: '#a66b1e' }
    case 'Sustain':
      return config?.sustain ?? { label: 'Weiterbetreiben', bgColor: '#e5eef9', pointColor: '#386da1' }
    case 'Retire':
      return config?.retire ?? { label: 'Ausser Betrieb nehmen', bgColor: '#fae7e6', pointColor: '#ae4444' }
    default:
      return { label: 'Nicht klassifiziert', bgColor: '#f1f5f9', pointColor: '#64748b' }
  }
}

export function formatPortfolioScore(score: number | null | undefined, digits = 2): string {
  if (score === null || score === undefined || !Number.isFinite(score)) {
    return '–'
  }
  return score.toFixed(digits).replace('.', ',')
}

export function formatPortfolioCurrency(
  amount: number | null | undefined,
  currencyCode = 'CHF',
): string {
  if (amount === null || amount === undefined || !Number.isFinite(amount)) {
    return '–'
  }
  const formatted = new Intl.NumberFormat('de-CH', {
    minimumFractionDigits: 0,
    maximumFractionDigits: 0,
  }).format(amount)
  return `${currencyCode} ${formatted}`
}
