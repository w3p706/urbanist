import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { api } from '@/services/api'
import { exportProjectAsJson, exportTenantAsJson, exportViewAsJson } from '@/utils/projectJsonExport'

describe('projectJsonExport', () => {
  const createdLinks: Array<{ href: string; download: string; clicked: boolean }> = []
  const originalDocument = globalThis.document
  const originalWindow = globalThis.window
  const originalCreateObjectURL = URL.createObjectURL
  const originalRevokeObjectURL = URL.revokeObjectURL

  beforeEach(() => {
    createdLinks.length = 0
    URL.createObjectURL = vi.fn(() => 'blob:mock-url')
    URL.revokeObjectURL = vi.fn()
    vi.stubGlobal('window', {
      setTimeout: vi.fn((fn: () => void) => {
        fn()
        return 0
      }),
    })
    vi.stubGlobal('document', {
      createElement: vi.fn(() => {
        const entry = { href: '', download: '', clicked: false }
        createdLinks.push(entry)
        return {
          set href(val: string) {
            entry.href = val
          },
          get href() {
            return entry.href
          },
          set download(val: string) {
            entry.download = val
          },
          get download() {
            return entry.download
          },
          click: () => {
            entry.clicked = true
          },
        }
      }),
      body: {
        appendChild: vi.fn(),
        removeChild: vi.fn(),
      },
    })
  })

  afterEach(() => {
    vi.restoreAllMocks()
    URL.createObjectURL = originalCreateObjectURL
    URL.revokeObjectURL = originalRevokeObjectURL
    if (originalWindow) {
      vi.stubGlobal('window', originalWindow)
    }
    if (originalDocument) {
      vi.stubGlobal('document', originalDocument)
    } else {
      vi.unstubAllGlobals()
    }
  })

  it('preserves server Content-Disposition filename for view, workspace, and tenant exports', async () => {
    vi.spyOn(api, 'exportViewJson').mockResolvedValue({
      blob: new Blob(['{}'], { type: 'application/json' }),
      filename: 'server-view.view.v1.json',
      skipped: { elements: 0, relationships: 0, views: 0 },
    })
    vi.spyOn(api, 'exportProjectJson').mockResolvedValue({
      blob: new Blob(['{}'], { type: 'application/json' }),
      filename: 'server-ws.v1.json',
      skipped: { elements: 0, relationships: 0, views: 0 },
    })
    vi.spyOn(api, 'exportTenant').mockResolvedValue({
      blob: new Blob(['{}'], { type: 'application/json' }),
      filename: 'mandant-acme.tenant.v1.json',
      skipped: { elements: 0, relationships: 0, views: 0 },
    })

    expect(await exportViewAsJson('p1', 'v1', 'Local Name')).toBe('server-view.view.v1.json')
    expect(await exportProjectAsJson('p1', 'Local WS')).toBe('server-ws.v1.json')
    expect(await exportTenantAsJson('t1', 'Acme')).toBe('mandant-acme.tenant.v1.json')

    expect(createdLinks.map((l) => [l.download, l.clicked])).toEqual([
      ['server-view.view.v1.json', true],
      ['server-ws.v1.json', true],
      ['mandant-acme.tenant.v1.json', true],
    ])
  })

  it('falls back to sanitized filenames when Content-Disposition filename is absent', async () => {
    vi.spyOn(api, 'exportViewJson').mockResolvedValue({
      blob: new Blob(['{}'], { type: 'application/json' }),
      filename: null,
      skipped: { elements: 0, relationships: 0, views: 0 },
    })
    vi.spyOn(api, 'exportTenant').mockResolvedValue({
      blob: new Blob(['{}'], { type: 'application/json' }),
      filename: null,
      skipped: { elements: 0, relationships: 0, views: 0 },
    })

    expect(await exportViewAsJson('p1', 'v1', 'Kern Prozess / 2026')).toBe('Kern-Prozess-_-2026.view.v1.json')
    expect(await exportTenantAsJson('t1', 'Stadtwerke Zürich')).toBe('mandant-Stadtwerke-Zürich.tenant.v1.json')
  })
})
