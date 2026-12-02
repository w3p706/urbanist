<script setup lang="ts">
import { computed, defineAsyncComponent, nextTick, onBeforeUnmount, onMounted, ref, toRef, watch } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import { useAuthStore } from '@/stores/auth'
import { useWorkspaceStore } from '@/stores/workspace'
import { useToastStore } from '@/stores/toast'
import {
  isTechnologyElementType,
  type CommentTargetType,
  type EdgeHandleId,
} from '@/types/models'
import GlobalBar from '@/components/shell/GlobalBar.vue'
import WorkspaceAreaRail from '@/components/shell/WorkspaceAreaRail.vue'
import CatalogDialog from '@/components/CatalogDialog.vue'
import ProjectTree from '@/components/ProjectTree.vue'
import DiagramCanvas from '@/components/DiagramCanvas.vue'
import ElementInspector from '@/components/ElementInspector.vue'
import CreateModelRootModal from '@/components/modals/CreateModelRootModal.vue'
import CreatePackageModal from '@/components/modals/CreatePackageModal.vue'
import CreateViewModal from '@/components/modals/CreateViewModal.vue'
import CreateElementModal from '@/components/modals/CreateElementModal.vue'
import PlaceExistingElementModal from '@/components/modals/PlaceExistingElementModal.vue'
import CreateRelationshipModal from '@/components/modals/CreateRelationshipModal.vue'
import QuickSearchModal from '@/components/modals/QuickSearchModal.vue'
import McpTokensModal from '@/components/modals/McpTokensModal.vue'
import { useWorkspaceNavigation } from '@/composables/useWorkspaceNavigation'
import { useDisconnectedNotice } from '@/composables/useDisconnectedNotice'
import {
  applicationDetailLocation,
  isPortfolioDetailRoute,
  isPortfolioRouteName,
  mapLegacyAssessmentTab,
  technologyDetailLocation,
} from '@/utils/portfolioRoutes'
import {
  AREA_NO_PERMISSION_MESSAGE,
  areaForShortcut,
  areaLabel,
  canAccessArea,
  isFeatureEnabled,
  resolveArea,
  visibleAreas,
  areaDefinition,
  type WorkspaceArea,
} from '@/utils/workspaceAreas'

// The areas are loaded when they are opened for the first time (REQ-IA-03 NF-04); the model is the default and stays
// part of the main bundle of the studio.
const PortfolioWorkspace = defineAsyncComponent(() => import('@/components/portfolio/PortfolioWorkspace.vue'))
const QualityArea = defineAsyncComponent(() => import('@/components/quality/QualityArea.vue'))
const TransformationArea = defineAsyncComponent(
  () => import('@/components/transformation/TransformationArea.vue'),
)
const CommentsArea = defineAsyncComponent(() => import('@/components/comments/CommentsArea.vue'))
const WorkspaceSettingsArea = defineAsyncComponent(
  () => import('@/components/settings/WorkspaceSettingsArea.vue'),
)

const props = defineProps<{
  projectId?: string
  shortCode?: string
  /** Tab of the areas "Transformation", "Qualität" and "Einstellungen" (route parameter). */
  tab?: string
}>()

const route = useRoute()
const router = useRouter()
const auth = useAuthStore()
const workspace = useWorkspaceStore()
const toast = useToastStore()

// Modal state
const showCreateModelRoot = ref(false)
const createPackageCtx = ref<{ modelRootId: string; parentPackageId?: string | null } | null>(null)
const createViewCtx = ref<{ packageId?: string | null } | null>(null)
const createElementCtx = ref<{ placeInActiveView: boolean; defaultPackageId?: string | null } | null>(
  null,
)
const showPlaceExisting = ref(false)
const createRelationshipCtx = ref<{
  sourceElementId?: string
  targetElementId?: string
  viewId?: string
  sourceNodeId?: string
  targetNodeId?: string
  sourceHandle?: EdgeHandleId
  targetHandle?: EdgeHandleId
  lockEndpoints?: boolean
} | null>(null)
const catalogMode = ref<'catalog' | 'place' | 'publication' | null>(null)
const showQuickSearch = ref(false)
const showMcpModal = ref(false)
type LegacyAssessTab = 'scores' | 'recommendation' | 'metadata' | 'exceptions' | 'history'

