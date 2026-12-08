import { api, type BlobExportResponse } from '@/services/api'
import { sanitizeExportFileName, triggerDownload } from '@/utils/projectJsonExport'

export interface ArchiMateExportOutcome {
  filename: string
  skipped: BlobExportResponse['skipped']
}

export function formatArchiMateSkipHint(skipped: BlobExportResponse['skipped']): string | null {
  const parts: string[] = []
  if (skipped.elements > 0) {
    parts.push(`${skipped.elements} ${skipped.elements === 1 ? 'Element' : 'Elemente'}`)
  }
  if (skipped.relationships > 0) {
    parts.push(`${skipped.relationships} ${skipped.relationships === 1 ? 'Beziehung' : 'Beziehungen'}`)
  }
  if (skipped.views > 0) {
    parts.push(`${skipped.views} ${skipped.views === 1 ? 'View' : 'Views'}`)
  }
  if (parts.length === 0) return null
  return `Nicht-ArchiMate-Inhalte übersprungen: ${parts.join(', ')}.`
}

export function formatArchiMateExportToast(
  subjectLabel: 'View' | 'Workspace' | 'Mandant',
  outcome: ArchiMateExportOutcome,
): string {
  const base = `${subjectLabel} als „${outcome.filename}“ exportiert.`
  const hint = formatArchiMateSkipHint(outcome.skipped)
  return hint ? `${base} ${hint}` : base
}

async function finishArchiMateDownload(
  res: BlobExportResponse,
  fallbackBaseName: string,
): Promise<ArchiMateExportOutcome> {
  const filename = res.filename || `${sanitizeExportFileName(fallbackBaseName)}.archimate.xml`
  triggerDownload(res.blob, filename)
  return { filename, skipped: res.skipped }
}

export async function exportProjectAsArchiMate(
  projectId: string,
  projectName?: string,
): Promise<ArchiMateExportOutcome> {
  const res = await api.exportProjectArchiMate(projectId)
  return finishArchiMateDownload(res, projectName || 'ea-model')
}

export async function exportViewAsArchiMate(
  projectId: string,
  viewId: string,
  viewName?: string,
): Promise<ArchiMateExportOutcome> {
  const res = await api.exportViewArchiMate(projectId, viewId)
  return finishArchiMateDownload(res, viewName || 'view')
}

export async function exportTenantAsArchiMate(
  tenantId: string,
  tenantName?: string,
): Promise<ArchiMateExportOutcome> {
  const res = await api.exportTenantArchiMate(tenantId)
  const fallback = tenantName ? `mandant-${sanitizeExportFileName(tenantName)}` : `mandant-${tenantId}`
  return finishArchiMateDownload(res, fallback)
}
