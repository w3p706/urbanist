import { createSSRApp, h } from 'vue'
import { createMemoryHistory, createRouter } from 'vue-router'
import { renderToString } from 'vue/server-renderer'
import { describe, expect, it } from 'vitest'
import SettingsPageLayout, { type SettingsPageTab } from '@/components/shell/SettingsPageLayout.vue'

function createTestRouter() {
  return createRouter({
    history: createMemoryHistory(),
    routes: [
      { path: '/projects/:projectId/settings/:tab?', name: 'project-settings', component: { render: () => null } },
      { path: '/admin/tenants', name: 'platform-admin-tenants', component: { render: () => null } },
    ],
  })
}

async function renderLayout(
  props: {
    title: string
    subtitle?: string | null
    navLabel: string
    tabs: readonly SettingsPageTab[]
    activeTab: string
    contained?: boolean
  },
  slots: Record<string, () => unknown> = {},
): Promise<string> {
  const router = createTestRouter()
  await router.push('/projects/p1/settings/general')
  await router.isReady()

  const app = createSSRApp({
    render: () => h(SettingsPageLayout, props, slots),
  })
  app.use(router)
  return renderToString(app)
}

function stripSsrMarkers(html: string): string {
  return html.replace(/<!--[\s\S]*?-->/g, '').replace(/\sdata-v-[a-z0-9]+=""/g, '').replace(/\sdata-v-[a-z0-9]+/g, '')
}

describe('SettingsPageLayout.vue (REQ-IA-10 WS-07)', () => {
  const sampleTabs: SettingsPageTab[] = [
    {
      key: 'general',
      label: 'Allgemein',
      to: { name: 'project-settings', params: { projectId: 'p1', tab: 'general' } },
    },
    {
      key: 'access',
      label: 'Zugriff & Abteilungen',
      count: 3,
      to: { name: 'project-settings', params: { projectId: 'p1', tab: 'access' } },
    },
  ]

  it('renders header, slots, rounded sub-tabs with optional counts, and contained wrapper by default', async () => {
    const html = await renderLayout(
      {
        title: 'W3P Infrastruktur',
        subtitle: '2 Modelle · 48 Elemente',
        navLabel: 'Workspace-Einstellungen',
        tabs: sampleTabs,
        activeTab: 'access',
      },
      {
        leading: () => h('div', { class: 'back-link' }, 'Zurück zu Mandanten'),
        badge: () => h('span', { class: 'badge badge-archi' }, 'EA Team'),
        actions: () => h('button', { type: 'button' }, 'Aktualisieren'),
        default: () => h('section', { class: 'content-card' }, 'Inhalt'),
      },
    )

    const clean = stripSsrMarkers(html)
    expect(clean).toContain('settings-scroll')
    expect(clean).toContain('settings-container')
    expect(clean).toContain('Zurück zu Mandanten')
    expect(clean).toContain('<h1>W3P Infrastruktur</h1>')
    expect(clean).toContain('EA Team')
    expect(clean).toContain('2 Modelle · 48 Elemente')
    expect(clean).toContain('Aktualisieren')
    expect(clean).toContain('<nav class="sub-tabs" aria-label="Workspace-Einstellungen">')
    expect(clean).toContain('href="/projects/p1/settings/general"')
    expect(clean).toContain('href="/projects/p1/settings/access"')
    expect(clean).toContain('Allgemein')
    expect(clean).toContain('Zugriff &amp; Abteilungen (3)')
    expect(clean).toContain('aria-current="page"')
    expect(clean).toContain('Inhalt')
  })

  it('omits scroll/1220px container when contained is false (admin drill-down mode)', async () => {
    const html = await renderLayout({
      title: 'Kleinbild Verlag',
      navLabel: 'Mandanten-Einstellungen',
      tabs: sampleTabs,
      activeTab: 'general',
      contained: false,
    })

    expect(html).toContain('settings-bare')
    expect(html).not.toContain('settings-scroll')
    expect(html).not.toContain('settings-container')
  })

  it('hides nav when tabs list is empty', async () => {
    const html = await renderLayout({
      title: 'Workspace wird geladen …',
      navLabel: 'Workspace-Einstellungen',
      tabs: [],
      activeTab: 'general',
    })

    const clean = stripSsrMarkers(html)
    expect(clean).toContain('<h1>Workspace wird geladen …</h1>')
    expect(clean).not.toContain('sub-tabs')
  })
})