const { openArea, openModel } = useWorkspaceNavigation()

// Without a live connection changes are not synchronized: after a short delay the workspace fades behind an overlay
// until the person reconnects (the button in the global bar does the same).
const { showNotice: showDisconnectNotice } = useDisconnectedNotice(toRef(workspace, 'connectionStatus'))
const showDisconnectOverlay = computed(
  () =>
    showDisconnectNotice.value &&
    (workspace.connectionStatus === 'disconnected' || workspace.reconnecting),
)

/** Active area from `route.meta.area` (REQ-IA-03 BN-10). */
const activeArea = computed<WorkspaceArea>(() => resolveArea(route.meta))
const isModelArea = computed(() => activeArea.value === 'model')
const isPortfolioArea = computed(() => activeArea.value === 'portfolio')
const isPortfolioDetail = computed(() => isPortfolioArea.value && isPortfolioDetailRoute(route.name))
const isTransformationArea = computed(() => activeArea.value === 'transformation')

// The selection of the model and of the portfolio are kept apart (REQ-IA-08 PF-45): the context panel of the portfolio
// never shows a view or element the person selected in the model, and the model gets its selection back.
interface SelectionSnapshot {
  elementId: string | null
  nodeId: string | null
  edgeId: string | null
  relationshipId: string | null
}
let modelSelection: SelectionSnapshot | null = null
let skipModelSelectionRestore = false

function captureSelection(): SelectionSnapshot {
  return {
    elementId: workspace.selectedElementId,
    nodeId: workspace.selectedNodeId,
    edgeId: workspace.selectedEdgeId,
    relationshipId: workspace.selectedRelationshipId,
  }
}

function restoreSelection(snapshot: SelectionSnapshot | null) {
  if (!snapshot || (!snapshot.elementId && !snapshot.edgeId && !snapshot.relationshipId)) {
    workspace.clearSelection()
  } else if (snapshot.elementId) {
    workspace.selectElement(snapshot.elementId, snapshot.nodeId)
  } else if (snapshot.edgeId) {
    workspace.selectEdge(snapshot.edgeId)
  } else if (snapshot.relationshipId) {
    workspace.selectRelationship(snapshot.relationshipId)
  }
}

// Transformation does the same (REQ-IA-06 TR-03): its context panel shows what was selected there, never the model's.
const hasOwnSelection = (area: WorkspaceArea) => area === 'portfolio' || area === 'transformation'

watch(activeArea, (area, previous) => {
  if (!previous) return
  if (hasOwnSelection(area) && !hasOwnSelection(previous)) {
    modelSelection = captureSelection()
    workspace.clearSelection()
  } else if (hasOwnSelection(area) && hasOwnSelection(previous)) {
    // Between portfolio and transformation the selection stays: it is the same kind of context
  } else if (hasOwnSelection(previous) && !hasOwnSelection(area)) {
    if (area === 'model' && !skipModelSelectionRestore) restoreSelection(modelSelection)
    modelSelection = null
    skipModelSelectionRestore = false
  }
})

// Work area of the studio: the context panel becomes an overlay below 960 px (PF-52)
const studioBody = ref<HTMLElement | null>(null)
const studioWidth = ref(0)
const RAIL_WIDTH = 56
const compactWorkArea = computed(() => studioWidth.value > 0 && studioWidth.value - RAIL_WIDTH < 960)
let studioObserver: ResizeObserver | null = null
watch(studioBody, (el, _prev, onCleanup) => {
  if (!el || typeof ResizeObserver === 'undefined') return
  studioWidth.value = el.clientWidth
  studioObserver = new ResizeObserver((entries) => {
    const width = entries[0]?.contentRect.width
    if (typeof width === 'number') studioWidth.value = Math.round(width)
  })
  studioObserver.observe(el)
  onCleanup(() => studioObserver?.disconnect())
})

