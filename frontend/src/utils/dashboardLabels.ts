import type {
  DashboardCategory,
  DashboardFilterDto,
  DashboardTrafficLight,
  PortfolioRecommendation,
  TenantDashboardDto,
} from '@/types/models'

/** TIME labels and colours: the defaults of the portfolio configuration, because the overview spans many workspaces. */
export const TIME_META: Record<PortfolioRecommendation, { label: string; bg: string; color: string }> = {
  Invest: { label: 'Investieren', bg: '#e4f2e9', color: '#26764d' },
  Migrate: { label: 'Migrieren', bg: '#fff1d9', color: '#a66b1e' },
  Sustain: { label: 'Weiterbetreiben', bg: '#e5eef9', color: '#386da1' },
  Retire: { label: 'Ausser Betrieb nehmen', bg: '#fae7e6', color: '#ae4444' },
  Unclassified: { label: 'Nicht bewertet', bg: '#eef1f4', color: '#64717e' },
}

export const TRAFFIC_LIGHT_LABELS: Record<DashboardTrafficLight, string> = {
  green: 'In Ordnung',
  yellow: 'Beobachten',
  red: 'Handlungsbedarf',
  none: 'Keine Daten',
}

export const CATEGORY_LABELS: Record<DashboardCategory, string> = {
  portfolio: 'Portfolio',
  transformation: 'Transformation',
  risk: 'Risiken',
  governance: 'Qualität',
}

export const SEVERITY_LABELS = { Error: 'Kritisch', Warning: 'Warnung', Info: 'Hinweis' } as const

/** Human readable description of the active scope, used in the header, the print view and the CSV. */
export function describeScope(filter: DashboardFilterDto, dashboard: Pick<TenantDashboardDto, 'teams' | 'workspaces'>): string {
  const parts: string[] = []
  if (filter.scope === 'team') {
    parts.push(`Abteilung ${dashboard.teams.find((t) => t.id === filter.teamId)?.name ?? ''}`.trim())
  } else if (filter.scope === 'mine') {
    parts.push('Meine Verantwortung')
  } else {
    parts.push('Gesamter Mandant')
  }
  if (filter.projectId) {
    parts.push(`Workspace ${dashboard.workspaces.find((w) => w.id === filter.projectId)?.name ?? ''}`.trim())
  }
  return parts.join(', ')
}

export function formatMoney(amount: number, currency: string): string {
  return `${new Intl.NumberFormat('de-CH', { maximumFractionDigits: 0 }).format(amount)} ${currency}`
}
