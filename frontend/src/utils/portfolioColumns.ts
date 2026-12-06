import type {
  ApplicationPortfolioItemDto,
  PortfolioConfigDto,
  TechnologyPortfolioItemDto,
} from '@/types/models'
import { getRecommendationStyle } from '@/utils/portfolioCalculator'
import type { ColumnPriority, DataTableColumnDef } from '@/utils/dataTableColumns'

/**
 * Column definitions of the lists in the area "Portfolio" (REQ-IA-08 PF-30 … PF-35). One list with predefined column
 * views replaces the old assessment and stewardship tables; the priorities drive the width strategy (PF-50).
 */
export type ApplicationColumnViewId = 'assessment' | 'lifecycle' | 'links' | 'needs' | 'custom'

export const APPLICATION_COLUMN_VIEW_LABELS: Record<ApplicationColumnViewId, string> = {
  assessment: 'Bewertung',
  lifecycle: 'Lebenszyklus',
  links: 'Verknüpfungen',
  needs: 'Pflegebedarf',
  custom: 'Eigene',
}

export const PREDEFINED_COLUMN_VIEWS: readonly Exclude<ApplicationColumnViewId, 'custom'>[] = [
  'assessment',
  'lifecycle',
  'links',
  'needs',
]

export interface SortContext {
  config: PortfolioConfigDto | null
  /** Plateau shown in the column "Zielbild". */
  plateauId: string | null
}

export interface ApplicationColumn extends DataTableColumnDef {
  /** Value used to sort; the column is not sortable without it. */
  sortValue?: (item: ApplicationPortfolioItemDto, ctx: SortContext) => string | number | null
  /** True if the column has nothing to show for the row (PF-32). */
  isEmpty?: (item: ApplicationPortfolioItemDto) => boolean
}

function col(
  id: string,
  label: string,
  priority: ColumnPriority,
  width: number,
  extra: Partial<ApplicationColumn> = {},
): ApplicationColumn {
  return { id, label, priority, width, ...extra }
}

const blank = (value: string | null | undefined) => !value || !value.trim()

/** Width of the fixed column "Applikation" (PF-31: 240–320 px). */
export const APPLICATION_FIRST_COLUMN_WIDTH = 280
/** Width of the fixed row-menu column. */
export const ROW_ACTION_COLUMN_WIDTH = 48