const areaPermissions = computed(() => ({
  canComment: workspace.canComment,
  canManageProject: workspace.canManageProject,
}))
const railAreas = computed(() => visibleAreas(areaPermissions.value))

const governanceFocusEntityId = computed(() =>
  activeArea.value === 'quality' && typeof route.query.entityId === 'string' ? route.query.entityId : null,
)

/** Switches to the area "Modell" and reopens the last active view (BN-12). */
function switchToModel() {
  openModel()
}

/** The portfolio detail of an application is a page of its own (REQ-IA-08 PF-40), no dialog beside the list. */
async function openApplicationDetail(payload: { elementId: string; tab?: LegacyAssessTab }) {
  if (!workspace.project) return
  try {
    await workspace.ensurePortfolioLoaded()
    workspace.selectElement(payload.elementId, null)
    await router.push(
      applicationDetailLocation(workspace.project.id, payload.elementId, mapLegacyAssessmentTab(payload.tab)),
    )
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Applikationsportfolio konnte nicht geladen werden.')
  }
}

async function openTechnologyDetail(elementId: string) {
  if (!workspace.project) return
  try {
    await workspace.ensurePortfolioLoaded()
    workspace.selectElement(elementId, null)
    await router.push(technologyDetailLocation(workspace.project.id, elementId))
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Technologiedaten konnten nicht geladen werden.')
  }
}

async function openImpactAnalysisForElement(elementId: string) {
  if (!workspace.project) return
  if (!isPortfolioArea.value) {
    const elViews = workspace.getViewsForElement(elementId)
    if (elViews.length > 0) {
      const targetView =
        (workspace.activeViewId ? elViews.find((v) => v.id === workspace.activeViewId) : undefined) ??
        elViews[0]
      await workspace.jumpToElementInView(targetView.id, elementId)
    } else {
      workspace.selectElement(elementId, null)
    }
  } else {
    workspace.selectElement(elementId, null)
  }
  workspace.openAnalysisPanel('impact', elementId)
  try {
    await workspace.runImpactAnalysis({ elementId, direction: 'downstream' })
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Auswirkung konnte nicht geladen werden.')
  }
}

async function showEntityInDiagram(payload: { entityKind: 'Element' | 'View'; entityId: string }) {
  // The element chosen here is carried into the model, the selection of the model is not restored (PF-45)
  skipModelSelectionRestore = true
  if (payload.entityKind === 'View') {
    workspace.selectElement(null, null)
    await workspace.setActiveView(payload.entityId)
    switchToModel()
    return
  }
  const elViews = workspace.getViewsForElement(payload.entityId)
  if (elViews.length === 0) {
    workspace.selectElement(payload.entityId, null)
    toast.info('Dieses Element ist noch in keiner View platziert.')
    return
  }
  const targetView =
    (workspace.activeViewId ? elViews.find((v) => v.id === workspace.activeViewId) : undefined) ?? elViews[0]
  await workspace.jumpToElementInView(targetView.id, payload.entityId)
}

/**
 * Opens an implementation event (or deliverable) in the model (REQ-IA-06 TR-42): the element is selected and, for the
 * event, the section "Synchronisationspunkt" of the inspector is shown.
 */
async function openInModel(payload: { elementId: string; section: boolean }) {
  skipModelSelectionRestore = true
  const views = workspace.getViewsForElement(payload.elementId)
  if (views.length > 0) {
    const target =
      (workspace.activeViewId ? views.find((v) => v.id === workspace.activeViewId) : undefined) ?? views[0]
    await workspace.jumpToElementInView(target.id, payload.elementId)
  } else {
    workspace.selectElement(payload.elementId, null)
    switchToModel()
  }
  if (!payload.section) return
  await nextTick()
  window.setTimeout(() => {
    document.getElementById('synchronization-point-section')?.scrollIntoView({ block: 'nearest', behavior: 'smooth' })
  }, 200)
}

