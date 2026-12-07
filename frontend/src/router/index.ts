import { createRouter, createWebHistory } from 'vue-router'
import { useAuthStore } from '@/stores/auth'
import { isSafeRedirectPath } from '@/utils/viewShare'
import {
  PORTFOLIO_ROUTE_NAMES,
  detailTabRedirect,
  isPortfolioDetailRoute,
  portfolioBaseRedirect,
} from '@/utils/portfolioRoutes'
import LoginView from '@/views/LoginView.vue'
import AcceptInviteView from '@/views/AcceptInviteView.vue'
import ResetPasswordView from '@/views/ResetPasswordView.vue'
import ProjectsView from '@/views/ProjectsView.vue'
import WorkspaceView from '@/views/WorkspaceView.vue'
import AdminView from '@/views/AdminView.vue'
import ViewExportView from '@/views/ViewExportView.vue'

const router = createRouter({
  history: createWebHistory(),
  routes: [
    {
      path: '/login',
      name: 'login',
      component: LoginView,
      meta: { public: true },
    },
    {
      path: '/accept-invite',
      name: 'accept-invite',
      component: AcceptInviteView,
      meta: { public: true },
    },
    {
      path: '/reset-password',
      name: 'reset-password',
      component: ResetPasswordView,
      meta: { public: true },
    },
    {
      path: '/projects',
      name: 'projects',
      component: ProjectsView,
    },
    // Workspace studio: every area has its own route (REQ-IA-03 BN-10). All of them render WorkspaceView, which resolves
    // the active area from `meta.area` and checks `meta.requires` against the loaded workspace.
    {
      path: '/projects/:projectId',
      alias: '/projects/:projectId/model',
      name: 'workspace',
      component: WorkspaceView,
      props: true,
      meta: { area: 'model', requires: 'read' },
    },
    {
      path: '/v/:shortCode',
      name: 'view-share',
      component: WorkspaceView,
      props: true,
      meta: { area: 'model', requires: 'read' },
    },
    // Area "Portfolio" (REQ-IA-08 PF-01, PF-40): the base route redirects to the overview (old `?section=…` links to the
    // page they stood for); lists and detail pages have their own routes. All render WorkspaceView.
    {
      path: '/projects/:projectId/portfolio',
      name: PORTFOLIO_ROUTE_NAMES.base,
      redirect: (to) => portfolioBaseRedirect(to),
    },
    {
      path: '/projects/:projectId/portfolio/overview',
      name: PORTFOLIO_ROUTE_NAMES.overview,
      component: WorkspaceView,
      props: true,
      meta: { area: 'portfolio', requires: 'read' },
    },
    {
      path: '/projects/:projectId/portfolio/capabilities',
      name: PORTFOLIO_ROUTE_NAMES.capabilities,
      component: WorkspaceView,
      props: true,
      meta: { area: 'portfolio', requires: 'read' },
    },
    {
      path: '/projects/:projectId/portfolio/capabilities/:elementId/:tab?',
      name: PORTFOLIO_ROUTE_NAMES.capability,
      component: WorkspaceView,
      props: true,
      meta: { area: 'portfolio', requires: 'read' },
    },
    {
      path: '/projects/:projectId/portfolio/applications',
      name: PORTFOLIO_ROUTE_NAMES.applications,
      component: WorkspaceView,
      props: true,
      meta: { area: 'portfolio', requires: 'read' },
    },
    {
      path: '/projects/:projectId/portfolio/applications/:elementId/:tab?',
      name: PORTFOLIO_ROUTE_NAMES.application,
      component: WorkspaceView,
      props: true,
      meta: { area: 'portfolio', requires: 'read' },
    },
    {
      path: '/projects/:projectId/portfolio/technologies',
      name: PORTFOLIO_ROUTE_NAMES.technologies,
      component: WorkspaceView,
      props: true,
      meta: { area: 'portfolio', requires: 'read' },
    },
    {
      path: '/projects/:projectId/portfolio/technologies/:elementId/:tab?',
      name: PORTFOLIO_ROUTE_NAMES.technology,
      component: WorkspaceView,
      props: true,
      meta: { area: 'portfolio', requires: 'read' },
    },
    {
      path: '/projects/:projectId/portfolio/data',
      name: PORTFOLIO_ROUTE_NAMES.data,
      component: WorkspaceView,
      props: true,
      meta: { area: 'portfolio', requires: 'read' },
    },
    {
      path: '/projects/:projectId/portfolio/data/:elementId/:tab?',
      name: PORTFOLIO_ROUTE_NAMES.dataObject,
      component: WorkspaceView,
      props: true,
      meta: { area: 'portfolio', requires: 'read' },
    },
    {
      path: '/projects/:projectId/transformation/:tab?',
      name: 'project-transformation',
      component: WorkspaceView,
      props: true,
      meta: { area: 'transformation', requires: 'read' },
    },
    {
      path: '/projects/:projectId/quality/:tab?',
      name: 'project-quality',
      component: WorkspaceView,
      props: true,
      meta: { area: 'quality', requires: 'read' },
    },
    {
      path: '/projects/:projectId/comments',
      name: 'project-comments',
      component: WorkspaceView,
      props: true,
      meta: { area: 'comments', requires: 'comment' },
    },
    {
      path: '/projects/:projectId/settings/:tab?',
      name: 'project-settings',
      component: WorkspaceView,
      props: true,
      meta: { area: 'settings', requires: 'manage' },
    },
    {
      path: '/export/view/:token?',
      name: 'view-export',
      component: ViewExportView,
      props: true,
      meta: { public: true },
    },
    {
      path: '/admin',
      name: 'admin',
      component: AdminView,
      meta: { requiresSuperAdmin: true },
    },
    {
      path: '/',
      redirect: '/projects',
    },
    {
      path: '/:pathMatch(.*)*',
      redirect: '/projects',
    },
  ],
})

router.beforeEach(async (to) => {
  const auth = useAuthStore()
  const ok = await auth.ensureSession()

  if (to.meta.public) {
    if (ok && to.name === 'login') {
      return isSafeRedirectPath(to.query.redirect) ? to.query.redirect : { name: 'projects' }
    }
    return true
  }

  if (!ok) {
    return { name: 'login', query: { redirect: to.fullPath } }
  }

  // Old detail links (`…/applications/<id>/scores`, `…/data/<id>/compliance` …) lead to the new tab ids
  if (isPortfolioDetailRoute(to.name)) {
    const redirect = detailTabRedirect(to.params.tab)
    if (redirect !== undefined) {
      const { tab: _legacyTab, ...params } = to.params
      return {
        name: to.name as string,
        params: redirect ? { ...params, tab: redirect } : params,
        query: to.query,
        replace: true,
      }
    }
  }

  if (to.meta.requiresSuperAdmin && !auth.isSuperAdmin) {
    const { api } = await import('@/services/api')
    const tenants = await api.getTenants()
    if (!tenants.some(t => t.id === sessionStorage.getItem('ea_active_tenant_id') && t.isTenantAdmin)) return { name: 'projects' }
  }

  return true
})

export default router
