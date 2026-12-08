import { createSSRApp, h } from 'vue'
import { createPinia, setActivePinia } from 'pinia'
import { renderToString } from 'vue/server-renderer'
import { describe, expect, it, vi } from 'vitest'

vi.mock('@/services/api', () => ({
  ApiError: class ApiError extends Error {},
  api: {
    getTenantTeams: vi.fn().mockResolvedValue([{ id: 't1', name: 'Enterprise Architecture' }]),
    importProjectArchiMate: vi.fn(),
    importTenantArchiMate: vi.fn(),
  },
}))

import ArchiMateImportPanel from '@/components/modals/ArchiMateImportPanel.vue'
import ArchiMateImportSummary from '@/components/modals/ArchiMateImportSummary.vue'
import TenantArchiMateImportModal from '@/components/modals/TenantArchiMateImportModal.vue'
import type { ArchiMateImportResultDto } from '@/types/models'

function stripSsrMarkers(html: string): string {
  return html.replace(/<!--[\s\S]*?-->/g, '').replace(/\sdata-v-[a-z0-9]+=""/g, '').replace(/\sdata-v-[a-z0-9]+/g, '')
}

describe('AMEFF Import UI components (REQ-EX-02)', () => {
  it('renders ArchiMateImportPanel in merge mode with conflict policies and mandatory dry-run button', async () => {
    const pinia = createPinia()
    setActivePinia(pinia)
    const app = createSSRApp({
      render: () =>
        h(ArchiMateImportPanel, {
          projectId: 'p1',
          projectName: 'Core',
          mode: 'merge',
          embedded: true,
        }),
    })
    app.use(pinia)
    const html = stripSsrMarkers(await renderToString(app))

    expect(html).toContain('ArchiMate-XML in „Core“ zusammenführen')
    expect(html).toContain('Bestehende behalten &amp; ergänzen')
    expect(html).toContain('Bestehende aktualisieren')
    expect(html).toContain('Strenge Beziehungsprüfung')
    expect(html).toContain('Vorschau prüfen')
    expect(html).not.toContain('Jetzt importieren')
  })

  it('renders TenantArchiMateImportModal with team dropdown, split/single modes, and dry-run button', async () => {
    const pinia = createPinia()
    setActivePinia(pinia)
    const app = createSSRApp({
      render: () =>
        h(TenantArchiMateImportModal, {
          tenantId: 'ten-1',
          tenantName: 'Stadtwerke',
          teams: [
            {
              id: 't1',
              name: 'Enterprise Architecture',
              description: '',
              createdAt: '2026-12-01T00:00:00Z',
              memberCount: 2,
              projectCount: 1,
              pendingInvitationCount: 0,
            },
          ],
        }),
    })
    app.use(pinia)
    const html = stripSsrMarkers(await renderToString(app))

    expect(html).toContain('ArchiMate-XML in „Stadtwerke“ importieren')
    expect(html).toContain('Enterprise Architecture')
    expect(html).toContain('Automatisch in Workspaces aufteilen')
    expect(html).toContain('Alles in einen neuen Workspace importieren')
    expect(html).toContain('Strenge Beziehungsprüfung')
    expect(html).toContain('Vorschau prüfen')
    expect(html).not.toContain('Jetzt importieren')
  })

  it('renders ArchiMateImportSummary counters and skipped counts in merge mode', async () => {
    const result: ArchiMateImportResultDto = {
      modelRootsImported: 1,
      packagesImported: 2,
      elementsImported: 5,
      relationshipsImported: 3,
      viewsImported: 1,
      nodesImported: 6,
      edgesImported: 3,
      packagesReused: 1,
      elementsMatched: 4,
      elementsUpdated: 2,
      relationshipsMatched: 1,
      viewsUpdated: 1,
      skippedElements: 1,
      skippedRelationships: 2,
      skippedViews: 0,
      skippedNodes: 0,
      skippedEdges: 0,
      dryRun: true,
      warnings: [],
    }
    const app = createSSRApp({
      render: () => h(ArchiMateImportSummary, { result, mode: 'merge', isPreview: true }),
    })
    const html = stripSsrMarkers(await renderToString(app))

    expect(html).toContain('Elemente neu')
    expect(html).toContain('Elemente übernommen')
    expect(html).toContain('Elemente aktualisiert')
    expect(html).toContain('Packages wiederverwendet')
    expect(html).toContain('Übersprungen: 1 Element · 2 Beziehungen')
  })
})