function openPortfolioForElement(elementId: string) {
  workspace.selectElement(elementId, null)
  if (!workspace.project) return
  const el = workspace.elementById.get(elementId)
  if (isTechnologyElementType(el?.elementType)) void openTechnologyDetail(elementId)
  else void openApplicationDetail({ elementId })
}

function handleGlobalKeydown(event: KeyboardEvent) {
  if (!workspace.project) return

  // `⌥1` … `⌥6` switch the area (BN-06); not while typing, hidden areas ignore their shortcut.
  const shortcutArea = areaForShortcut(event, railAreas.value)
  if (shortcutArea) {
    event.preventDefault()
    if (shortcutArea !== activeArea.value) void openArea(shortcutArea, areaTab(shortcutArea))
    return
  }

  const isMetaOrCtrl = event.metaKey || event.ctrlKey
  if (!isMetaOrCtrl || event.altKey) return

  const isK = event.key.toLowerCase() === 'k'
  const isSpace = event.code === 'Space' || event.key === ' '
  if (isK || isSpace) {
    event.preventDefault()
    showQuickSearch.value = !showQuickSearch.value
  }
}

function openAiChatFromUi(prefill?: string) {
  workspace.openAiChat(prefill)
}

function openAiRegenerate() {
  const staged = workspace.stagedAiDraft
  const hint = staged
    ? `Bitte passe den aktuellen View-Entwurf „${staged.draft.proposedViewName}“ an: `
    : ''
  workspace.openAiChat(hint)
}

let routeInitSeq = 0

async function initWorkspaceFromRoute() {
  const seq = ++routeInitSeq
  try {
    if (props.shortCode) {
      await workspace.loadProjectByViewCode(props.shortCode)
    } else if (props.projectId) {
      if (workspace.project?.id !== props.projectId) {
        await workspace.loadProject(props.projectId)
      }
    }

    // Support direct deep-links into portfolio element selection & dialog
    if (seq === routeInitSeq && isPortfolioRouteName(route.name)) {
      await applyPortfolioDeepLinkFromQuery()
    }

    // Deep links from digest e-mails and from the inbox (comment thread, element)
    if (seq === routeInitSeq) {
      await applyInboxDeepLink()
    }
  } catch (err) {
    if (seq !== routeInitSeq) return
    toast.error(err instanceof Error ? err.message : 'Workspace konnte nicht geladen werden.')
  }
}

/**
 * Opens what an e-mail digest or an inbox entry points to: a comment thread (`commentTargetType`/`commentTargetId`)
 * or an element (`elementId`, e.g. an implementation event with its synchronization point). The one-shot query
 * parameters are consumed afterwards so that clicking the same entry again works.
 */
async function applyInboxDeepLink() {
  if (!workspace.project || workspace.loading) return
  // Navigating from another workspace: wait until the target workspace is loaded, otherwise the one-shot
  // parameters would be consumed while the previous workspace is still shown.
  if (props.projectId && workspace.project.id !== props.projectId) return
  const query = route.query
  const rawType = typeof query.commentTargetType === 'string' ? query.commentTargetType : null
  const rawId = typeof query.commentTargetId === 'string' ? query.commentTargetId : null
  const commentTarget =
    rawId && (rawType === 'View' || rawType === 'Element' || rawType === 'Relationship')
      ? { type: rawType as CommentTargetType, id: rawId }
      : null
  const elementId =
    !isPortfolioArea.value && typeof query.elementId === 'string' ? query.elementId : null
  // Drill-down of the tenant overview: `?elementId=…&open=impact` opens the impact analysis of the element.
  const openImpact = query.open === 'impact'
  if (!commentTarget && !elementId) return

  const nextQuery = { ...query }
  delete nextQuery.commentTargetType
  delete nextQuery.commentTargetId
  if (elementId) {
    delete nextQuery.elementId
    delete nextQuery.open
  }

  if (commentTarget && workspace.canComment) {
    await workspace.openCommentsForTarget(commentTarget.type, commentTarget.id)
  }

  if (elementId && workspace.elementById.has(elementId)) {
    const views = workspace.getViewsForElement(elementId)
    if (views.length > 0) {
      const target =
        (workspace.activeViewId ? views.find((v) => v.id === workspace.activeViewId) : undefined) ?? views[0]
      await workspace.jumpToElementInView(target.id, elementId)
    } else {
      workspace.selectElement(elementId, null)
    }
    await nextTick()
    if (openImpact) {
      await openImpactAnalysisForElement(elementId)
    } else {
      document.getElementById('synchronization-point-section')?.scrollIntoView({ block: 'nearest' })
    }
  }

  void router.replace({ query: nextQuery })
}

