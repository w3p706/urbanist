import { createSSRApp, h } from 'vue'
import { createPinia, setActivePinia } from 'pinia'
import { createMemoryHistory, createRouter } from 'vue-router'
import { renderToString } from 'vue/server-renderer'
import { beforeEach, describe, expect, it, vi } from 'vitest'

const storageMock = new Map<string, string>()
Object.defineProperty(globalThis, 'localStorage', {
  value: {
    getItem: (key: string) => storageMock.get(key) ?? null,
    setItem: (key: string, value: string) => {
      storageMock.set(key, value)
    },
    removeItem: (key: string) => {
      storageMock.delete(key)
    },
    clear: () => storageMock.clear(),
  },
  configurable: true,
})

Object.defineProperty(globalThis, 'sessionStorage', {
  value: {
    getItem: () => null,
    setItem: () => undefined,
    removeItem: () => undefined,
    clear: () => undefined,
  },
  configurable: true,
})

vi.mock('@/services/api', () => ({
  ApiError: class ApiError extends Error {},
  api: {
    getProjectShares: vi.fn().mockResolvedValue({ ownerTeamName: 'EA', shares: [] }),
    getPortfolioConfig: vi.fn().mockResolvedValue(null),
  },
}))

vi.mock('@/services/signalr', () => ({
  collaborationClient: {
    connect: vi.fn().mockResolvedValue(undefined),
    disconnect: vi.fn().mockResolvedValue(undefined),
    setActiveView: vi.fn().mockResolvedValue(undefined),
  },
}))

import WorkspaceSettingsArea from '@/components/settings/WorkspaceSettingsArea.vue'
import { useWorkspaceStore } from '@/stores/workspace'
import type { DiagramViewDto, ModelElementDto, ModelRootDto, ProjectSummaryDto, ProjectTeamShareDto } from '@/types/models'

function createTestRouter() {
  return createRouter({
    history: createMemoryHistory(),
    routes: [
      { path: '/projects/:projectId/settings/:tab?', name: 'project-settings', component: { render: () => null } },
      { path: '/projects', name: 'projects', component: { render: () => null } },
    ],
  })
}

function makeProject(overrides: Partial<ProjectSummaryDto> = {}): ProjectSummaryDto {
  return {
    id: 'proj-1',
    teamId: 'team-ea',
    teamName: 'Enterprise Architecture',
    currentUserRole: 'Editor',
    name: 'W3P Infrastruktur',
    description: 'Basismodell',
    createdAt: '2026-12-01T10:00:00Z',
    createdByUserId: 'u1',
    isEmpty: false,
    elementCount: 2,
    viewCount: 1,
    defaultViewId: 'v1',
    canManageProject: true,
    editableTeamIds: [],
    sharedTeamCount: 1,
    ...overrides,
  }
}

async function renderSettings(tab?: string) {
  const router = createTestRouter()
  await router.push(`/projects/proj-1/settings/${tab ?? ''}`)
  await router.isReady()

  const pinia = createPinia()
  setActivePinia(pinia)
  const store = useWorkspaceStore()

  return {
    store,
    render: async () => {
      const app = createSSRApp({
        render: () => h(WorkspaceSettingsArea, { tab }),
      })
      app.use(pinia)
      app.use(router)
      return renderToString(app)
    },
  }
}

function stripSsrMarkers(html: string): string {
  return html.replace(/<!--[\s\S]*?-->/g, '').replace(/\sdata-v-[a-z0-9]+=""/g, '').replace(/\sdata-v-[a-z0-9]+/g, '')
}