export const APPLICATION_COLUMNS: readonly ApplicationColumn[] = [
  // Bewertung
  col('business', 'Fachlich', 2, 96, {
    sortKey: 'business',
    sortValue: (i) => i.businessScore,
    isEmpty: (i) => i.businessScore === null,
  }),
  col('technical', 'Technisch', 2, 96, {
    sortKey: 'technical',
    sortValue: (i) => i.technicalScore,
    isEmpty: (i) => i.technicalScore === null,
  }),
  col('recommendation', 'Handlungsempfehlung', 1, 176, {
    sortKey: 'recommendation',
    sortValue: (i, ctx) => (ctx.config ? getRecommendationStyle(i.effectiveRecommendation, ctx.config).label : i.effectiveRecommendation),
  }),
  col('criticality', 'Kritikalität', 3, 112, {
    sortKey: 'criticality',
    sortValue: (i) => i.businessCriticality,
    isEmpty: (i) => !i.businessCriticality,
  }),
  col('owner', 'Verantwortlich', 2, 148, {
    sortKey: 'owner',
    sortValue: (i) => i.owner || null,
    isEmpty: (i) => blank(i.owner),
  }),
  col('nextReview', 'Nächste Überprüfung', 3, 148, {
    sortKey: 'nextReview',
    sortValue: (i) => i.nextReviewDueAt ?? null,
    isEmpty: (i) => !i.nextReviewDueAt && !i.lastAssessedAt,
  }),
  // Lebenszyklus
  col('lifecycle', 'Lebenszyklus', 1, 128, {
    sortKey: 'lifecycle',
    sortValue: (i) => i.lifecycleStatus,
    isEmpty: (i) => !i.lifecycleStatus,
  }),
  col('eol', 'EoL-Datum', 2, 112, {
    sortKey: 'eol',
    sortValue: (i) => i.endOfLifeDate ?? null,
    isEmpty: (i) => !i.endOfLifeDate,
  }),
  col('golive', 'Produktivstart', 3, 120, {
    sortKey: 'golive',
    sortValue: (i) => i.plannedGoLiveDate ?? null,
    isEmpty: (i) => !i.plannedGoLiveDate,
  }),
  col('retire', 'Stilllegung (Plan)', 3, 132, {
    sortKey: 'retire',
    sortValue: (i) => i.plannedRetirementDate ?? null,
    isEmpty: (i) => !i.plannedRetirementDate,
  }),
  col('cost', 'Betriebskosten / J', 3, 140, {
    sortKey: 'cost',
    sortValue: (i) => i.annualOperatingCost,
    isEmpty: (i) => i.annualOperatingCost === null,
    align: 'right',
  }),
  col('techCost', 'Anteilige Technologiekosten / J', 3, 190, {
    sortKey: 'techCost',
    sortValue: (i) => i.allocatedTechnologyCost ?? null,
    isEmpty: (i) => i.allocatedTechnologyCost == null,
    align: 'right',
  }),
  col('totalCost', 'Total Kosten / J', 3, 150, {
    sortKey: 'totalCost',
    sortValue: (i) => i.totalAnnualCost ?? null,
    isEmpty: (i) => i.totalAnnualCost == null,
    align: 'right',
  }),
  col('target', 'Zielbild', 2, 136, {
    sortKey: 'target',
    isEmpty: () => false,
  }),
  // Verknüpfungen
  col('capabilities', 'Capabilities', 1, 200, {
    sortKey: 'capabilities',
    sortValue: (i) => i.capabilities?.length ?? 0,
  }),
  col('technologies', 'Technologien', 2, 112, {
    sortKey: 'technologies',
    sortValue: (i) => i.technologies?.length ?? 0,
    isEmpty: (i) => (i.technologies?.length ?? 0) === 0,
  }),
  col('flows', 'Flows', 3, 80, {
    sortKey: 'flows',
    sortValue: (i) => i.flows?.length ?? 0,
    isEmpty: (i) => (i.flows?.length ?? 0) === 0,
  }),
  col('interfaces', 'Interfaces', 3, 96, {
    sortKey: 'interfaces',
    sortValue: (i) => i.applicationInterfaces?.length ?? 0,
    isEmpty: (i) => (i.applicationInterfaces?.length ?? 0) === 0,
  }),
  col('exceptions', 'Ausnahmen', 2, 112, {
    sortKey: 'exceptions',
    sortValue: (i) => (i.exceptions ?? []).filter((e) => e.isOpen).length,
    isEmpty: (i) => (i.exceptions?.length ?? 0) === 0,
  }),
  // Pflegebedarf
  col('needs', 'Offene Angaben', 1, 280, {
    sortKey: 'needs',
    sortValue: (i) => i.missingFields?.length ?? 0,
  }),
  col('review', 'Review-Status', 2, 152, {
    sortKey: 'review',
    sortValue: (i) => i.lastReviewedAt ?? null,
  }),
  // Weitere Spalten (nur über „Spalten anpassen …“)
  col('orgUnit', 'Org.-Einheit', 3, 148, {
    sortKey: 'orgUnit',
    sortValue: (i) => i.organizationalUnit || null,
    isEmpty: (i) => blank(i.organizationalUnit),
  }),
  col('category', 'Kategorie', 3, 148, {
    sortKey: 'category',
    sortValue: (i) => i.applicationCategory || null,
    isEmpty: (i) => blank(i.applicationCategory),
  }),
]

const APPLICATION_COLUMN_BY_ID = new Map(APPLICATION_COLUMNS.map((c) => [c.id, c]))

