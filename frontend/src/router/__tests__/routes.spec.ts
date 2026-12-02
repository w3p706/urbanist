import { beforeEach, describe, expect, it, vi } from 'vitest'

vi.mock('vue-router', async (importOriginal) => {
  const actual = await importOriginal<typeof import('vue-router')>()
  return { ...actual, createWebHistory: () => actual.createMemoryHistory() }
})

// The routes only need the view components as identities.
vi.mock('@/views/LoginView.vue', () => ({ default: { render: () => null } }))
vi.mock('@/views/AcceptInviteView.vue', () => ({ default: { render: () => null } }))
vi.mock('@/views/ResetPasswordView.vue', () => ({ default: { render: () => null } }))
vi.mock('@/views/ProjectsView.vue', () => ({ default: { render: () => null } }))
vi.mock('@/views/WorkspaceView.vue', () => ({ default: { render: () => null } }))
vi.mock('@/views/AdminView.vue', () => ({ default: { render: () => null } }))
vi.mock('@/views/ViewExportView.vue', () => ({ default: { render: () => null } }))

vi.mock('@/stores/auth', () => ({
  useAuthStore: () => ({ ensureSession: async () => true, isSuperAdmin: true }),
}))

import router from '@/router'

describe('workspace area routes (BN-10, BN-11)', () => {
  beforeEach(async () => {
    await router.push('/projects')
  })

  it('takes the tab, entityId and filter of the quality area from the URL', async () => {
    await router.push('/projects/p1/quality/consistency?entityId=E1&filter=overdue-reviews')
    const route = router.currentRoute.value
    expect(route.name).toBe('project-quality')
    expect(route.params).toMatchObject({ projectId: 'p1', tab: 'consistency' })
    expect(route.query).toMatchObject({ entityId: 'E1', filter: 'overdue-reviews' })
    expect(route.meta).toMatchObject({ area: 'quality', requires: 'read' })
  })

  it('opens the quality area without a tab (ownership is the default)', async () => {
    await router.push('/projects/p1/quality')
    expect(router.currentRoute.value.name).toBe('project-quality')
    expect(router.currentRoute.value.params.tab).toBeFalsy()
  })

  it('resolves the named route with the same query parameters as the old governance link', () => {
    const resolved = router.resolve({
      name: 'project-quality',
      params: { projectId: 'p1', tab: 'ownership' },
      query: { entityId: 'E1' },
    })
    expect(resolved.fullPath).toBe('/projects/p1/quality/ownership?entityId=E1')
  })

  it('maps every area to its route with the permission it needs', async () => {
    const expected: Array<[string, string, string, string]> = [
      ['/projects/p1', 'workspace', 'model', 'read'],
      ['/projects/p1/model', 'workspace', 'model', 'read'],
      ['/v/abc123', 'view-share', 'model', 'read'],
      ['/projects/p1/portfolio', 'project-portfolio-overview', 'portfolio', 'read'],
      ['/projects/p1/portfolio/applications', 'project-portfolio-applications', 'portfolio', 'read'],
      ['/projects/p1/portfolio/applications/E1', 'project-portfolio-application', 'portfolio', 'read'],
      ['/projects/p1/portfolio/applications/E1/history', 'project-portfolio-application', 'portfolio', 'read'],
      ['/projects/p1/portfolio/technologies', 'project-portfolio-technologies', 'portfolio', 'read'],
      ['/projects/p1/portfolio/technologies/T1', 'project-portfolio-technology', 'portfolio', 'read'],
      ['/projects/p1/transformation', 'project-transformation', 'transformation', 'read'],
      ['/projects/p1/comments', 'project-comments', 'comments', 'comment'],
      ['/projects/p1/settings', 'project-settings', 'settings', 'manage'],
      ['/projects/p1/settings/access', 'project-settings', 'settings', 'manage'],
    ]
    for (const [path, name, area, requires] of expected) {
      await router.push(path)
      const route = router.currentRoute.value
      expect([path, route.name, route.meta.area, route.meta.requires]).toEqual([path, name, area, requires])
    }
  })

  it('rewrites old portfolio links once to the new pages (PF-01, A-02)', async () => {
    await router.push('/projects/p1/portfolio?section=stewardship&missing=1')
    expect(router.currentRoute.value.name).toBe('project-portfolio-applications')
    expect(router.currentRoute.value.query).toEqual({ missing: '1' })

    await router.push('/projects/p1/portfolio?section=stewardship&list=technologies')
    expect(router.currentRoute.value.name).toBe('project-portfolio-technologies')
    expect(router.currentRoute.value.query).toEqual({})
  })

  it('drops the governance route without a redirect', async () => {
    expect(router.hasRoute('project-governance')).toBe(false)
    await router.push('/projects/p1/governance')
    expect(router.currentRoute.value.name).toBe('projects')
  })
})