describe('WorkspaceSettingsArea.vue (REQ-IA-10)', () => {
  beforeEach(() => {
    storageMock.clear()
    vi.clearAllMocks()
  })

  it('renders <h1> immediately while workspace is still loading (WS-02)', async () => {
    const { render } = await renderSettings('general')
    const html = stripSsrMarkers(await render())

    expect(html).toContain('<h1>Workspace wird geladen …</h1>')
    expect(html).not.toContain('Aktualisieren')
  })

  it('renders Workspace name, Owner-Team badge, live metrics with singular/plural, and counter-free tabs', async () => {
    const { store, render } = await renderSettings('general')
    store.project = makeProject()
    store.modelRoots = [{ id: 'm1', projectId: 'proj-1', name: 'M1', notation: 'ArchiMate', sortOrder: 0 } as ModelRootDto]
    store.elements = [{ id: 'e1' } as ModelElementDto]
    store.views = [{ id: 'v1' } as DiagramViewDto]
    store.teamShares = [{ teamId: 't2', teamName: 'Vertrieb', role: 'Editor', createdAt: '' } as ProjectTeamShareDto]

    const htmlSingular = stripSsrMarkers(await render())
    expect(htmlSingular).toContain('<h1>W3P Infrastruktur</h1>')
    expect(htmlSingular).toContain('title="Owner-Team dieses Workspaces"')
    expect(htmlSingular).toContain('Enterprise Architecture')
    expect(htmlSingular).toContain('1 Modell · 1 Element · 1 View · 1 Freigabe')
    expect(htmlSingular).toContain('<nav class="sub-tabs" aria-label="Workspace-Einstellungen">')
    expect(htmlSingular).toContain('Allgemein')
    expect(htmlSingular).toContain('Zugriff &amp; Abteilungen')
    expect(htmlSingular).not.toContain('Zugriff &amp; Abteilungen (')
    expect(htmlSingular).not.toContain('Aktualisieren')
    expect(htmlSingular).toContain('btn-sm')

    // Plural forms (including 0)
    store.modelRoots = [
      { id: 'm1' } as ModelRootDto,
      { id: 'm2' } as ModelRootDto,
    ]
    store.elements = [{ id: 'e1' } as ModelElementDto, { id: 'e2' } as ModelElementDto, { id: 'e3' } as ModelElementDto]
    store.views = []
    store.teamShares = [
      { teamId: 't2' } as ProjectTeamShareDto,
      { teamId: 't3' } as ProjectTeamShareDto,
    ]
    const htmlPlural = stripSsrMarkers(await render())
    expect(htmlPlural).toContain('2 Modelle · 3 Elemente · 0 Views · 2 Freigaben')
  })

  it('persists the active tab in workspace.areaState.settings.tab and renders data tab cards', async () => {
    const { store, render } = await renderSettings('data')
    store.project = makeProject()
    store.modelRoots = [{ id: 'm1', projectId: 'proj-1', name: 'M1', notation: 'ArchiMate', sortOrder: 0 } as ModelRootDto]
    const html = stripSsrMarkers(await render())

    expect(store.areaState.settings.tab).toBe('data')
    expect(html).toContain('Ein JSON-Import ist nur in einen leeren Workspace möglich.')
    expect(html).toContain('Bestehende behalten &amp; ergänzen')
    expect(html).toContain('Bestehende aktualisieren')
    expect(html).toContain('Strenge Beziehungsprüfung')
    expect(html).toContain('Vorschau prüfen')
    expect(html).toContain('settings-danger')
    expect(html).toContain('Workspace löschen')
    expect(html).toContain('btn-danger-outline btn-sm')
  })

  it('shows format switch (JSON | ArchiMate-XML) on empty workspace and honors ?format=archimate', async () => {
    const router = createTestRouter()
    await router.push('/projects/proj-1/settings/data?format=archimate')
    await router.isReady()

    const pinia = createPinia()
    setActivePinia(pinia)
    const store = useWorkspaceStore()
    store.project = makeProject({ isEmpty: true, elementCount: 0, viewCount: 0 })
    store.modelRoots = []

    const app = createSSRApp({
      render: () => h(WorkspaceSettingsArea, { tab: 'data' }),
    })
    app.use(pinia)
    app.use(router)
    const html = stripSsrMarkers(await renderToString(app))

    expect(html).toContain('Importformat wählen')
    expect(html).toContain('ArchiMate-XML')
    expect(html).toContain('ArchiMate-XML-Import in „W3P Infrastruktur“')
    expect(html).toContain('Vorschau prüfen')
    expect(html).not.toContain('Jetzt importieren')
  })
})