onMounted(() => {
  window.addEventListener('keydown', handleGlobalKeydown)
  void initWorkspaceFromRoute()
  enforceAreaAccess()
})

/**
 * Old deep links (digest e-mails, bookmarks): `?elementId=…&open=1&tab=…` leads to the detail page, `?elementId=…` alone
 * selects the element for the context panel (REQ-IA-08 PF-01).
 */
async function applyPortfolioDeepLinkFromQuery() {
  if (!isPortfolioRouteName(route.name) || isPortfolioDetailRoute(route.name)) return
  const targetElId = typeof route.query.elementId === 'string' ? route.query.elementId : null
  if (!targetElId) return
  const el = workspace.elementById.get(targetElId)
  if (!el || !workspace.project) return
  workspace.selectElement(targetElId, null)
  if (route.query.open === '1' || route.query.open === 'true') {
    const tabParam = typeof route.query.tab === 'string' ? route.query.tab : undefined
    if (el.elementType === 'ArchiMate_ApplicationComponent') {
      await workspace.ensurePortfolioLoaded().catch(() => {})
      void router.replace(
        applicationDetailLocation(workspace.project.id, targetElId, mapLegacyAssessmentTab(tabParam ?? 'metadata')),
      )
      return
    }
    if (isTechnologyElementType(el.elementType)) {
      await workspace.ensurePortfolioLoaded().catch(() => {})
      void router.replace(technologyDetailLocation(workspace.project.id, targetElId))
      return
    }
    // Consume the one-shot `open` trigger so that it does not fire again on query updates
    const nextQuery = { ...route.query }
    delete nextQuery.open
    delete nextQuery.tab
    void router.replace({ query: nextQuery })
  }
}

watch(
  () => [route.name, route.query.elementId, route.query.open, route.query.tab] as const,
  ([name]) => {
    if (isPortfolioRouteName(name) && workspace.project && !workspace.loading) {
      void applyPortfolioDeepLinkFromQuery()
    }
  },
)

watch(
  () => [route.query.commentTargetType, route.query.commentTargetId, route.query.elementId] as const,
  () => {
    void applyInboxDeepLink()
  },
)

watch(
  () => workspace.elementFocus,
  (focus) => {
    if (focus && !isModelArea.value) {
      skipModelSelectionRestore = true
      switchToModel()
    }
  },
)

/** Last selected tab of the areas that have tabs (BN-13), used by the rail links and `⌥n`. */
const railTabs = computed(() => ({
  transformation: workspace.areaState.transformation.tab,
  quality: workspace.areaState.quality.tab,
  portfolio: workspace.areaState.portfolio.lastSubpage,
}))

function areaTab(area: WorkspaceArea): { tab?: string | null } {
  return { tab: railTabs.value[area as keyof typeof railTabs.value] ?? null }
}

/**
 * Rights of the active area (BN-14 / BN-15): a direct link to an area the person may not use, or losing the right while
 * the area is open (`ProjectAccessChanged`), leads back to the model with a hint. Runs once the workspace is loaded.
 */
function enforceAreaAccess() {
  const project = workspace.project
  if (!project || workspace.loading || workspace.error) return
  // Navigating from another workspace: wait until the target workspace is loaded.
  if (props.projectId && project.id !== props.projectId) return
  const area = activeArea.value
  if (area === 'model') return
  const def = areaDefinition(area)
  if (def.featureFlag && !isFeatureEnabled(def.featureFlag)) {
    switchToModel()
    return
  }
  if (!canAccessArea(area, areaPermissions.value)) {
    toast.error(AREA_NO_PERMISSION_MESSAGE)
    switchToModel()
  }
}

