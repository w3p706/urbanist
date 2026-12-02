import type { PortfolioColorProperty, PortfolioSizeProperty } from '@/types/models'
import {
  APPLICATION_COLUMNS,
  isApplicationColumnViewId,
  type ApplicationColumnViewId,
} from '@/utils/portfolioColumns'

/**
 * Personal preferences of the area "Portfolio" per person and workspace (REQ-IA-08 PF-14, PF-30, PF-42, NF-03). They
 * live in `localStorage`; reading is tolerant so that an old or hand-edited entry never breaks the page.
 */
export interface PortfolioPreferences {
  columnView: ApplicationColumnViewId
  customColumns: string[]
  colorBy: PortfolioColorProperty | null
  sizeBy: PortfolioSizeProperty | null
  /** Context panel stays pinned next to the detail page (PF-42). */
  contextPinned: boolean
  /** Short list of the detail page is collapsed by the person (PF-41). */
  detailListCollapsed: boolean
}

export const DEFAULT_PORTFOLIO_PREFERENCES: PortfolioPreferences = {
  columnView: 'assessment',
  customColumns: [],
  colorBy: null,
  sizeBy: null,
  contextPinned: false,
  detailListCollapsed: false,
}

const STORAGE_PREFIX = 'ea_portfolio_prefs:'

export function portfolioPreferencesKey(userId: string | null | undefined, projectId: string): string {
  return `${STORAGE_PREFIX}${userId ?? 'anonymous'}:${projectId}`
}

const VALID_COLUMN_IDS = new Set(APPLICATION_COLUMNS.map((c) => c.id))

export function sanitizePortfolioPreferences(raw: unknown): PortfolioPreferences {
  const value = (raw && typeof raw === 'object' ? raw : {}) as Record<string, unknown>
  const customColumns = Array.isArray(value.customColumns)
    ? value.customColumns.filter((id): id is string => typeof id === 'string' && VALID_COLUMN_IDS.has(id))
    : []
  return {
    columnView: isApplicationColumnViewId(value.columnView) ? value.columnView : DEFAULT_PORTFOLIO_PREFERENCES.columnView,
    customColumns,
    colorBy: typeof value.colorBy === 'string' ? (value.colorBy as PortfolioColorProperty) : null,
    sizeBy: typeof value.sizeBy === 'string' ? (value.sizeBy as PortfolioSizeProperty) : null,
    contextPinned: value.contextPinned === true,
    detailListCollapsed: value.detailListCollapsed === true,
  }
}

export function loadPortfolioPreferences(
  key: string,
  storage: Pick<Storage, 'getItem'> | null = safeStorage(),
): PortfolioPreferences {
  try {
    const text = storage?.getItem(key)
    return sanitizePortfolioPreferences(text ? JSON.parse(text) : null)
  } catch {
    return { ...DEFAULT_PORTFOLIO_PREFERENCES }
  }
}

export function savePortfolioPreferences(
  key: string,
  preferences: PortfolioPreferences,
  storage: Pick<Storage, 'setItem'> | null = safeStorage(),
): void {
  try {
    storage?.setItem(key, JSON.stringify(preferences))
  } catch {
    // Storage may be unavailable (private mode, quota): the preference then only lives for this visit.
  }
}

function safeStorage(): Storage | null {
  try {
    return globalThis.localStorage ?? null
  } catch {
    return null
  }
}
