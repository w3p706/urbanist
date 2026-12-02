import type { DashboardWorkspaceHealthDto, TenantDashboardDto } from '@/types/models'
import { CATEGORY_LABELS, SEVERITY_LABELS, TIME_META, TRAFFIC_LIGHT_LABELS, describeScope } from '@/utils/dashboardLabels'
import { sanitizeFileName, triggerDownload } from '@/utils/portfolioExport'

function field(value: string | number | null | undefined): string {
  if (value === null || value === undefined) return ''
  const text = String(value)
  return /[;"\n\r]/.test(text) ? `"${text.replace(/"/g, '""')}"` : text
}

function line(cells: Array<string | number | null | undefined>): string {
  return cells.map(field).join(';')
}

function localStamp(iso: string): string {
  const d = new Date(iso)
  return Number.isNaN(d.getTime())
    ? iso
    : `${d.toLocaleDateString('de-CH')} ${d.toLocaleTimeString('de-CH', { hour: '2-digit', minute: '2-digit' })}`
}

const LIGHT = (v: DashboardWorkspaceHealthDto['portfolio']) => TRAFFIC_LIGHT_LABELS[v]

/**
 * CSV of the tenant overview (separator `;`, UTF-8 with BOM like the other exports): header with date and scope, one
 * line per workspace with the traffic lights, the costs per currency and all findings with their workspace.
 */
export function buildDashboardCsv(dashboard: TenantDashboardDto): string {
  const rows: string[] = []
  rows.push(line(['Mandanten-Übersicht']))
  rows.push(line(['Stand', localStamp(dashboard.generatedAt)]))
  rows.push(line(['Bereich', describeScope(dashboard.filter, dashboard)]))
  rows.push(line(['Basierend auf', `${dashboard.workspaceCount} Workspaces`]))
  rows.push('')

  rows.push(line(['Workspaces']))
  rows.push(
    line([
      'Workspace', 'Team', 'Applikationen', 'Entitäten', 'Ø Qualität', 'Portfolio', 'Transformation', 'Risiken',
      'Qualität', 'Kritische Befunde', 'Warnungen',
    ]),
  )
  for (const w of dashboard.workspaceHealth) {
    rows.push(
      line([
        w.name, w.teamName, w.applicationCount, w.entityCount, w.averageQuality,
        LIGHT(w.portfolio), LIGHT(w.transformation), LIGHT(w.risk), LIGHT(w.governance), w.errors, w.warnings,
      ]),
    )
  }
  rows.push('')

  rows.push(line(['Betriebskosten pro Jahr (je Währung, nicht umgerechnet)']))
  rows.push(line(['Währung', 'Gesamt', 'Im Risiko', 'Applikationen mit Kosten']))
  for (const c of dashboard.portfolio.costs) {
    rows.push(line([c.currencyCode, Math.round(c.totalCost), Math.round(c.costAtRisk), c.applicationsWithCost]))
  }
  rows.push('')

  const t = dashboard.portfolio.time
  rows.push(line(['Handlungsempfehlungen']))
  rows.push(line(['Empfehlung', 'Anzahl']))
  for (const [key, count] of [
    ['Invest', t.invest], ['Migrate', t.migrate], ['Sustain', t.sustain], ['Retire', t.retire], ['Unclassified', t.unclassified],
  ] as const) {
    rows.push(line([TIME_META[key].label, count]))
  }
  rows.push('')

  rows.push(line(['Befunde']))
  rows.push(line(['Schweregrad', 'Kategorie', 'Workspace', 'Element', 'Code', 'Befund']))
  for (const f of dashboard.findings) {
    rows.push(
      line([SEVERITY_LABELS[f.severity], CATEGORY_LABELS[f.category], f.projectName, f.elementTitle, f.code, f.message]),
    )
  }
  return '﻿' + rows.join('\r\n')
}

export function dashboardCsvFileName(dashboard: TenantDashboardDto, now: Date = new Date()): string {
  const day = now.toISOString().slice(0, 10)
  const scope = sanitizeFileName(describeScope(dashboard.filter, dashboard).replace(/[;,]/g, ' ')).replace(/-+/g, '-')
  return `mandanten-uebersicht-${scope}-${day}.csv`
}

export function downloadDashboardCsv(dashboard: TenantDashboardDto): string {
  const filename = dashboardCsvFileName(dashboard)
  triggerDownload(new Blob([buildDashboardCsv(dashboard)], { type: 'text/csv;charset=utf-8' }), filename)
  return filename
}

/** "Als PDF speichern": the print stylesheet of the dashboard does the layout (A4 landscape, no controls). */
export function printDashboard(): void {
  window.print()
}