watch(
  () => [
    activeArea.value,
    workspace.project?.id ?? null,
    workspace.loading,
    workspace.error,
    workspace.canComment,
    workspace.canManageProject,
  ],
  enforceAreaAccess,
  { flush: 'post' },
)

// NF-03: after switching the area the focus moves to its heading so that screen readers announce it.
const areaHeading = ref<HTMLElement | null>(null)
watch(activeArea, async (_area, previous) => {
  if (!previous) return
  await nextTick()
  areaHeading.value?.focus({ preventScroll: true })
})

watch(
  () => [props.projectId, props.shortCode] as const,
  ([newProjectId, newShortCode], [oldProjectId, oldShortCode]) => {
    if (newProjectId !== oldProjectId || newShortCode !== oldShortCode) {
      void initWorkspaceFromRoute()
    }
  },
)

watch(
  () => [
    workspace.loading,
    workspace.error,
    workspace.project?.id ?? null,
    workspace.hasStagedAiDraft,
    workspace.activeView?.id ?? null,
    workspace.activeView?.shortCode ?? null,
    !isModelArea.value,
  ] as const,
  ([isLoading, err, loadedProjectId, isStaged, activeViewId, activeShortCode, inOtherMode]) => {
    if (isLoading || err || !loadedProjectId || isStaged || inOtherMode) return
    if (activeViewId && activeShortCode) {
      const currentCode =
        typeof route.params.shortCode === 'string' ? route.params.shortCode.toLowerCase() : ''
      if (route.name !== 'view-share' || currentCode !== activeShortCode.toLowerCase()) {
        void router.replace({ name: 'view-share', params: { shortCode: activeShortCode } })
      }
    } else if (!activeViewId) {
      if (route.name !== 'workspace' || route.params.projectId !== loadedProjectId) {
        void router.replace({ name: 'workspace', params: { projectId: loadedProjectId } })
      }
    }
  },
)

watch(
  () => workspace.accessRevoked,
  async (revoked) => {
    if (revoked) {
      toast.error('Dein Zugriff auf dieses Team-Workspace wurde entzogen.')
      await workspace.unloadProject()
      await auth.refreshMe().catch(() => {})
      await router.push({ name: 'projects' })
    }
  },
)

onBeforeUnmount(() => {
  window.removeEventListener('keydown', handleGlobalKeydown)
  void workspace.unloadProject()
})

async function goBackToProjects() {
  await workspace.unloadProject()
  await router.push({ name: 'projects' })
}
</script>

