import { api } from '@/services/api'

function sanitizeFileName(name: string): string {
  const cleaned = name
    .trim()
    .replace(/[<>:"/\\|?*\x00-\x1f]/g, '_')
    .replace(/\s+/g, '-')
    .replace(/-+/g, '-')
    .replace(/^[-_.]+|[-_.]+$/g, '')
  return cleaned || 'ea-model'
}

export function triggerDownload(blob: Blob, filename: string) {
  const url = URL.createObjectURL(blob)
  const link = document.createElement('a')
  link.href = url
  link.download = filename
  document.body.appendChild(link)
  link.click()
  document.body.removeChild(link)
  window.setTimeout(() => URL.revokeObjectURL(url), 1000)
}

export async function exportProjectAsJson(
  projectId: string,
  projectName?: string,
): Promise<string> {
  const { blob, filename } = await api.exportProjectJson(projectId)
  const resolvedName = filename || `${sanitizeFileName(projectName || 'ea-model')}.v1.json`
  triggerDownload(blob, resolvedName)
  return resolvedName
}