export const APPLICATION_COLUMN_VIEWS: Record<Exclude<ApplicationColumnViewId, 'custom'>, readonly string[]> = {
  assessment: ['business', 'technical', 'recommendation', 'criticality', 'owner', 'nextReview'],
  lifecycle: ['lifecycle', 'eol', 'golive', 'retire', 'cost', 'target'],
  links: ['capabilities', 'technologies', 'flows', 'interfaces', 'exceptions'],
  needs: ['needs', 'review', 'owner'],
}

export const DEFAULT_APPLICATION_SORT = { key: 'title', dir: 'asc' } as const

export function isApplicationColumnViewId(value: unknown): value is ApplicationColumnViewId {
  return value === 'custom' || PREDEFINED_COLUMN_VIEWS.includes(value as never)
}

/** Columns of a view in display order; unknown ids of an old preference are dropped. */
export function columnsForApplicationView(
  view: ApplicationColumnViewId,
  customColumnIds: readonly string[] = [],
): ApplicationColumn[] {
  const ids = view === 'custom' ? customColumnIds : APPLICATION_COLUMN_VIEWS[view]
  const resolved = ids.map((id) => APPLICATION_COLUMN_BY_ID.get(id)).filter((c): c is ApplicationColumn => Boolean(c))
  // A custom selection keeps the order of the full list so that it stays predictable.
  return view === 'custom'
    ? APPLICATION_COLUMNS.filter((c) => resolved.some((r) => r.id === c.id))
    : resolved
}

export function applicationSortValue(
  item: ApplicationPortfolioItemDto,
  key: string,
  ctx: SortContext,
): string | number | null {
  if (key === 'title') return item.title
  const column = APPLICATION_COLUMNS.find((c) => c.sortKey === key)
  if (key === 'target') {
    const status = ctx.plateauId ? item.plateauStatuses?.find((p) => p.plateauElementId === ctx.plateauId)?.targetStatus : null
    return status ?? null
  }
  return column?.sortValue ? column.sortValue(item, ctx) : null
}

// ─── Technologies ───────────────────────────────────────────────────────────────────────────────

export interface TechnologyColumn extends DataTableColumnDef {
  sortValue?: (item: TechnologyPortfolioItemDto) => string | number | null
  isEmpty?: (item: TechnologyPortfolioItemDto) => boolean
}

export const TECHNOLOGY_FIRST_COLUMN_WIDTH = 280

export const TECHNOLOGY_COLUMNS: readonly TechnologyColumn[] = [
  { id: 'type', label: 'Typ', priority: 2, width: 160, sortKey: 'type', sortValue: (t) => t.elementType },
  {
    id: 'status',
    label: 'Standardstatus',
    priority: 1,
    width: 152,
    sortKey: 'status',
    sortValue: (t) => t.technologyStandardStatus ?? null,
  },
  {
    id: 'support',
    label: 'Hersteller-Supportende',
    priority: 1,
    width: 176,
    sortKey: 'support',
    sortValue: (t) => t.vendorSupportEndDate ?? null,
    isEmpty: (t) => !t.vendorSupportEndDate,
  },
  {
    id: 'techAnnualCost',
    label: 'Jährliche Kosten',
    priority: 2,
    width: 150,
    sortKey: 'techAnnualCost',
    sortValue: (t) => t.technologyAnnualCost ?? null,
    isEmpty: (t) => t.technologyAnnualCost == null,
    align: 'right',
  },
  {
    id: 'usage',
    label: 'Genutzt von Applikationen',
    priority: 2,
    width: 240,
    sortKey: 'usage',
    sortValue: (t) => t.linkedApplications.length,
  },
  {
    id: 'review',
    label: 'Review',
    priority: 3,
    width: 152,
    sortKey: 'review',
    sortValue: (t) => t.lastReviewedAt ?? null,
  },
]

export function technologySortValue(item: TechnologyPortfolioItemDto, key: string): string | number | null {
  if (key === 'title') return item.title
  const column = TECHNOLOGY_COLUMNS.find((c) => c.sortKey === key)
  return column?.sortValue ? column.sortValue(item) : null
}