<template>
  <div class="workspace-shell">
    <GlobalBar @open-quick-search="showQuickSearch = true" />

    <!-- Main 3-Pane Studio -->
    <div v-if="workspace.loading" class="loading-workspace">
      Workspace wird geladen …
    </div>

    <div v-else-if="workspace.error" class="error-workspace">
      <div class="alert-error">{{ workspace.error }}</div>
      <button class="btn btn-primary" type="button" @click="goBackToProjects">
        Zurück zur Workspace-Übersicht
      </button>
    </div>

    <div v-else ref="studioBody" class="studio-body">
      <WorkspaceAreaRail
        v-if="workspace.project"
        :areas="railAreas"
        :active="activeArea"
        :project-id="workspace.project.id"
        :model-short-code="workspace.activeView?.shortCode"
        :tabs="railTabs"
      />

      <!-- The explorer belongs to the model only (BN-30, BN-31) -->
      <ProjectTree
        v-if="isModelArea"
        @create-model-root="showCreateModelRoot = true"
        @create-package="createPackageCtx = $event"
        @create-view="createViewCtx = { packageId: $event }"
        @create-element="
          createElementCtx = { placeInActiveView: false, defaultPackageId: $event }
        "
        @open-catalog="catalogMode = 'catalog'"
        @open-import="openArea('settings', { tab: 'data' })"
        @open-ai-chat="openAiChatFromUi($event)"
        @open-quick-search="showQuickSearch = true"
      />

      <main class="area-main" :aria-label="areaLabel(activeArea)">
        <h1 ref="areaHeading" class="area-heading" tabindex="-1">{{ areaLabel(activeArea) }}</h1>

        <QualityArea
          v-if="activeArea === 'quality'"
          :tab="props.tab"
          :focus-entity-id="governanceFocusEntityId"
          @open-assess="openApplicationDetail"
          @open-tech="openTechnologyDetail"
          @show-in-diagram="showEntityInDiagram"
          @show-in-model="switchToModel"
        />

        <PortfolioWorkspace
          v-else-if="activeArea === 'portfolio'"
          @create-application="
            createElementCtx = {
              placeInActiveView: false,
              defaultPackageId: workspace.packages[0]?.id ?? null,
            }
          "
          @open-impact="openImpactAnalysisForElement"
          @show-in-model="showEntityInDiagram({ entityKind: 'Element', entityId: $event })"
        />

        <CommentsArea v-else-if="activeArea === 'comments'" @show-in-model="switchToModel" />

        <WorkspaceSettingsArea
          v-else-if="activeArea === 'settings'"
          :tab="props.tab"
          @show-in-model="switchToModel"
        />

        <TransformationArea
          v-else-if="activeArea === 'transformation'"
          :tab="props.tab"
          @open-in-model="openInModel"
        />

        <DiagramCanvas
          v-else
          @open-catalog="catalogMode = 'place'"
          @create-element-in-view="
            createElementCtx = {
              placeInActiveView: true,
              defaultPackageId: workspace.activeView?.packageId ?? null,
            }
          "
          @place-existing-element="showPlaceExisting = true"
          @create-relationship="createRelationshipCtx = $event ?? {}"
          @create-view="createViewCtx = { packageId: null }"
          @open-ai-chat="openAiChatFromUi($event)"
          @regenerate-ai="openAiRegenerate"
          @open-analysis="workspace.openAnalysisPanel('impact')"
        />
      </main>

      <!-- Settings have no context panel (BN-33) -->
      <ElementInspector
        v-if="activeArea !== 'settings'"
        :portfolio-mode="isPortfolioArea || isTransformationArea"
        :area-hint="isTransformationArea ? 'Wähle eine Zeile, um Eigenschaften, Kommentare und Auswirkung zu sehen.' : undefined"
        :detail-mode="isPortfolioDetail"
        :compact="(isPortfolioArea || isTransformationArea) && compactWorkArea"
        @open-publication="catalogMode = 'publication'"
        @create-relationship="createRelationshipCtx = $event"
        @open-mcp="showMcpModal = true"
        @open-portfolio-matrix="openPortfolioForElement"
        @open-impact="openImpactAnalysisForElement"
        @switch-to-diagrams="!isModelArea && switchToModel()"
      />

      <div
        v-if="showDisconnectOverlay"
        class="disconnect-overlay"
        role="alertdialog"
        aria-labelledby="disconnect-title"
        aria-describedby="disconnect-text"
      >
        <div class="disconnect-card">
          <h2 id="disconnect-title">Verbindung getrennt</h2>
          <p id="disconnect-text">Änderungen werden nicht synchronisiert. Verbinde neu, um weiterzuarbeiten.</p>
          <button
            type="button"
            class="btn btn-primary btn-sm"
            :disabled="workspace.reconnecting"
            @click="workspace.reconnectCollaboration()"
          >
            {{ workspace.reconnecting ? 'Wird verbunden …' : 'Neu verbinden' }}
          </button>
        </div>
      </div>
    </div>

    <!-- Modals (only for Editors) -->
    <CreateModelRootModal
      v-if="workspace.canEdit && showCreateModelRoot"
      @close="showCreateModelRoot = false"
    />

    <CreatePackageModal
      v-if="workspace.canEdit && createPackageCtx"
      :model-root-id="createPackageCtx.modelRootId"
      :parent-package-id="createPackageCtx.parentPackageId"
      @close="createPackageCtx = null"
    />

    <CreateViewModal
      v-if="workspace.canEdit && createViewCtx"
      :package-id="createViewCtx.packageId"
      @close="createViewCtx = null"
    />

    <CreateElementModal
      v-if="workspace.canEdit && createElementCtx"
      :place-in-active-view="createElementCtx.placeInActiveView"
      :default-package-id="createElementCtx.defaultPackageId"
      @close="createElementCtx = null"
    />

    <PlaceExistingElementModal
      v-if="workspace.canEdit && showPlaceExisting"
      @close="showPlaceExisting = false"
    />

    <CreateRelationshipModal
      v-if="workspace.canEdit && createRelationshipCtx"
      :initial-source-element-id="createRelationshipCtx.sourceElementId"
      :initial-target-element-id="createRelationshipCtx.targetElementId"
      :view-id="createRelationshipCtx.viewId"
      :source-node-id="createRelationshipCtx.sourceNodeId"
      :target-node-id="createRelationshipCtx.targetNodeId"
      :source-handle="createRelationshipCtx.sourceHandle"
      :target-handle="createRelationshipCtx.targetHandle"
      :lock-endpoints="createRelationshipCtx.lockEndpoints"
      @close="createRelationshipCtx = null"
    />

    <QuickSearchModal
      v-if="showQuickSearch && workspace.project"
      @close="showQuickSearch = false"
    />

    <McpTokensModal
      v-if="showMcpModal"
      :current-project="
        workspace.project
          ? {
              id: workspace.project.id,
              name: workspace.project.name,
              role: workspace.project.currentUserRole,
            }
          : null
      "
      @close="showMcpModal = false"
    />
  </div>
    <CatalogDialog v-if="catalogMode && workspace.project" :key="workspace.project.id"
      :mode="catalogMode === 'place' ? 'catalog' : catalogMode" :place-in-view="catalogMode === 'place'"
      :project-id="workspace.project.id" :source="catalogMode === 'publication' ? workspace.selectedElement : null"
      @close="catalogMode = null" />
</template>

<style scoped>
.workspace-shell {
  height: 100vh;
  width: 100vw;
  display: flex;
  flex-direction: column;
  overflow: hidden;
  background: var(--bg-app);
}

.studio-body {
  position: relative;
  flex: 1;
  min-height: 0;
  display: flex;
  overflow: hidden;
}

/* Fades the workspace and blocks input while the real-time connection is down */
.disconnect-overlay {
  position: absolute;
  inset: 0;
  z-index: 50;
  display: flex;
  align-items: center;
  justify-content: center;
  background: color-mix(in srgb, var(--bg-app) 70%, transparent);
  backdrop-filter: grayscale(0.6) blur(1.5px);
}

.disconnect-card {
  display: flex;
  flex-direction: column;
  align-items: center;
  gap: 8px;
  max-width: 320px;
  padding: 18px 22px;
  text-align: center;
  background: var(--bg-surface);
  border: 1px solid var(--border);
  border-radius: var(--radius-md);
  box-shadow: var(--shadow-md);
}

.disconnect-card h2 {
  margin: 0;
  font-size: 14px;
}

.disconnect-card p {
  margin: 0 0 4px;
  font-size: 12.5px;
  color: var(--text-secondary);
}

.area-main {
  flex: 1;
  min-width: 0;
  min-height: 0;
  display: flex;
  background: var(--bg-app);
}

/* Visually hidden, but focusable after an area switch (NF-03) */
.area-heading {
  position: absolute;
  width: 1px;
  height: 1px;
  margin: -1px;
  padding: 0;
  overflow: hidden;
  clip: rect(0, 0, 0, 0);
  white-space: nowrap;
  border: 0;
}

.loading-workspace,
.error-workspace {
  flex: 1;
  display: flex;
  flex-direction: column;
  align-items: center;
  justify-content: center;
  gap: 12px;
  padding: 24px;
  color: var(--text-secondary);
}
</style>
