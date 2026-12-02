<script setup lang="ts">
import CatalogReferenceUsage from './CatalogReferenceUsage.vue'
import PublicPortfolioProfile from './PublicPortfolioProfile.vue'
import { computed, nextTick, onBeforeUnmount, onMounted, ref, watch } from 'vue'
import {
  Copy,
  Check,
  Save,
  Plus,
  Trash2,
  ExternalLink,
  GitBranch,
  ArrowUpRight,
  ArrowDownLeft,
  ChevronRight,
  LayoutGrid,
  FolderTree,
  Link2,
  Unlink,
  MapPin,
  MessageSquare,
  Sparkles,
  Star,
  RotateCcw,
  Building2,
  Lock,
  Unlock,
  PieChart,
  Activity,
  Info,
  Pin,
  PinOff,
  X,
} from 'lucide-vue-next'
import { useRoute } from 'vue-router'
import { usePortfolioFilters } from '@/composables/usePortfolioFilters'
import { usePortfolioPreferences } from '@/composables/usePortfolioPreferences'
import { useWorkspaceStore } from '@/stores/workspace'
import { useAuthStore } from '@/stores/auth'
import { useToastStore } from '@/stores/toast'
import {
  ACCESS_TYPE_LABELS,
  ALL_ACCESS_TYPES,
  ALL_BPMN_LOOP_CHARACTERISTICS,
  ALL_EDGE_HANDLES,
  ALL_VIEW_STATUSES,
  BPMN_EVENT_DEFINITION_LABELS,
  BPMN_LOOP_CHARACTERISTIC_LABELS,
  EDGE_HANDLE_LABELS,
  ELEMENT_TYPE_META,
  RELATIONSHIP_TYPE_META,
  TECHNOLOGY_STANDARD_STATUS_LABELS,
  VIEW_STATUS_LABELS,
  VIEW_TYPE_LABELS,
  formatUmlStereotype,
  getAllowedBpmnEventDefinitions,
  getAllowedRelationshipTypes,
  getElementPalette,
  getViewBadgeClass,
  isArchiMateElement,
  isBpmnActivityType,
  isBpmnDataType,
  isBpmnElement,
  isBpmnEventType,
  isBpmnResizableType,
  isBpmnSubProcessType,
  isOwnerRelevantElementType,
  isTechnologyElementType,
  isUmlElement,
  supportsUmlMultiplicity,
  type AccessType,
  type BpmnEventDefinition,
  type BpmnLoopCharacteristic,
  type CommentTargetType,
  type EdgeHandleId,
  type ElementTagDto,
  type RelationshipType,
  type ViewStatus,
} from '@/types/models'
import ArchiMateIcon from '@/components/ArchiMateIcon.vue'
import MarkdownNotesField from '@/components/MarkdownNotesField.vue'
import CommentThreadPanel from '@/components/CommentThreadPanel.vue'
import ModelChatPanel from '@/components/ModelChatPanel.vue'
import AnalysisDrawer from '@/components/AnalysisDrawer.vue'
import EntityOwnershipPanel from '@/components/governance/EntityOwnershipPanel.vue'
import SynchronizationPointSection from '@/components/SynchronizationPointSection.vue'
import InspectorSection from '@/components/inspector/InspectorSection.vue'
import InspectorSectionNav from '@/components/inspector/InspectorSectionNav.vue'
import {
  ELEMENT_SECTION_ORDER,
  INSPECTOR_SECTION_LABELS,
  RELATIONSHIP_SECTION_ORDER,
  VIEW_SECTION_ORDER,
  isSectionOpen,
  loadSectionState,
  saveSectionState,
  type InspectorSectionId,
  type InspectorSectionState,
} from '@/utils/inspectorSectionState'
import { snapToGrid } from '@/utils/edgeRouting'
import { getRecommendationStyle } from '@/utils/portfolioCalculator'

const props = withDefaults(
  defineProps<{
    /** The context panel belongs to the area "Portfolio": never shows the view of the model (REQ-IA-08 PF-45). */
    portfolioMode?: boolean
    /** Hint without a selection for areas that reuse the portfolio mode (Transformation); replaces the portfolio key figures. */
    areaHint?: string
    /** Detail page of the portfolio: the panel is collapsed to its icon bar by default (PF-42). */
    detailMode?: boolean
    /** Work area below 960 px: the panel overlays the content instead of sitting next to it (PF-52). */
    compact?: boolean
  }>(),
  { portfolioMode: false, detailMode: false, compact: false },
)

const emit = defineEmits<{
  'open-publication': []
  'create-relationship': [
    payload: {
      sourceElementId: string
    },
  ]
  'open-mcp': []
  'open-portfolio-matrix': [elementId: string]
  'open-impact': [elementId: string]
  'switch-to-diagrams': []
}>()

const workspace = useWorkspaceStore()
const toast = useToastStore()
const route = useRoute()
const portfolioPrefs = usePortfolioPreferences()
const portfolioFilters = usePortfolioFilters()

// Resizable right panel width (shared across Eigenschaften, Kommentare & KI-Chat)
const INSPECTOR_WIDTH_STORAGE_KEY = 'ea_inspector_panel_width'
const DEFAULT_INSPECTOR_WIDTH = 360
const MIN_INSPECTOR_WIDTH = 320
const MAX_INSPECTOR_WIDTH = 720

function getMaxInspectorWidth(): number {
  if (typeof window === 'undefined') return MAX_INSPECTOR_WIDTH
  return Math.max(MIN_INSPECTOR_WIDTH, Math.min(MAX_INSPECTOR_WIDTH, Math.floor(window.innerWidth * 0.55)))
}

function clampInspectorWidth(width: number): number {
  return Math.round(Math.max(MIN_INSPECTOR_WIDTH, Math.min(getMaxInspectorWidth(), width)))
}

function loadInitialInspectorWidth(): number {
  try {
    const saved = window.localStorage.getItem(INSPECTOR_WIDTH_STORAGE_KEY)
    if (saved) {
      const parsed = Number(saved)
      if (Number.isFinite(parsed)) {
        return clampInspectorWidth(parsed)
      }
    }
  } catch {
    // Ignore storage access errors
  }
  return DEFAULT_INSPECTOR_WIDTH
}

const panelWidth = ref<number>(loadInitialInspectorWidth())
const isResizing = ref(false)
let resizeStartX = 0
let resizeStartWidth = DEFAULT_INSPECTOR_WIDTH

function persistInspectorWidth(width: number) {
  try {
    window.localStorage.setItem(INSPECTOR_WIDTH_STORAGE_KEY, String(width))
  } catch {
    // Ignore storage access errors
  }
}

function onResizePointerMove(event: PointerEvent) {
  if (!isResizing.value) return
  const delta = resizeStartX - event.clientX
  panelWidth.value = clampInspectorWidth(resizeStartWidth + delta)
}

function stopResizing() {
  if (!isResizing.value) return
  isResizing.value = false
  window.removeEventListener('pointermove', onResizePointerMove)
  window.removeEventListener('pointerup', stopResizing)
  window.removeEventListener('pointercancel', stopResizing)
  document.body.style.cursor = ''
  document.body.style.userSelect = ''
  persistInspectorWidth(panelWidth.value)
}

function onResizePointerDown(event: PointerEvent) {
  if (event.button !== 0) return
  event.preventDefault()
  isResizing.value = true
  resizeStartX = event.clientX
  resizeStartWidth = panelWidth.value
  document.body.style.cursor = 'col-resize'
  document.body.style.userSelect = 'none'
  window.addEventListener('pointermove', onResizePointerMove)
  window.addEventListener('pointerup', stopResizing)
  window.addEventListener('pointercancel', stopResizing)
}

function resetPanelWidth() {
  panelWidth.value = clampInspectorWidth(DEFAULT_INSPECTOR_WIDTH)
  persistInspectorWidth(panelWidth.value)
}

function onResizeHandleKeyDown(event: KeyboardEvent) {
  if (event.key === 'ArrowLeft') {
    event.preventDefault()
    panelWidth.value = clampInspectorWidth(panelWidth.value + 16)
    persistInspectorWidth(panelWidth.value)
  } else if (event.key === 'ArrowRight') {
    event.preventDefault()
    panelWidth.value = clampInspectorWidth(panelWidth.value - 16)
    persistInspectorWidth(panelWidth.value)
  } else if (event.key === 'Home') {
    event.preventDefault()
    resetPanelWidth()
  }
}

function onWindowResize() {
  panelWidth.value = clampInspectorWidth(panelWidth.value)
}

onMounted(() => {
  window.addEventListener('resize', onWindowResize)
})

onBeforeUnmount(() => {
  stopResizing()
  window.removeEventListener('resize', onWindowResize)
})

// Element form state with dirty tracking so remote updates to other elements / positions never overwrite unsaved edits
const canEditSelectedElement = computed(() =>
  workspace.canEditElement(workspace.selectedElement?.id),
)
const selectedElementOwner = computed(() =>
  workspace.selectedElement
    ? workspace.getEffectivePackageOwner(workspace.selectedElement.packageId)
    : null,
)
const activeViewOwner = computed(() =>
  workspace.activeView ? workspace.getEffectivePackageOwner(workspace.activeView.packageId) : null,
)

const selectedElementIsApplicationComponent = computed(
  () => workspace.selectedElement?.elementType === 'ArchiMate_ApplicationComponent',
)

const selectedElementIsPortfolioTechnology = computed(() =>
  isTechnologyElementType(workspace.selectedElement?.elementType),
)

const selectedElementHasPortfolioLink = computed(
  () => selectedElementIsApplicationComponent.value || selectedElementIsPortfolioTechnology.value,
)

const selectedPortfolioItem = computed(() =>
  selectedElementIsApplicationComponent.value && workspace.selectedElement
    ? workspace.getPortfolioItemForElement(workspace.selectedElement.id)
    : null,
)

watch(
  () => [
    workspace.project?.id ?? null,
    workspace.selectedElement?.id ?? null,
    selectedElementIsApplicationComponent.value,
  ] as const,
  ([projectId, elId, isApp]) => {
    if (projectId && elId && isApp && !workspace.portfolioConfig && !workspace.portfolioLoading) {
      void workspace.ensurePortfolioLoaded().catch(() => {})
    }
  },
  { immediate: true },
)

async function handleInspectorViewStatusChange(nextStatus: ViewStatus) {
  const view = workspace.activeView
  if (!view || !workspace.canManageActiveView) return
  try {
    await workspace.updateView(view.id, { status: nextStatus })
    toast.success(`View-Status auf „${VIEW_STATUS_LABELS[nextStatus]}“ gesetzt.`)
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Status konnte nicht geändert werden.')
  }
}

async function handleInspectorToggleViewLock() {
  const view = workspace.activeView
  if (!view || !workspace.canManageActiveView) return
  const nextLocked = !Boolean(view.isLocked)
  try {
    await workspace.updateView(view.id, { isLocked: nextLocked })
    toast.info(nextLocked ? 'Schreibschutz aktiviert.' : 'Schreibschutz aufgehoben.')
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Schreibschutz konnte nicht geändert werden.')
  }
}

const formElementId = ref<string | null>(null)
const formPackageId = ref('')
const formTitle = ref('')
const formAlias = ref('')
const formDescription = ref('')
const formNotes = ref('')
const formStereotype = ref('')
const formAttributesText = ref('')
const formOperationsText = ref('')
const formBpmnEventDef = ref<BpmnEventDefinition>('None')
const formBpmnIsInterrupting = ref(true)
const formBpmnLoop = ref<BpmnLoopCharacteristic>('None')
const formBpmnIsForCompensation = ref(false)
const formBpmnIsAdHoc = ref(false)
const formBpmnIsExpanded = ref(true)
const formBpmnIsCollection = ref(false)
const formBpmnDataState = ref('')
const formTags = ref<ElementTagDto[]>([])
const isDirty = ref(false)
const savingElement = ref(false)
const copiedUuid = ref(false)

// View form state
const viewName = ref('')
const viewDescription = ref('')
const viewPackageId = ref('')
const viewDirty = ref(false)
const savingView = ref(false)
const duplicatingView = ref(false)

const packageSelectOptions = computed(() =>
  workspace.packages
    .map((pkg) => ({
      id: pkg.id,
      label: workspace.getPackagePathLabel(pkg.id),
    }))
    .sort((a, b) => a.label.localeCompare(b.label)),
)

// Edge / Relationship form state
const relFormId = ref<string | null>(null)
const relType = ref<RelationshipType>('Association')
const relName = ref('')
const relDescription = ref('')
const relAccessType = ref<AccessType>('Access')
const relInfluenceModifier = ref('')
const relIsDirected = ref(false)
const relSourceMultiplicity = ref('')
const relTargetMultiplicity = ref('')
const relSourceRole = ref('')
const relTargetRole = ref('')
const relStereotype = ref('')
const relIsDefaultFlow = ref(false)
const relConditionExpression = ref('')
const relDirty = ref(false)

// Expose unsaved input globally so the global bar can ask before leaving (tenant / workspace switch).
watch([isDirty, viewDirty, relDirty], ([element, view, relationship]) => {
  workspace.inspectorDirty = element || view || relationship
})
onBeforeUnmount(() => {
  workspace.inspectorDirty = false
})
const savingRel = ref(false)
const influencePresets = ['+', '++', '-', '--', '+/-']
const multiplicityPresets = ['1', '0..1', '0..*', '1..*', '*']

function syncElementFormFromStore(el: typeof workspace.selectedElement) {
  if (!el) {
    formElementId.value = null
    formPackageId.value = ''
    formTitle.value = ''
    formAlias.value = ''
    formDescription.value = ''
    formNotes.value = ''
    formStereotype.value = ''
    formAttributesText.value = ''
    formOperationsText.value = ''
    formBpmnEventDef.value = 'None'
    formBpmnIsInterrupting.value = true
    formBpmnLoop.value = 'None'
    formBpmnIsForCompensation.value = false
    formBpmnIsAdHoc.value = false
    formBpmnIsExpanded.value = true
    formBpmnIsCollection.value = false
    formBpmnDataState.value = ''
    formTags.value = []
    isDirty.value = false
    return
  }
  formElementId.value = el.id
  formPackageId.value = el.packageId
  formTitle.value = el.title
  formAlias.value = el.alias || ''
  formDescription.value = el.description || ''
  formNotes.value = el.notes || ''
  formStereotype.value = el.stereotype || ''
  formAttributesText.value = (el.attributes || []).join('\n')
  formOperationsText.value = (el.operations || []).join('\n')
  formBpmnEventDef.value = el.bpmnEventDefinition ?? 'None'
  formBpmnIsInterrupting.value = el.bpmnIsInterrupting !== false
  formBpmnLoop.value = el.bpmnLoopCharacteristic ?? 'None'
  formBpmnIsForCompensation.value = Boolean(el.bpmnIsForCompensation)
  formBpmnIsAdHoc.value = Boolean(el.bpmnIsAdHoc)
  formBpmnIsExpanded.value = el.bpmnIsExpanded !== false
  formBpmnIsCollection.value = Boolean(el.bpmnIsCollection)
  formBpmnDataState.value = el.bpmnDataState || ''
  formTags.value = (el.tags || []).map((t) => ({ key: t.key, value: t.value }))
  isDirty.value = false
}

// Re-sync when switching selected element, or when the same element updates remotely while NOT dirty
watch(
  () => workspace.selectedElement,
  (el) => {
    if (!el) {
      syncElementFormFromStore(null)
      return
    }
    if (el.id !== formElementId.value) {
      syncElementFormFromStore(el)
    } else if (!isDirty.value) {
      syncElementFormFromStore(el)
    }
  },
  { immediate: true, deep: true },
)

watch(
  () => workspace.activeView,
  (v) => {
    if (!v) {
      viewName.value = ''
      viewDescription.value = ''
      viewPackageId.value = ''
      viewDirty.value = false
      return
    }
    if (!viewDirty.value) {
      viewName.value = v.name
      viewDescription.value = v.description || ''
      viewPackageId.value = v.packageId
    }
  },
  { immediate: true },
)

watch(
  () => workspace.activeViewId,
  () => {
    viewDirty.value = false
    if (workspace.activeView) {
      viewName.value = workspace.activeView.name
      viewDescription.value = workspace.activeView.description || ''
      viewPackageId.value = workspace.activeView.packageId
    }
  },
)

const elementViews = computed(() =>
  workspace.selectedElement ? workspace.getViewsForElement(workspace.selectedElement.id) : [],
)

const elementRelationships = computed(() =>
  workspace.selectedElement
    ? workspace.getRelationshipsForElement(workspace.selectedElement.id)
    : [],
)

const selectedEdgeRelationship = computed(() => workspace.selectedRelationship)

const activeCommentTarget = computed<{
  targetType: CommentTargetType
  targetId: string
  label: string
} | null>(() => {
  if (!workspace.canComment) return null
  // PF-45: without a selection the portfolio shows no comments of a view of the model
  if (props.portfolioMode && !workspace.selectedElement) return null
  if (workspace.selectedElement) {
    const id = workspace.selectedElement.id
    if (!workspace.elements.some((e) => e.id === id)) return null
    return {
      targetType: 'Element',
      targetId: id,
      label: workspace.selectedElement.title,
    }
  }
  if (selectedEdgeRelationship.value) {
    const rel = selectedEdgeRelationship.value
    if (!workspace.relationships.some((r) => r.id === rel.id)) return null
    const src = workspace.elementById.get(rel.sourceElementId)?.title ?? '?'
    const tgt = workspace.elementById.get(rel.targetElementId)?.title ?? '?'
    return {
      targetType: 'Relationship',
      targetId: rel.id,
      label: rel.name ? `${src} → ${tgt} (${rel.name})` : `${src} → ${tgt}`,
    }
  }
  if (workspace.activeView) {
    const id = workspace.activeView.id
    if (!workspace.views.some((v) => v.id === id)) return null
    return {
      targetType: 'View',
      targetId: id,
      label: workspace.activeView.name,
    }
  }
  return null
})

const activeTargetOpenCommentCount = computed(() => {
  if (!activeCommentTarget.value) return 0
  return workspace.getOpenCommentCount(
    activeCommentTarget.value.targetType,
    activeCommentTarget.value.targetId,
  )
})

const showCommentsTab = computed(
  () =>
    Boolean(
      workspace.canComment &&
        activeCommentTarget.value &&
        workspace.inspectorTab === 'comments',
    ),
)

const selectedElementMeta = computed(() =>
  workspace.selectedElement ? ELEMENT_TYPE_META[workspace.selectedElement.elementType] : null,
)

const selectedElementIsUml = computed(() =>
  workspace.selectedElement ? isUmlElement(workspace.selectedElement.elementType) : false,
)

const selectedElementIsBpmn = computed(() =>
  workspace.selectedElement ? isBpmnElement(workspace.selectedElement.elementType) : false,
)

const selectedElementIsBpmnEvent = computed(() =>
  workspace.selectedElement ? isBpmnEventType(workspace.selectedElement.elementType) : false,
)

const selectedElementIsBpmnActivity = computed(() =>
  workspace.selectedElement ? isBpmnActivityType(workspace.selectedElement.elementType) : false,
)

const selectedElementIsBpmnSubProcess = computed(() =>
  workspace.selectedElement ? isBpmnSubProcessType(workspace.selectedElement.elementType) : false,
)

const selectedElementIsBpmnData = computed(() =>
  workspace.selectedElement ? isBpmnDataType(workspace.selectedElement.elementType) : false,
)

const allowedSelectedBpmnEventDefs = computed(() =>
  workspace.selectedElement ? getAllowedBpmnEventDefinitions(workspace.selectedElement.elementType) : [],
)

const selectedNodeParentLabel = computed(() => {
  const vn = workspace.selectedNode
  if (!vn?.parentNodeId || !workspace.activeView) return null
  const parentNode = workspace.activeView.nodes.find((n) => n.id === vn.parentNodeId)
  if (!parentNode) return null
  const parentEl = workspace.elementById.get(parentNode.elementId)
  return parentEl ? `${parentEl.title} (${ELEMENT_TYPE_META[parentEl.elementType].shortLabel})` : null
})

const selectedNodeIsResizable = computed(() => {
  const el = workspace.selectedElement
  if (!workspace.selectedNode || !el) return false
  if (isBpmnElement(el.elementType)) {
    return isBpmnResizableType(el.elementType)
  }
  const meta = ELEMENT_TYPE_META[el.elementType]
  if (
    meta.umlShape &&
    ['initial', 'final', 'flow-final', 'diamond', 'fork-join', 'history', 'actor', 'port'].includes(
      meta.umlShape,
    )
  ) {
    return false
  }
  return true
})

const selectedNodeHeightOnly = computed(() =>
  workspace.selectedElement?.elementType === 'UML_ExecutionSpecification',
)

const selectedNodeDefaultSize = computed<{ width: number; height: number }>(() => {
  const el = workspace.selectedElement
  if (!el) return { width: 220, height: 96 }
  const meta = ELEMENT_TYPE_META[el.elementType]
  if (el.elementType === 'BPMN_Pool' && el.bpmnIsExpanded === false) {
    return { width: 760, height: 76 }
  }
  return {
    width: meta.defaultWidth || 220,
    height: meta.defaultHeight || 96,
  }
})

const selectedNodeMinSize = computed<{ minW: number; minH: number }>(() => {
  const el = workspace.selectedElement
  if (!el) return { minW: 160, minH: 70 }
  const meta = ELEMENT_TYPE_META[el.elementType]
  if (isBpmnElement(el.elementType)) {
    if (el.elementType === 'BPMN_Pool') {
      return el.bpmnIsExpanded === false ? { minW: 240, minH: 56 } : { minW: 320, minH: 110 }
    }
    if (el.elementType === 'BPMN_Lane') return { minW: 280, minH: 90 }
    if (isBpmnSubProcessType(el.elementType)) {
      return el.bpmnIsExpanded === false ? { minW: 130, minH: 64 } : { minW: 200, minH: 120 }
    }
    if (el.elementType === 'BPMN_Group') return { minW: 140, minH: 90 }
    if (el.elementType === 'BPMN_TextAnnotation') return { minW: 110, minH: 48 }
    return { minW: 120, minH: 58 }
  }
  if (meta.umlShape === 'execution') return { minW: 22, minH: 40 }
  if (meta.umlShape === 'lifeline') return { minW: 150, minH: 150 }
  if (el.elementType === 'ArchiMate_Grouping' || meta.umlShape === 'package' || meta.umlShape === 'frame') {
    return { minW: 180, minH: 90 }
  }
  if (meta.umlShape === 'oval') return { minW: 150, minH: 72 }
  return { minW: 160, minH: 70 }
})

const nodeWidthInput = ref<number>(220)
const nodeHeightInput = ref<number>(96)
const savingNodeSize = ref(false)

watch(
  () => [
    workspace.selectedNode?.id ?? null,
    workspace.selectedNode?.width ?? null,
    workspace.selectedNode?.height ?? null,
  ],
  () => {
    const vn = workspace.selectedNode
    if (!vn) return
    nodeWidthInput.value = Math.round(vn.width || selectedNodeDefaultSize.value.width)
    nodeHeightInput.value = Math.round(vn.height || selectedNodeDefaultSize.value.height)
  },
  { immediate: true },
)

const selectedNodeHasCustomSize = computed(() => {
  const vn = workspace.selectedNode
  if (!vn) return false
  return (
    Math.round(vn.width) !== selectedNodeDefaultSize.value.width ||
    Math.round(vn.height) !== selectedNodeDefaultSize.value.height
  )
})

async function commitSelectedNodeSize() {
  const vn = workspace.selectedNode
  const view = workspace.activeView
  if (!vn || !view || !workspace.canEdit || savingNodeSize.value) return
  const { minW, minH } = selectedNodeMinSize.value
  const rawW = Number(nodeWidthInput.value)
  const rawH = Number(nodeHeightInput.value)
  const nextW = selectedNodeHeightOnly.value
    ? 22
    : Math.max(minW, Math.min(2400, Math.round(Number.isFinite(rawW) ? rawW : vn.width)))
  const nextH = Math.max(minH, Math.min(2400, Math.round(Number.isFinite(rawH) ? rawH : vn.height)))
  nodeWidthInput.value = nextW
  nodeHeightInput.value = nextH

  if (nextW === Math.round(vn.width) && nextH === Math.round(vn.height)) return
  savingNodeSize.value = true
  try {
    await workspace.commitNodePosition(view.id, vn.id, vn.x, vn.y, nextW, nextH)
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Grösse konnte nicht gespeichert werden.')
  } finally {
    savingNodeSize.value = false
  }
}

async function resetSelectedNodeSize() {
  const vn = workspace.selectedNode
  const view = workspace.activeView
  if (!vn || !view || !workspace.canEdit || savingNodeSize.value) return
  const def = selectedNodeDefaultSize.value
  nodeWidthInput.value = def.width
  nodeHeightInput.value = def.height
  savingNodeSize.value = true
  try {
    await workspace.commitNodePosition(view.id, vn.id, vn.x, vn.y, def.width, def.height)
    toast.info(`Standardgrösse (${def.width} × ${def.height} px) wiederhergestellt.`)
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Standardgrösse konnte nicht gesetzt werden.')
  } finally {
    savingNodeSize.value = false
  }
}

async function detachSelectedNodeFromParent() {
  const vn = workspace.selectedNode
  const view = workspace.activeView
  if (!vn?.parentNodeId || !view) return
  // Compute absolute coordinates by summing ancestor offsets
  const nodesById = new Map(view.nodes.map((n) => [n.id, n]))
  let absX = vn.x
  let absY = vn.y
  let curParentId: string | null | undefined = vn.parentNodeId
  const visited = new Set<string>([vn.id])
  while (curParentId && nodesById.has(curParentId) && !visited.has(curParentId)) {
    visited.add(curParentId)
    const p = nodesById.get(curParentId)
    if (!p) break
    absX += p.x
    absY += p.y
    curParentId = p.parentNodeId ?? null
  }
  try {
    await workspace.commitNodePosition(view.id, vn.id, absX, absY, undefined, undefined, {
      parentNodeId: null,
      updateParent: true,
    })
    toast.info('Darstellung aus dem Container gelöst.')
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Darstellung konnte nicht gelöst werden.')
  }
}

const selectedElementPalette = computed(() =>
  workspace.selectedElement ? getElementPalette(workspace.selectedElement.elementType) : null,
)

const selectedEdgeEndpoints = computed(() => {
  const rel = selectedEdgeRelationship.value
  if (!rel) return { src: undefined, tgt: undefined }
  return {
    src: workspace.elementById.get(rel.sourceElementId),
    tgt: workspace.elementById.get(rel.targetElementId),
  }
})

const selectedEdgeNotationMode = computed<'ArchiMate' | 'UML' | 'BPMN' | 'Cross'>(() => {
  const { src, tgt } = selectedEdgeEndpoints.value
  if (!src || !tgt) return 'Cross'
  if (isArchiMateElement(src.elementType) && isArchiMateElement(tgt.elementType)) return 'ArchiMate'
  if (isUmlElement(src.elementType) && isUmlElement(tgt.elementType)) return 'UML'
  if (isBpmnElement(src.elementType) && isBpmnElement(tgt.elementType)) return 'BPMN'
  return 'Cross'
})

const showEdgeUmlMultiplicity = computed(
  () =>
    selectedEdgeNotationMode.value !== 'ArchiMate' &&
    selectedEdgeNotationMode.value !== 'BPMN' &&
    supportsUmlMultiplicity(relType.value),
)

const allowedSelectedRelTypes = computed<RelationshipType[]>(() => {
  const { src, tgt } = selectedEdgeEndpoints.value
  if (!src || !tgt) return []
  return getAllowedRelationshipTypes(src.elementType, tgt.elementType)
})

function syncRelFormFromStore(rel: typeof selectedEdgeRelationship.value) {
  if (!rel) {
    relFormId.value = null
    relType.value = 'Association'
    relName.value = ''
    relDescription.value = ''
    relAccessType.value = 'Access'
    relInfluenceModifier.value = ''
    relIsDirected.value = false
    relSourceMultiplicity.value = ''
    relTargetMultiplicity.value = ''
    relSourceRole.value = ''
    relTargetRole.value = ''
    relStereotype.value = ''
    relIsDefaultFlow.value = false
    relConditionExpression.value = ''
    relDirty.value = false
    return
  }
  relFormId.value = rel.id
  relType.value = rel.relationshipType
  relName.value = rel.name || ''
  relDescription.value = rel.description || ''
  relAccessType.value = rel.accessType ?? 'Access'
  relInfluenceModifier.value = rel.influenceModifier ?? ''
  relIsDirected.value = Boolean(rel.isDirected)
  relSourceMultiplicity.value = rel.sourceMultiplicity ?? ''
  relTargetMultiplicity.value = rel.targetMultiplicity ?? ''
  relSourceRole.value = rel.sourceRole ?? ''
  relTargetRole.value = rel.targetRole ?? ''
  relStereotype.value = rel.stereotype ?? ''
  relIsDefaultFlow.value = Boolean(rel.isDefaultFlow)
  relConditionExpression.value = rel.conditionExpression ?? ''
  relDirty.value = false
}

watch(
  selectedEdgeRelationship,
  (rel) => {
    if (!rel) {
      syncRelFormFromStore(null)
      return
    }
    if (rel.id !== relFormId.value || !relDirty.value) {
      syncRelFormFromStore(rel)
    }
  },
  { immediate: true, deep: true },
)

async function saveRelationshipDetails() {
  const rel = selectedEdgeRelationship.value
  if (!rel) return
  const allowMult = supportsUmlMultiplicity(relType.value) && selectedEdgeNotationMode.value !== 'ArchiMate'
  savingRel.value = true
  try {
    await workspace.updateRelationship(rel.id, {
      relationshipType: relType.value,
      name: relName.value.trim(),
      description: relDescription.value.trim(),
      accessType: relType.value === 'Access' ? relAccessType.value : null,
      influenceModifier:
        relType.value === 'Influence' && relInfluenceModifier.value.trim()
          ? relInfluenceModifier.value.trim()
          : null,
      isDirected: relType.value === 'Association' ? relIsDirected.value : null,
      sourceMultiplicity: allowMult && relSourceMultiplicity.value.trim() ? relSourceMultiplicity.value.trim() : null,
      targetMultiplicity: allowMult && relTargetMultiplicity.value.trim() ? relTargetMultiplicity.value.trim() : null,
      sourceRole: allowMult && relSourceRole.value.trim() ? relSourceRole.value.trim() : null,
      targetRole: allowMult && relTargetRole.value.trim() ? relTargetRole.value.trim() : null,
      stereotype: relStereotype.value.trim() ? relStereotype.value.trim() : null,
      isDefaultFlow: relType.value === 'SequenceFlow' ? relIsDefaultFlow.value : null,
      conditionExpression:
        relType.value === 'SequenceFlow' && !relIsDefaultFlow.value && relConditionExpression.value.trim()
          ? relConditionExpression.value.trim()
          : null,
    })
    relDirty.value = false
    toast.success('Beziehung gespeichert.')
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Beziehung konnte nicht gespeichert werden.')
  } finally {
    savingRel.value = false
  }
}

function markDirty() {
  isDirty.value = true
}

function addTagRow() {
  formTags.value.push({ key: '', value: '' })
  isDirty.value = true
}

function removeTagRow(idx: number) {
  formTags.value.splice(idx, 1)
  isDirty.value = true
}

async function copyUuid(id: string) {
  try {
    await navigator.clipboard.writeText(id)
    copiedUuid.value = true
    window.setTimeout(() => {
      copiedUuid.value = false
    }, 1600)
  } catch {
    toast.info(`UUID: ${id}`)
  }
}

async function saveElement() {
  const el = workspace.selectedElement
  if (!el) return
  if (!formTitle.value.trim()) {
    toast.error('Titel darf nicht leer sein.')
    return
  }

  const cleanedTags = formTags.value
    .map((t) => ({ key: t.key.trim(), value: t.value.trim() }))
    .filter((t) => t.key.length > 0)

  const cleanedAttributes = formAttributesText.value
    .split('\n')
    .map((l) => l.trim())
    .filter((l) => l.length > 0)

  const cleanedOperations = formOperationsText.value
    .split('\n')
    .map((l) => l.trim())
    .filter((l) => l.length > 0)

  savingElement.value = true
  try {
    // Column-granular PATCH: only send fields that actually changed so concurrent editors don't clobber each other
    const patch: Parameters<typeof workspace.updateElement>[1] = {}
    if (formTitle.value.trim() !== el.title) patch.title = formTitle.value.trim()
    if (formPackageId.value && formPackageId.value !== el.packageId) patch.packageId = formPackageId.value
    if (formAlias.value.trim() !== (el.alias || '')) patch.alias = formAlias.value.trim()
    if (formDescription.value.trim() !== (el.description || '')) patch.description = formDescription.value.trim()
    if (formNotes.value !== (el.notes || '')) patch.notes = formNotes.value

    const prevTagsJson = JSON.stringify((el.tags || []).map((t) => ({ key: t.key, value: t.value })))
    if (JSON.stringify(cleanedTags) !== prevTagsJson) patch.tags = cleanedTags

    if ((selectedElementIsUml.value || el.stereotype) && formStereotype.value.trim() !== (el.stereotype || '')) {
      patch.stereotype = formStereotype.value.trim() || null
    }
    if (
      (selectedElementMeta.value?.supportsAttributes || (el.attributes?.length ?? 0) > 0) &&
      JSON.stringify(cleanedAttributes) !== JSON.stringify(el.attributes || [])
    ) {
      patch.attributes = cleanedAttributes
    }
    if (
      (selectedElementMeta.value?.supportsOperations || (el.operations?.length ?? 0) > 0) &&
      JSON.stringify(cleanedOperations) !== JSON.stringify(el.operations || [])
    ) {
      patch.operations = cleanedOperations
    }

    if (selectedElementIsBpmn.value) {
      if (selectedElementIsBpmnEvent.value && formBpmnEventDef.value !== (el.bpmnEventDefinition ?? 'None')) {
        patch.bpmnEventDefinition = formBpmnEventDef.value
      }
      if (
        (el.elementType === 'BPMN_StartEvent' || el.elementType === 'BPMN_BoundaryEvent') &&
        formBpmnIsInterrupting.value !== (el.bpmnIsInterrupting !== false)
      ) {
        patch.bpmnIsInterrupting = formBpmnIsInterrupting.value
      }
      if (selectedElementIsBpmnActivity.value && formBpmnLoop.value !== (el.bpmnLoopCharacteristic ?? 'None')) {
        patch.bpmnLoopCharacteristic = formBpmnLoop.value
      }
      if (selectedElementIsBpmnActivity.value && formBpmnIsForCompensation.value !== Boolean(el.bpmnIsForCompensation)) {
        patch.bpmnIsForCompensation = formBpmnIsForCompensation.value
      }
      if (selectedElementIsBpmnSubProcess.value && formBpmnIsAdHoc.value !== Boolean(el.bpmnIsAdHoc)) {
        patch.bpmnIsAdHoc = formBpmnIsAdHoc.value
      }
      if (
        (selectedElementIsBpmnSubProcess.value || el.elementType === 'BPMN_Pool') &&
        formBpmnIsExpanded.value !== (el.bpmnIsExpanded !== false)
      ) {
        patch.bpmnIsExpanded = formBpmnIsExpanded.value
      }
      if (
        (el.elementType === 'BPMN_DataObject' ||
          el.elementType === 'BPMN_DataInput' ||
          el.elementType === 'BPMN_DataOutput') &&
        formBpmnIsCollection.value !== Boolean(el.bpmnIsCollection)
      ) {
        patch.bpmnIsCollection = formBpmnIsCollection.value
      }
      if (selectedElementIsBpmnData.value && formBpmnDataState.value.trim() !== (el.bpmnDataState || '')) {
        patch.bpmnDataState = formBpmnDataState.value.trim() || null
      }
    }

    if (Object.keys(patch).length > 0) {
      await workspace.updateElement(el.id, patch)
    }
    isDirty.value = false
    toast.success('Element gespeichert.')
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Änderungen konnten nicht gespeichert werden.')
  } finally {
    savingElement.value = false
  }
}

function discardElementChanges() {
  syncElementFormFromStore(workspace.selectedElement)
}

async function deleteSelectedElement() {
  const el = workspace.selectedElement
  if (!el) return
  if (
    !window.confirm(
      `Element „${el.title}“ vollständig aus dem Modell und allen Views löschen?`,
    )
  ) {
    return
  }
  try {
    await workspace.deleteElement(el.id)
    toast.info(`Element „${el.title}“ gelöscht.`)
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Element konnte nicht gelöscht werden.')
  }
}

async function removeSelectedNodeOnly() {
  if (!workspace.activeViewId || !workspace.selectedNodeId) return
  try {
    await workspace.removeNodeFromView(workspace.activeViewId, workspace.selectedNodeId)
    toast.info('Darstellung aus aktueller View entfernt.')
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Darstellung konnte nicht entfernt werden.')
  }
}

async function placeSelectedElementInActiveView() {
  if (!workspace.selectedElement || !workspace.activeViewId) return
  try {
    await workspace.placeExistingElementInActiveView(workspace.selectedElement.id)
    toast.success(`„${workspace.selectedElement.title}“ in aktueller View platziert.`)
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Element konnte nicht platziert werden.')
  }
}

async function handleDeleteRelationship(relId: string) {
  if (!window.confirm('Beziehung vollständig aus dem Modell und allen Views entfernen?')) return
  try {
    await workspace.deleteRelationship(relId)
    toast.info('Beziehung gelöscht.')
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Beziehung konnte nicht gelöscht werden.')
  }
}

async function handleRemoveEdgeFromView() {
  if (!workspace.activeViewId || !workspace.selectedEdgeId) return
  try {
    await workspace.removeEdgeFromView(workspace.activeViewId, workspace.selectedEdgeId)
    toast.info('Beziehung aus dieser View entfernt (sie bleibt im Modell erhalten).')
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Beziehung konnte nicht entfernt werden.')
  }
}

async function handleEdgeHandleChange(which: 'sourceHandle' | 'targetHandle', rawValue: string) {
  const edge = workspace.selectedEdge
  if (!edge || !workspace.activeViewId) return
  const value: EdgeHandleId | null =
    rawValue === 'top' || rawValue === 'right' || rawValue === 'bottom' || rawValue === 'left'
      ? rawValue
      : null
  try {
    await workspace.updateViewEdge(workspace.activeViewId, edge.id, {
      [which]: value,
    })
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Anschlussseite konnte nicht gespeichert werden.')
  }
}

async function handleAddEdgeWaypoint() {
  const edge = workspace.selectedEdge
  const view = workspace.activeView
  if (!edge || !view) return

  const srcNode = view.nodes.find((n) => n.id === edge.sourceNodeId)
  const tgtNode = view.nodes.find((n) => n.id === edge.targetNodeId)
  if (!srcNode || !tgtNode) return

  const existing = edge.waypoints ?? []
  const srcCenter = {
    x: srcNode.x + (srcNode.width || 230) / 2,
    y: srcNode.y + (srcNode.height || 108) / 2,
  }
  const tgtCenter = {
    x: tgtNode.x + (tgtNode.width || 230) / 2,
    y: tgtNode.y + (tgtNode.height || 108) / 2,
  }

  let newPoint = {
    x: snapToGrid((srcCenter.x + tgtCenter.x) / 2, 10),
    y: snapToGrid((srcCenter.y + tgtCenter.y) / 2 - 40, 10),
  }

  if (existing.length > 0) {
    const last = existing[existing.length - 1]
    newPoint = {
      x: snapToGrid((last.x + tgtCenter.x) / 2, 10),
      y: snapToGrid((last.y + tgtCenter.y) / 2, 10),
    }
  }

  try {
    await workspace.updateViewEdge(view.id, edge.id, {
      waypoints: [...existing, newPoint],
    })
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Knickpunkt konnte nicht hinzugefügt werden.')
  }
}

async function handleResetEdgeRouting() {
  const edge = workspace.selectedEdge
  if (!edge || !workspace.activeViewId) return
  try {
    await workspace.updateViewEdge(workspace.activeViewId, edge.id, {
      sourceHandle: null,
      targetHandle: null,
      waypoints: [],
    })
    toast.info('Verlauf der Beziehung auf Automatik zurückgesetzt.')
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Verlauf konnte nicht zurückgesetzt werden.')
  }
}

const edgeHasCustomRouting = computed(() => {
  const edge = workspace.selectedEdge
  if (!edge) return false
  return Boolean(
    edge.sourceHandle || edge.targetHandle || (edge.waypoints && edge.waypoints.length > 0),
  )
})

async function saveViewDetails() {
  const v = workspace.activeView
  if (!v) return
  if (!viewName.value.trim()) {
    toast.error('View-Name darf nicht leer sein.')
    return
  }
  savingView.value = true
  try {
    await workspace.updateView(v.id, {
      name: viewName.value.trim(),
      description: viewDescription.value.trim(),
      packageId: viewPackageId.value && viewPackageId.value !== v.packageId ? viewPackageId.value : undefined,
    })
    viewDirty.value = false
    toast.success('View-Eigenschaften gespeichert.')
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'View konnte nicht gespeichert werden.')
  } finally {
    savingView.value = false
  }
}

async function duplicateActiveView() {
  const v = workspace.activeView
  if (!v || !workspace.canEdit || workspace.hasStagedAiDraft || duplicatingView.value) return
  duplicatingView.value = true
  try {
    const copy = await workspace.duplicateView(v.id)
    toast.success(`View „${copy.name}“ als Kopie angelegt.`)
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'View konnte nicht dupliziert werden.')
  } finally {
    duplicatingView.value = false
  }
}

const isActiveViewDefault = computed(
  () => Boolean(workspace.activeView && workspace.project?.defaultViewId === workspace.activeView.id),
)
const togglingDefaultView = ref(false)

async function toggleActiveViewDefault() {
  const v = workspace.activeView
  if (!v || !workspace.canEdit || workspace.hasStagedAiDraft || togglingDefaultView.value) return
  togglingDefaultView.value = true
  const nextDefaultId = isActiveViewDefault.value ? null : v.id
  try {
    await workspace.setDefaultView(nextDefaultId)
    if (nextDefaultId) {
      toast.success(`„${v.name}“ als Standard-View für den Workspace festgelegt.`)
    } else {
      toast.info('Standard-View für den Workspace zurückgesetzt.')
    }
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Standard-View konnte nicht gespeichert werden.')
  } finally {
    togglingDefaultView.value = false
  }
}

async function deleteActiveView() {
  const v = workspace.activeView
  if (!v) return
  if (!window.confirm(`View „${v.name}“ löschen? Semantische Elemente bleiben erhalten.`)) return
  try {
    await workspace.deleteView(v.id)
    toast.info(`View „${v.name}“ gelöscht.`)
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'View konnte nicht gelöscht werden.')
  }
}

// ---------------------------------------------------------------- sections of the properties tab (REQ-IA-02 MO-40…44)
const auth = useAuthStore()
const SECTION_LABELS = INSPECTOR_SECTION_LABELS

/** Relationships of the usage section are one line each; the ids of the unfolded ones are kept per selected element. */
const expandedRelIds = ref<Set<string>>(new Set())
function isRelExpanded(id: string): boolean {
  return expandedRelIds.value.has(id)
}
function toggleRel(id: string) {
  const next = new Set(expandedRelIds.value)
  if (next.has(id)) next.delete(id)
  else next.add(id)
  expandedRelIds.value = next
}
watch(
  () => workspace.selectedElementId,
  () => {
    expandedRelIds.value = new Set()
  },
)

/** Open/closed state is kept per person and type (element type, "Relationship", "View"). */
const sectionTypeKey = computed(() => {
  if (workspace.selectedElement) return workspace.selectedElement.elementType
  if (selectedEdgeRelationship.value) return 'Relationship'
  return 'View'
})
const sectionState = ref<InspectorSectionState>({})

watch(
  [() => auth.user?.id ?? null, sectionTypeKey],
  ([userId, typeKey]) => {
    sectionState.value = loadSectionState(userId, typeKey)
  },
  { immediate: true },
)

function isOpen(id: InspectorSectionId): boolean {
  return isSectionOpen(sectionState.value, id)
}

function setSectionOpen(id: InspectorSectionId, open: boolean) {
  sectionState.value = { ...sectionState.value, [id]: open }
  saveSectionState(auth.user?.id ?? null, sectionTypeKey.value, sectionState.value)
}

function toggleSection(id: InspectorSectionId) {
  setSectionOpen(id, !isOpen(id))
}

/** Jump bar: opens the section and scrolls it to the top edge (MO-41). Inputs are kept (MO-44). */
async function jumpToSection(id: string) {
  const sectionId = id as InspectorSectionId
  if (!isOpen(sectionId)) setSectionOpen(sectionId, true)
  await nextTick()
  const section = document.getElementById(`inspector-section-${id}`)
  const container = section?.closest<HTMLElement>('.inspector-scroll')
  if (!section || !container) return
  // The jump bar is sticky and wraps onto several lines, so its real height is the offset
  const navHeight = container.querySelector<HTMLElement>('.inspector-section-nav')?.offsetHeight ?? 0
  const top =
    section.getBoundingClientRect().top - container.getBoundingClientRect().top + container.scrollTop - navHeight
  container.scrollTo({ top: Math.max(0, top), behavior: 'smooth' })
}

// ─── Layout of the panel: next to the content, as icon bar, or as overlay (PF-42, PF-52) ─────────

/** Detail page: the panel is an icon bar; unless it is pinned it opens as overlay on top of the content. */
const railMode = computed(() => props.portfolioMode && props.detailMode && !portfolioPrefs.contextPinned)
const overlayMode = computed(() => props.portfolioMode && (railMode.value || props.compact))
const overlayOpen = ref(false)
const panelVisible = computed(() => !overlayMode.value || overlayOpen.value)
const canPin = computed(() => props.portfolioMode && props.detailMode)

watch(overlayMode, (active) => {
  if (!active) overlayOpen.value = false
})

// Narrow work area: choosing a row opens the panel on top of the list; Esc or the close button hides it again
watch(
  () => workspace.selectedElementId,
  (id) => {
    if (props.portfolioMode && props.compact && !props.detailMode && id) overlayOpen.value = true
    if (!id && !railMode.value) overlayOpen.value = false
  },
)

function openFromRail(tab: 'properties' | 'comments' | 'analysis' | 'ai') {
  workspace.setInspectorTab(tab)
  overlayOpen.value = true
}

function closeOverlay() {
  overlayOpen.value = false
}

/** Esc closes the overlay wherever the focus is (e.g. still on the selected row of the list), NF-02. */
function onWindowEscape(event: KeyboardEvent) {
  if (event.key === 'Escape' && overlayMode.value && overlayOpen.value && !event.defaultPrevented) closeOverlay()
}
onMounted(() => window.addEventListener('keydown', onWindowEscape))
onBeforeUnmount(() => window.removeEventListener('keydown', onWindowEscape))

function togglePin() {
  portfolioPrefs.contextPinned = !portfolioPrefs.contextPinned
  overlayOpen.value = false
}

// A section requested from elsewhere (e.g. the owner on the portfolio detail page) opens the panel there
watch(
  () => workspace.inspectorSectionRequest,
  async (request) => {
    if (!request) return
    if (overlayMode.value) overlayOpen.value = true
    await nextTick()
    await jumpToSection(request.section)
  },
)

// Key figures of the current filtering for the portfolio without a selection (PF-45)
const portfolioSummary = computed(() => {
  if (!props.portfolioMode || props.areaHint) return null
  const technologies = String(route.name ?? '').includes('technolog')
  if (technologies) {
    const list = portfolioFilters.filteredTechnologies.value
    return {
      kind: 'technologies' as const,
      total: list.length,
      all: workspace.portfolioTechnologies.length,
      needs: portfolioFilters.technologyNeedsCount.value,
      byRecommendation: [] as Array<{ label: string; color: string; count: number }>,
    }
  }
  const list = portfolioFilters.filteredApplications.value
  const cfg = workspace.portfolioConfig
  const byRecommendation = cfg
    ? (
        [
          ['Invest', cfg.invest],
          ['Migrate', cfg.migrate],
          ['Sustain', cfg.sustain],
          ['Retire', cfg.retire],
        ] as const
      ).map(([key, style]) => ({
        label: style.label,
        color: style.pointColor,
        count: list.filter((i) => i.effectiveRecommendation === key).length,
      }))
    : []
  return {
    kind: 'applications' as const,
    total: list.length,
    all: workspace.portfolioItems.length,
    needs: portfolioFilters.applicationNeedsCount.value,
    byRecommendation,
  }
})

const selectedElementHasNotation = computed(() => {
  const el = workspace.selectedElement
  if (!el) return false
  return (
    selectedElementIsBpmn.value ||
    selectedElementIsUml.value ||
    Boolean(el.stereotype) ||
    Boolean(selectedElementMeta.value?.supportsAttributes) ||
    (el.attributes?.length ?? 0) > 0 ||
    Boolean(selectedElementMeta.value?.supportsOperations) ||
    (el.operations?.length ?? 0) > 0
  )
})

/** Sections an element actually has; sections without content are left out (MO-40). */
const elementSectionSet = computed(() => {
  const el = workspace.selectedElement
  const present = new Set<InspectorSectionId>()
  if (!el) return present
  present.add('identity')
  present.add('description')
  if (isOwnerRelevantElementType(el.elementType)) present.add('ownership')
  if (selectedElementHasNotation.value) present.add('notation')
  if (selectedElementHasPortfolioLink.value || el.elementType === 'ArchiMate_ImplementationEvent') {
    present.add('data')
  }
  if (el.catalogReference || workspace.canEditPackage(el.packageId)) present.add('catalog')
  if (canEditSelectedElement.value || formTags.value.length > 0) present.add('tags')
  present.add('usage')
  if (workspace.selectedNode) present.add('layout')
  return present
})

const relationshipHasNotation = computed(() => {
  if (!selectedEdgeRelationship.value) return false
  return (
    relType.value === 'Access' ||
    relType.value === 'Influence' ||
    relType.value === 'Association' ||
    relType.value === 'SequenceFlow' ||
    showEdgeUmlMultiplicity.value ||
    (selectedEdgeNotationMode.value !== 'ArchiMate' && selectedEdgeNotationMode.value !== 'BPMN') ||
    Boolean(relStereotype.value)
  )
})

const navSections = computed(() => {
  let order: readonly InspectorSectionId[] = []
  if (workspace.selectedElement) {
    order = ELEMENT_SECTION_ORDER.filter((id) => elementSectionSet.value.has(id))
  } else if (selectedEdgeRelationship.value) {
    order = RELATIONSHIP_SECTION_ORDER.filter(
      (id) =>
        id === 'identity' ||
        id === 'description' ||
        (id === 'notation' && relationshipHasNotation.value) ||
        (id === 'layout' && Boolean(workspace.selectedEdge)),
    )
  } else if (workspace.activeView) {
    order = VIEW_SECTION_ORDER
  }
  return order.map((id) => ({ id, label: INSPECTOR_SECTION_LABELS[id] }))
})
</script>

<template>
  <!-- Detail page: icon bar of the context panel (PF-42) -->
  <nav v-if="railMode" class="inspector-rail" aria-label="Kontextpanel">
    <button
      type="button"
      class="rail-btn"
      :class="{ active: overlayOpen && workspace.inspectorTab === 'properties' }"
      title="Eigenschaften"
      aria-label="Eigenschaften"
      @click="openFromRail('properties')"
    >
      <Info :size="16" />
    </button>
    <button
      v-if="workspace.canComment && activeCommentTarget"
      type="button"
      class="rail-btn"
      :class="{ active: overlayOpen && workspace.inspectorTab === 'comments' }"
      title="Kommentare"
      aria-label="Kommentare"
      @click="openFromRail('comments')"
    >
      <MessageSquare :size="16" />
      <span v-if="activeTargetOpenCommentCount > 0" class="rail-dot" />
    </button>
    <button
      v-if="!workspace.isEmpty"
      type="button"
      class="rail-btn"
      :class="{ active: overlayOpen && workspace.inspectorTab === 'analysis' }"
      title="Auswirkung"
      aria-label="Auswirkung"
      @click="openFromRail('analysis')"
    >
      <Activity :size="16" />
    </button>
    <button
      type="button"
      class="rail-btn"
      :class="{ active: overlayOpen && workspace.inspectorTab === 'ai' }"
      title="KI-Chat"
      aria-label="KI-Chat"
      @click="openFromRail('ai')"
    >
      <Sparkles :size="16" />
    </button>
    <span class="rail-spacer" />
    <button type="button" class="rail-btn" title="Kontextpanel anheften" aria-label="Kontextpanel anheften" @click="togglePin">
      <Pin :size="15" />
    </button>
  </nav>

  <aside
    v-show="panelVisible"
    class="inspector-panel"
    :class="{ resizing: isResizing, overlay: overlayMode, 'with-rail': railMode }"
    :style="{ width: `${panelWidth}px` }"
    :aria-label="overlayMode ? 'Kontextpanel' : undefined"
    @keydown.esc="overlayMode && closeOverlay()"
  >
    <div v-if="overlayMode || canPin" class="overlay-bar">
      <span class="overlay-title">Kontext</span>
      <button
        v-if="canPin"
        type="button"
        class="icon-btn"
        :title="portfolioPrefs.contextPinned ? 'Anheftung lösen' : 'Anheften'"
        :aria-label="portfolioPrefs.contextPinned ? 'Anheftung lösen' : 'Anheften'"
        :aria-pressed="portfolioPrefs.contextPinned"
        @click="togglePin"
      >
        <component :is="portfolioPrefs.contextPinned ? PinOff : Pin" :size="14" />
      </button>
      <button v-if="overlayMode" type="button" class="icon-btn" title="Schliessen (Esc)" aria-label="Kontextpanel schliessen" @click="closeOverlay">
        <X :size="14" />
      </button>
    </div>

    <div
      class="inspector-resize-handle"
      role="separator"
      aria-orientation="vertical"
      aria-label="Breite des Seitenpanels anpassen"
      :aria-valuemin="MIN_INSPECTOR_WIDTH"
      :aria-valuemax="getMaxInspectorWidth()"
      :aria-valuenow="panelWidth"
      tabindex="0"
      title="Ziehen zum Ändern der Breite (Doppelklick zum Zurücksetzen)"
      @pointerdown="onResizePointerDown"
      @dblclick="resetPanelWidth"
      @keydown="onResizeHandleKeyDown"
    >
      <span class="resize-handle-grip" />
    </div>

    <div
      v-if="workspace.project"
      class="inspector-tabs"
      role="tablist"
    >
      <button
        type="button"
        role="tab"
        class="inspector-tab-btn"
        :class="{ active: workspace.inspectorTab === 'properties' }"
        :aria-selected="workspace.inspectorTab === 'properties'"
        @click="workspace.setInspectorTab('properties')"
      >
        Eigenschaften
      </button>
      <button
        v-if="workspace.canComment && activeCommentTarget"
        type="button"
        role="tab"
        class="inspector-tab-btn"
        :class="{ active: workspace.inspectorTab === 'comments' }"
        :aria-selected="workspace.inspectorTab === 'comments'"
        @click="workspace.setInspectorTab('comments')"
      >
        <MessageSquare :size="12" />
        Kommentare
        <span
          v-if="activeTargetOpenCommentCount > 0"
          class="tab-dot"
          role="img"
          aria-label="Offene Threads"
          title="Offene Threads"
        />
      </button>
      <button
        v-if="!workspace.isEmpty"
        type="button"
        role="tab"
        class="inspector-tab-btn analysis-tab-btn"
        :class="{
          active: workspace.inspectorTab === 'analysis',
          'has-impact': workspace.hasActiveImpactOverlay,
        }"
        :aria-selected="workspace.inspectorTab === 'analysis'"
        title="Auswirkung"
        @click="workspace.setInspectorTab('analysis')"
      >
        <Activity :size="12" />
        Auswirkung
      </button>
      <button
        type="button"
        role="tab"
        class="inspector-tab-btn ai-tab-btn"
        :class="{ active: workspace.inspectorTab === 'ai' }"
        :aria-selected="workspace.inspectorTab === 'ai'"
        @click="workspace.setInspectorTab('ai')"
      >
        <Sparkles :size="12" />
        KI-Chat
      </button>
    </div>

    <!-- Embedded AI Chat Tab (full height, manages its own scroll) -->
    <div v-if="workspace.inspectorTab === 'ai' && workspace.project" class="inspector-ai-host">
      <ModelChatPanel @open-mcp="emit('open-mcp')" />
    </div>

    <!-- Embedded Analysis & Consistency Check Tab -->
    <div v-else-if="workspace.inspectorTab === 'analysis' && workspace.project" class="inspector-ai-host">
      <AnalysisDrawer
        embedded
        :initial-tab="workspace.analysisTabRequest?.tab ?? 'impact'"
        :initial-element-id="workspace.analysisTabRequest?.elementId"
        @switch-to-diagrams="emit('switch-to-diagrams')"
      />
    </div>

    <div v-else class="inspector-scroll">
      <!-- 0. Comments Tab (Editor & Commenter only) -->
      <CommentThreadPanel
        v-if="showCommentsTab && activeCommentTarget"
        :target-type="activeCommentTarget.targetType"
        :target-id="activeCommentTarget.targetId"
        :target-label="activeCommentTarget.label"
      />

      <!-- 1. Selected Element Inspector -->
      <template v-else-if="workspace.selectedElement">
        <InspectorSectionNav :sections="navSections" @jump="jumpToSection" />

        <!-- 1. Identität -->
        <InspectorSection
          id="identity"
          :title="SECTION_LABELS.identity"
          :open="isOpen('identity')"
          @toggle="toggleSection('identity')"
        >
          <template #actions>
            <button
              class="icon-btn"
              type="button"
              title="ID kopieren"
              aria-label="ID kopieren"
              @click="copyUuid(workspace.selectedElement!.id)"
            >
              <Check v-if="copiedUuid" :size="13" class="ok-icon" />
              <Copy v-else :size="13" />
            </button>
          </template>

          <div class="meta-top">
            <div class="meta-top-bar">
              <span
                class="badge type-badge-archi"
                :style="
                  selectedElementPalette
                    ? {
                        background: selectedElementPalette.header,
                        color: selectedElementPalette.text,
                        borderColor: selectedElementPalette.border,
                      }
                    : undefined
                "
              >
                <ArchiMateIcon :type="workspace.selectedElement.elementType" :size="13" />
                {{ ELEMENT_TYPE_META[workspace.selectedElement.elementType].label }}
              </span>

              <button
                class="btn btn-xs btn-secondary"
                type="button"
                title="Auswirkung dieses Elements analysieren"
                @click="emit('open-impact', workspace.selectedElement.id)"
              >
                <Activity :size="12" /> Auswirkung
              </button>
            </div>

            <div
              v-if="workspace.canEdit && !canEditSelectedElement && selectedElementOwner?.teamName"
              class="foreign-owner-notice"
            >
              <Building2 :size="13" />
              <span>
                Stammelement gepflegt von <strong>{{ selectedElementOwner.teamName }}</strong> –
                Stammdaten schreibgeschützt, Darstellung in deiner View &amp; Beziehungen anpassbar.
              </span>
            </div>
          </div>

          <fieldset :disabled="!canEditSelectedElement" class="inspector-fieldset">
            <div class="form-group">
              <label class="form-label" for="insp-title">Titel *</label>
              <input
                id="insp-title"
                v-model="formTitle"
                type="text"
                class="form-input"
                required
                @input="markDirty"
                @keydown.enter.prevent="saveElement"
              />
            </div>

            <div class="form-group">
              <label class="form-label" for="insp-alias">Alias</label>
              <input
                id="insp-alias"
                v-model="formAlias"
                type="text"
                class="form-input"
                placeholder="z. B. GPM"
                @input="markDirty"
                @keydown.enter.prevent="saveElement"
              />
            </div>

            <div v-if="packageSelectOptions.length > 0" class="form-group">
              <label class="form-label" for="insp-el-pkg">Package</label>
              <select
                id="insp-el-pkg"
                v-model="formPackageId"
                class="form-select"
                :disabled="!workspace.canManageElement(workspace.selectedElement?.id)"
                @change="markDirty"
              >
                <option v-for="opt in packageSelectOptions" :key="opt.id" :value="opt.id">
                  {{ opt.label }}
                </option>
              </select>
            </div>

          </fieldset>
        </InspectorSection>

        <!-- Verwendung: Views und Beziehungen, gleich unter der Identität (auch ausserhalb eines Diagramms hilfreich) -->
        <InspectorSection
          id="usage"
          :title="SECTION_LABELS.usage"
          :open="isOpen('usage')"
          @toggle="toggleSection('usage')"
        >
          <template #actions>
            <button
              v-if="!workspace.selectedNode && workspace.activeViewId && workspace.canEditActiveViewContent"
              class="btn btn-xs btn-secondary"
              type="button"
              title="Element in aktiver View platzieren"
              @click="placeSelectedElementInActiveView"
            >
              <MapPin :size="12" /> Platzieren
            </button>
            <button
              v-if="workspace.canEdit"
              class="btn btn-xs btn-primary"
              type="button"
              @click="emit('create-relationship', { sourceElementId: workspace.selectedElement!.id })"
            >
              <Plus :size="12" /> Beziehung anlegen
            </button>
          </template>

          <div class="usage-subhead">
            <LayoutGrid :size="13" />
            Darstellungen in Views ({{ elementViews.length }})
          </div>
          <div v-if="elementViews.length === 0" class="empty-hint">
            Dieses Element ist derzeit in keiner View platziert.
          </div>
          <div v-else class="chip-list">
            <button
              v-for="v in elementViews"
              :key="v.id"
              type="button"
              class="view-jump-btn"
              :class="{ current: v.id === workspace.activeViewId }"
              :title="workspace.getPackagePathLabel(v.packageId)"
              @click="workspace.jumpToElementInView(v.id, workspace.selectedElement!.id)"
            >
              <span class="jump-name">{{ v.name }}</span>
              <ExternalLink :size="12" />
            </button>
          </div>

          <div class="usage-subhead usage-subhead-spaced">
            <GitBranch :size="13" />
            Beziehungen &amp; Verknüpfungen ({{ elementRelationships.length }})
          </div>
          <div v-if="elementRelationships.length === 0" class="empty-hint">
            Noch keine Beziehungen oder Verknüpfungen hinterlegt.
          </div>

          <div v-else class="rel-list">
            <div
              v-for="item in elementRelationships"
              :key="item.relationship.id"
              class="rel-card"
              :class="{ cross: item.isCrossNotation, expanded: isRelExpanded(item.relationship.id) }"
            >
              <!-- One line per relationship; details unfold on demand -->
              <div class="rel-line">
                <button
                  type="button"
                  class="rel-toggle"
                  :aria-expanded="isRelExpanded(item.relationship.id)"
                  :aria-controls="`rel-details-${item.relationship.id}`"
                  :title="isRelExpanded(item.relationship.id) ? 'Details einklappen' : 'Details anzeigen'"
                  @click="toggleRel(item.relationship.id)"
                >
                  <ChevronRight :size="13" class="rel-chevron" />
                  <ArrowUpRight v-if="item.direction === 'outgoing'" :size="13" class="dir-icon" aria-label="ausgehend" />
                  <ArrowDownLeft v-else :size="13" class="dir-icon" aria-label="eingehend" />
                  <span class="rel-type">{{ item.relationship.relationshipType }}</span>
                  <span class="rel-line-target">{{ item.otherElement?.title ?? '–' }}</span>
                  <Link2 v-if="item.isCrossNotation" :size="11" class="rel-cross-icon" aria-label="Cross-Notation" />
                </button>
                <button
                  v-if="workspace.canComment && workspace.getOpenCommentCount('Relationship', item.relationship.id) > 0"
                  class="rel-comment-btn has-comments"
                  type="button"
                  title="Kommentare zu dieser Beziehung öffnen"
                  @click="workspace.openCommentsForTarget('Relationship', item.relationship.id)"
                >
                  <MessageSquare :size="12" />
                  <span>{{ workspace.getOpenCommentCount('Relationship', item.relationship.id) }}</span>
                </button>
              </div>

              <div v-if="isRelExpanded(item.relationship.id)" :id="`rel-details-${item.relationship.id}`" class="rel-details">
                <div v-if="item.isCrossNotation" class="rel-detail-badge">
                  <span class="badge badge-mixed"><Link2 :size="10" /> Cross-Notation</span>
                </div>

                <div v-if="item.relationship.name || item.relationship.stereotype || item.relationship.sourceMultiplicity || item.relationship.targetMultiplicity" class="rel-name">
                  <span v-if="item.relationship.stereotype" class="rel-stereo-tag">
                    {{ formatUmlStereotype(item.relationship.stereotype) }}
                  </span>
                  <span v-if="item.relationship.name">„{{ item.relationship.name }}“</span>
                  <span
                    v-if="item.relationship.sourceMultiplicity || item.relationship.targetMultiplicity"
                    class="rel-mult-tag"
                  >
                    [{{ item.relationship.sourceMultiplicity || '·' }} → {{ item.relationship.targetMultiplicity || '·' }}]
                  </span>
                </div>

                <div v-if="item.otherElement" class="rel-target">
                  <button
                    type="button"
                    class="target-link"
                    @click="workspace.selectElement(item.otherElement.id)"
                  >
                    <strong>{{ item.otherElement.title }}</strong>
                    <span v-if="item.otherElement.alias" class="alias-mini">
                      {{ item.otherElement.alias }}
                    </span>
                  </button>
                  <div class="target-meta">
                    {{ ELEMENT_TYPE_META[item.otherElement.elementType].shortLabel }} ·
                    {{ workspace.getPackagePathLabel(item.otherElement.packageId) }}
                  </div>

                  <div v-if="item.otherElementViews.length > 0" class="target-views">
                    <span class="tv-label">Views:</span>
                    <button
                      v-for="tv in item.otherElementViews"
                      :key="tv.id"
                      type="button"
                      class="tv-pill"
                      @click="workspace.jumpToElementInView(tv.id, item.otherElement!.id)"
                    >
                      {{ tv.name }}
                      <ExternalLink :size="10" />
                    </button>
                  </div>
                </div>

                <div class="rel-top-actions rel-detail-actions">
                  <button
                    v-if="workspace.canComment && workspace.getOpenCommentCount('Relationship', item.relationship.id) === 0"
                    class="rel-comment-btn"
                    type="button"
                    title="Kommentare zu dieser Beziehung öffnen"
                    @click="workspace.openCommentsForTarget('Relationship', item.relationship.id)"
                  >
                    <MessageSquare :size="12" /> Kommentieren
                  </button>
                  <button
                    v-if="workspace.canEdit"
                    class="icon-btn danger"
                    type="button"
                    title="Beziehung löschen"
                    @click="handleDeleteRelationship(item.relationship.id)"
                  >
                    <Trash2 :size="13" />
                  </button>
                </div>
              </div>
            </div>
          </div>
        </InspectorSection>

        <!-- 2. Beschreibung & Notizen -->
        <InspectorSection
          id="description"
          :title="SECTION_LABELS.description"
          :open="isOpen('description')"
          @toggle="toggleSection('description')"
        >
          <fieldset :disabled="!canEditSelectedElement" class="inspector-fieldset">
            <div class="form-group">
              <label class="form-label" for="insp-desc">Beschreibung</label>
              <textarea
                id="insp-desc"
                v-model="formDescription"
                class="form-textarea"
                placeholder="Fachliche / technische Beschreibung …"
                @input="markDirty"
              />
            </div>

            <div class="form-group">
              <MarkdownNotesField
                id="insp-notes"
                v-model="formNotes"
                :entity-key="formElementId"
                :readonly="!canEditSelectedElement"
                @update:model-value="markDirty"
              />
            </div>

          </fieldset>
        </InspectorSection>

        <!-- 3. Verantwortung -->
        <InspectorSection
          v-if="elementSectionSet.has('ownership')"
          id="ownership"
          :title="SECTION_LABELS.ownership"
          :open="isOpen('ownership')"
          @toggle="toggleSection('ownership')"
        >
          <EntityOwnershipPanel
            :key="`own-el-${workspace.selectedElement.id}`"
            entity-kind="Element"
            :entity-id="workspace.selectedElement.id"
          />
        </InspectorSection>

        <!-- 4. Notation -->
        <InspectorSection
          v-if="elementSectionSet.has('notation')"
          id="notation"
          :title="SECTION_LABELS.notation"
          :open="isOpen('notation')"
          @toggle="toggleSection('notation')"
        >
          <fieldset :disabled="!canEditSelectedElement" class="inspector-fieldset">
            <!-- BPMN 2.0.2 Properties -->
            <div v-if="selectedElementIsBpmn" class="uml-rel-ends-box" style="margin-bottom: 10px">
              <div class="uml-rel-ends-title">BPMN-Eigenschaften</div>

              <div v-if="selectedElementIsBpmnEvent" class="form-group">
                <label class="form-label" for="insp-bpmn-ev">Event-Trigger</label>
                <select
                  id="insp-bpmn-ev"
                  v-model="formBpmnEventDef"
                  class="form-select"
                  @change="markDirty"
                >
                  <option v-for="ed in allowedSelectedBpmnEventDefs" :key="ed" :value="ed">
                    {{ BPMN_EVENT_DEFINITION_LABELS[ed] }}
                  </option>
                </select>
              </div>

              <div
                v-if="
                  workspace.selectedElement.elementType === 'BPMN_StartEvent' ||
                  workspace.selectedElement.elementType === 'BPMN_BoundaryEvent'
                "
                class="form-group"
              >
                <label class="rel-checkbox">
                  <input
                    v-model="formBpmnIsInterrupting"
                    type="checkbox"
                    @change="markDirty"
                  />
                  <span>Unterbrechend (Interrupting)</span>
                </label>
              </div>

              <div v-if="selectedElementIsBpmnActivity" class="form-group">
                <label class="form-label" for="insp-bpmn-loop">Schleifen- / Multi-Instanz-Marker</label>
                <select
                  id="insp-bpmn-loop"
                  v-model="formBpmnLoop"
                  class="form-select"
                  @change="markDirty"
                >
                  <option v-for="lc in ALL_BPMN_LOOP_CHARACTERISTICS" :key="lc" :value="lc">
                    {{ BPMN_LOOP_CHARACTERISTIC_LABELS[lc] }}
                  </option>
                </select>
              </div>

              <div v-if="selectedElementIsBpmnActivity" class="form-group">
                <label class="rel-checkbox">
                  <input
                    v-model="formBpmnIsForCompensation"
                    type="checkbox"
                    @change="markDirty"
                  />
                  <span>Kompensations-Aktivität («)</span>
                </label>
              </div>

              <div v-if="selectedElementIsBpmnSubProcess" class="form-group">
                <label class="rel-checkbox">
                  <input v-model="formBpmnIsAdHoc" type="checkbox" @change="markDirty" />
                  <span>Ad-Hoc Sub-Prozess (~)</span>
                </label>
              </div>

              <div
                v-if="
                  selectedElementIsBpmnSubProcess ||
                  workspace.selectedElement.elementType === 'BPMN_Pool'
                "
                class="form-group"
              >
                <label class="rel-checkbox">
                  <input v-model="formBpmnIsExpanded" type="checkbox" @change="markDirty" />
                  <span>
                    {{
                      workspace.selectedElement.elementType === 'BPMN_Pool'
                        ? 'White-Box Pool (aufgeklappt)'
                        : 'Aufgeklappt (Container)'
                    }}
                  </span>
                </label>
              </div>

              <div v-if="selectedElementIsBpmnData" class="form-group">
                <label class="form-label" for="insp-bpmn-state">Daten-Zustand</label>
                <input
                  id="insp-bpmn-state"
                  v-model="formBpmnDataState"
                  type="text"
                  maxlength="100"
                  class="form-input"
                  placeholder="z. B. geprüft"
                  @input="markDirty"
                />
              </div>

              <div
                v-if="
                  workspace.selectedElement.elementType === 'BPMN_DataObject' ||
                  workspace.selectedElement.elementType === 'BPMN_DataInput' ||
                  workspace.selectedElement.elementType === 'BPMN_DataOutput'
                "
                class="form-group"
                style="margin-bottom: 0"
              >
                <label class="rel-checkbox">
                  <input v-model="formBpmnIsCollection" type="checkbox" @change="markDirty" />
                  <span>Collection (|||)</span>
                </label>
              </div>
            </div>

            <!-- UML 2.5.1 Stereotype & Compartments -->
            <div v-if="selectedElementIsUml || workspace.selectedElement.stereotype" class="form-group">
              <label class="form-label" for="insp-stereo">UML-Stereotyp</label>
              <input
                id="insp-stereo"
                v-model="formStereotype"
                type="text"
                maxlength="100"
                class="form-input"
                :placeholder="selectedElementMeta?.stereotype || 'z. B. «entity», «service»'"
                @input="markDirty"
              />
            </div>

            <div
              v-if="
                selectedElementMeta?.supportsAttributes ||
                (workspace.selectedElement.attributes?.length ?? 0) > 0
              "
              class="form-group"
            >
              <label class="form-label" for="insp-attrs">
                {{ selectedElementMeta?.attributesLabel || 'Attribute' }} (1 Zeile / Eintrag)
              </label>
              <textarea
                id="insp-attrs"
                v-model="formAttributesText"
                class="form-textarea mono-textarea"
                rows="3"
                placeholder="- id: UUID&#10;- name: String"
                @input="markDirty"
              />
            </div>

            <div
              v-if="
                selectedElementMeta?.supportsOperations ||
                (workspace.selectedElement.operations?.length ?? 0) > 0
              "
              class="form-group"
            >
              <label class="form-label" for="insp-ops">
                {{ selectedElementMeta?.operationsLabel || 'Operationen' }} (1 Zeile / Eintrag)
              </label>
              <textarea
                id="insp-ops"
                v-model="formOperationsText"
                class="form-textarea mono-textarea"
                rows="3"
                placeholder="+ execute(): void"
                @input="markDirty"
              />
            </div>

          </fieldset>
        </InspectorSection>

        <!-- 5. Fachdaten -->
        <InspectorSection
          v-if="elementSectionSet.has('data')"
          id="data"
          :title="SECTION_LABELS.data"
          :open="isOpen('data')"
          @toggle="toggleSection('data')"
        >
        <div v-if="selectedElementHasPortfolioLink && workspace.selectedElement" class="portfolio-compact-row">
          <div class="portfolio-compact-left">
            <PieChart :size="13" class="portfolio-compact-icon" />
            <span class="portfolio-compact-label">Portfolio</span>
            <span
              v-if="selectedElementIsApplicationComponent && selectedPortfolioItem"
              class="portfolio-mini-badge"
              :style="{
                background: getRecommendationStyle(
                  selectedPortfolioItem.effectiveRecommendation,
                  workspace.portfolioConfig,
                ).bgColor,
                color: getRecommendationStyle(
                  selectedPortfolioItem.effectiveRecommendation,
                  workspace.portfolioConfig,
                ).pointColor,
                borderColor: getRecommendationStyle(
                  selectedPortfolioItem.effectiveRecommendation,
                  workspace.portfolioConfig,
                ).pointColor,
              }"
            >
              {{
                getRecommendationStyle(
                  selectedPortfolioItem.effectiveRecommendation,
                  workspace.portfolioConfig,
                ).label
              }}
            </span>
            <span
              v-else-if="
                selectedElementIsPortfolioTechnology &&
                workspace.selectedElement.technologyStandardStatus
              "
              class="portfolio-tech-pill"
            >
              {{ TECHNOLOGY_STANDARD_STATUS_LABELS[workspace.selectedElement.technologyStandardStatus] }}
            </span>
          </div>

          <button
            type="button"
            class="btn btn-xs btn-secondary"
            @click="emit('open-portfolio-matrix', workspace.selectedElement.id)"
          >
            Im Portfolio öffnen <ExternalLink :size="11" />
          </button>
        </div>


          <SynchronizationPointSection
            v-if="workspace.selectedElement.elementType === 'ArchiMate_ImplementationEvent'"
            :key="`sync-${workspace.selectedElement.id}`"
            :element-id="workspace.selectedElement.id"
            :pending-title="formTitle"
          />
        </InspectorSection>

        <!-- 6. Katalog -->
        <InspectorSection
          v-if="elementSectionSet.has('catalog')"
          id="catalog"
          :title="SECTION_LABELS.catalog"
          :open="isOpen('catalog')"
          @toggle="toggleSection('catalog')"
        >
          <div v-if="workspace.selectedElement.catalogReference" class="catalog-reference-head">
            <span>
              {{ workspace.selectedElement.catalogReference.publisher }} · Version
              {{ workspace.selectedElement.catalogReference.version }}
              {{ workspace.selectedElement.catalogReference.deprecated ? ' · Auslaufend' : '' }}
            </span>
            <button
              v-if="workspace.canEditPackage(workspace.selectedElement.packageId)"
              class="btn btn-xs btn-secondary"
              type="button"
              @click="emit('open-publication')"
            >
              Referenz verwalten
            </button>
          </div>
          <button
            v-else-if="workspace.canEditPackage(workspace.selectedElement.packageId)"
            class="btn btn-xs btn-secondary"
            type="button"
            @click="emit('open-publication')"
          >
            Veröffentlichung verwalten
          </button>
          <CatalogReferenceUsage
            v-if="workspace.selectedElement.catalogReference"
            :key="workspace.selectedElement.id"
            :project-id="workspace.selectedElement.projectId"
            :reference-id="workspace.selectedElement.id"
          />
          <PublicPortfolioProfile
            v-if="
              workspace.selectedElement.catalogReference &&
              workspace.selectedElement.elementType === 'ArchiMate_ApplicationComponent'
            "
            :profile="workspace.selectedElement.catalogReference"
            :purpose="workspace.selectedElement.description"
          />
        </InspectorSection>

        <!-- 7. Tags -->
        <InspectorSection
          v-if="elementSectionSet.has('tags')"
          id="tags"
          :title="SECTION_LABELS.tags"
          :open="isOpen('tags')"
          @toggle="toggleSection('tags')"
        >
          <template #actions>
            <button v-if="canEditSelectedElement" class="btn btn-xs btn-secondary" type="button" @click="addTagRow">
              <Plus :size="12" /> Tag
            </button>
          </template>
          <fieldset :disabled="!canEditSelectedElement" class="inspector-fieldset">
            <div class="form-group" style="margin-bottom: 0">
              <div v-if="formTags.length === 0" class="form-hint">Keine Tags gepflegt.</div>
              <div v-else class="tag-editor">
                <div v-for="(tag, idx) in formTags" :key="idx" class="tag-row">
                  <input
                    v-model="tag.key"
                    type="text"
                    class="form-input tag-input"
                    placeholder="Schlüssel"
                    @input="markDirty"
                  />
                  <input
                    v-model="tag.value"
                    type="text"
                    class="form-input tag-input"
                    placeholder="Wert"
                    @input="markDirty"
                  />
                  <button v-if="canEditSelectedElement" class="icon-btn danger" type="button" @click="removeTagRow(idx)">
                    <Trash2 :size="13" />
                  </button>
                </div>
              </div>
            </div>

          </fieldset>
        </InspectorSection>

        <!-- 9. Layout (nur bei Auswahl im Canvas) -->
        <InspectorSection
          v-if="elementSectionSet.has('layout') && workspace.selectedNode"
          id="layout"
          :title="SECTION_LABELS.layout"
          :open="isOpen('layout')"
          @toggle="toggleSection('layout')"
        >
          <div class="layout-rows">
            <div v-if="selectedNodeParentLabel" class="coords-row">
              <span>
                Container:
                <strong>{{ selectedNodeParentLabel }}</strong>
              </span>
              <button
                v-if="workspace.canEditActiveViewContent"
                class="btn btn-xs btn-secondary"
                type="button"
                title="Darstellung aus diesem Container lösen (Position bleibt erhalten)"
                @click="detachSelectedNodeFromParent"
              >
                Lösen
              </button>
            </div>

            <div class="coords-row">
              <span>Position in aktiver View:</span>
              <strong>
                x={{ Math.round(workspace.selectedNode.x) }}, y={{ Math.round(workspace.selectedNode.y) }}
              </strong>
            </div>

              <div
                v-if="workspace.selectedNode && selectedNodeIsResizable"
                class="coords-row size-row"
              >
                <span class="size-label">Grösse (px):</span>
                <div v-if="workspace.canEditActiveViewContent" class="size-inputs">
                  <label v-if="!selectedNodeHeightOnly" class="size-field" title="Breite in Pixel">
                    <span>B</span>
                    <input
                      v-model.number="nodeWidthInput"
                      type="number"
                      class="size-input"
                      :min="selectedNodeMinSize.minW"
                      max="2400"
                      step="10"
                      :disabled="savingNodeSize"
                      @change="commitSelectedNodeSize"
                      @keydown.enter.prevent="commitSelectedNodeSize"
                    />
                  </label>
                  <span v-if="!selectedNodeHeightOnly" class="size-sep">×</span>
                  <label class="size-field" title="Höhe in Pixel">
                    <span>H</span>
                    <input
                      v-model.number="nodeHeightInput"
                      type="number"
                      class="size-input"
                      :min="selectedNodeMinSize.minH"
                      max="2400"
                      step="10"
                      :disabled="savingNodeSize"
                      @change="commitSelectedNodeSize"
                      @keydown.enter.prevent="commitSelectedNodeSize"
                    />
                  </label>
                  <button
                    v-if="selectedNodeHasCustomSize"
                    class="btn btn-xs btn-ghost size-reset-btn"
                    type="button"
                    :disabled="savingNodeSize"
                    :title="`Auf Standardgrösse zurücksetzen (${selectedNodeDefaultSize.width} × ${selectedNodeDefaultSize.height} px)`"
                    @click="resetSelectedNodeSize"
                  >
                    <RotateCcw :size="11" /> Standard
                  </button>
                </div>
                <strong v-else>
                  {{ Math.round(workspace.selectedNode.width) }} × {{ Math.round(workspace.selectedNode.height) }}
                </strong>
              </div>

          </div>

          <div v-if="workspace.canEditActiveViewContent" class="layout-remove">
            <button class="btn btn-secondary btn-sm full-width" type="button" @click="removeSelectedNodeOnly">
              <Unlink :size="14" /> Darstellung aus dieser View entfernen
            </button>
            <p class="form-hint">Das Element bleibt im Modell erhalten.</p>
          </div>
        </InspectorSection>

        <div v-if="canEditSelectedElement" class="inspector-save-bar">
          <button
            class="btn btn-primary btn-sm"
            type="button"
            :disabled="!isDirty || savingElement"
            @click="saveElement"
          >
            <Save :size="14" />
            {{ savingElement ? 'Speichert …' : 'Speichern' }}
          </button>
          <button v-if="isDirty" class="btn btn-ghost btn-sm" type="button" @click="discardElementChanges">
            Verwerfen
          </button>
        </div>

        <!-- Danger zone -->
        <div v-if="workspace.canManageElement(workspace.selectedElement?.id)" class="section danger-zone">
          <button
            class="btn btn-danger-outline btn-sm full-width"
            type="button"
            @click="deleteSelectedElement"
          >
            <Trash2 :size="14" /> Element vollständig aus Modell löschen
          </button>
        </div>
      </template>

      <!-- 2. Selected Edge / Relationship Inspector -->
      <template v-else-if="selectedEdgeRelationship">
        <InspectorSectionNav :sections="navSections" @jump="jumpToSection" />

        <InspectorSection
          id="identity"
          :title="SECTION_LABELS.identity"
          :open="isOpen('identity')"
          @toggle="toggleSection('identity')"
        >
          <template #actions>
            <button
              class="icon-btn"
              type="button"
              title="ID kopieren"
              aria-label="ID kopieren"
              @click="copyUuid(selectedEdgeRelationship!.id)"
            >
              <Check v-if="copiedUuid" :size="13" class="ok-icon" />
              <Copy v-else :size="13" />
            </button>
          </template>
          <div class="badge badge-neutral" style="margin-bottom: 10px">
            {{ RELATIONSHIP_TYPE_META[selectedEdgeRelationship.relationshipType].label }}
          </div>

          <div class="edge-endpoints">
            <div class="edge-ep">
              <span class="form-label">Quelle</span>
              <button
                type="button"
                class="target-link"
                @click="workspace.selectElement(selectedEdgeRelationship.sourceElementId)"
              >
                {{
                  workspace.elementById.get(selectedEdgeRelationship.sourceElementId)?.title ??
                  'Unbekannt'
                }}
              </button>
            </div>
            <div class="edge-ep">
              <span class="form-label">Ziel</span>
              <button
                type="button"
                class="target-link"
                @click="workspace.selectElement(selectedEdgeRelationship.targetElementId)"
              >
                {{
                  workspace.elementById.get(selectedEdgeRelationship.targetElementId)?.title ??
                  'Unbekannt'
                }}
              </button>
            </div>
          </div>


          <fieldset :disabled="!workspace.canEdit" class="inspector-fieldset">
            <div class="form-group">
              <label class="form-label" for="insp-rel-type">
                Beziehungstyp
                ({{
                  selectedEdgeNotationMode === 'BPMN'
                    ? 'BPMN'
                    : selectedEdgeNotationMode === 'UML'
                      ? 'UML'
                      : selectedEdgeNotationMode === 'ArchiMate'
                        ? 'ArchiMate'
                        : 'Modellübergreifend'
                }})
              </label>
              <select
                id="insp-rel-type"
                v-model="relType"
                class="form-select"
                @change="relDirty = true"
              >
                <option v-for="rt in allowedSelectedRelTypes" :key="rt" :value="rt">
                  {{ RELATIONSHIP_TYPE_META[rt].label }}
                </option>
              </select>
            </div>

            <div class="form-group">
              <label class="form-label" for="insp-rel-name">Beschriftung</label>
              <input
                id="insp-rel-name"
                v-model="relName"
                type="text"
                class="form-input"
                placeholder="Optionale Beschriftung …"
                @input="relDirty = true"
                @keydown.enter.prevent="saveRelationshipDetails"
              />
            </div>

          </fieldset>
        </InspectorSection>

        <InspectorSection
          id="description"
          :title="SECTION_LABELS.description"
          :open="isOpen('description')"
          @toggle="toggleSection('description')"
        >
          <fieldset :disabled="!workspace.canEdit" class="inspector-fieldset">
            <div class="form-group">
              <label class="form-label" for="insp-rel-desc">Beschreibung</label>
              <textarea
                id="insp-rel-desc"
                v-model="relDescription"
                class="form-textarea"
                placeholder="Optionale Beschreibung …"
                @input="relDirty = true"
              />
            </div>

          </fieldset>
        </InspectorSection>

        <InspectorSection
          v-if="relationshipHasNotation"
          id="notation"
          :title="SECTION_LABELS.notation"
          :open="isOpen('notation')"
          @toggle="toggleSection('notation')"
        >
          <fieldset :disabled="!workspace.canEdit" class="inspector-fieldset">
            <div
              v-if="(selectedEdgeNotationMode !== 'ArchiMate' && selectedEdgeNotationMode !== 'BPMN') || relStereotype"
              class="form-group"
            >
              <label class="form-label" for="insp-rel-stereo">UML-Stereotyp</label>
              <input
                id="insp-rel-stereo"
                v-model="relStereotype"
                type="text"
                maxlength="100"
                class="form-input"
                :placeholder="
                  RELATIONSHIP_TYPE_META[relType].defaultStereotype || 'z. B. «call», «derive»'
                "
                @input="relDirty = true"
              />
            </div>

            <div v-if="relType === 'Access'" class="form-group">
              <label class="form-label" for="insp-rel-access">Zugriffsrichtung (Access Type)</label>
              <select
                id="insp-rel-access"
                v-model="relAccessType"
                class="form-select"
                @change="relDirty = true"
              >
                <option v-for="at in ALL_ACCESS_TYPES" :key="at" :value="at">
                  {{ ACCESS_TYPE_LABELS[at] }}
                </option>
              </select>
            </div>

            <div v-else-if="relType === 'Influence'" class="form-group">
              <label class="form-label" for="insp-rel-mod">Einflussstärke (Modifier)</label>
              <div class="rel-mod-row">
                <input
                  id="insp-rel-mod"
                  v-model="relInfluenceModifier"
                  type="text"
                  maxlength="20"
                  class="form-input"
                  placeholder="z. B. + oder -"
                  @input="relDirty = true"
                />
                <div class="rel-presets">
                  <button
                    v-for="p in influencePresets"
                    :key="p"
                    type="button"
                    class="btn btn-xs"
                    :class="relInfluenceModifier === p ? 'btn-primary' : 'btn-secondary'"
                    @click="
                      relInfluenceModifier = relInfluenceModifier === p ? '' : p;
                      relDirty = true
                    "
                  >
                    {{ p }}
                  </button>
                </div>
              </div>
            </div>

            <div v-else-if="relType === 'Association'" class="form-group">
              <label class="rel-checkbox">
                <input
                  v-model="relIsDirected"
                  type="checkbox"
                  @change="relDirty = true"
                />
                <span v-if="selectedEdgeNotationMode === 'UML' || selectedEdgeNotationMode === 'BPMN'">
                  Gerichtete Assoziation (offene Pfeilspitze)
                </span>
                <span v-else>Gerichtete Assoziation (Halbpfeil)</span>
              </label>
            </div>

            <div v-else-if="relType === 'SequenceFlow'" class="uml-rel-ends-box" style="margin-bottom: 10px">
              <div class="uml-rel-ends-title">BPMN Sequence Flow</div>
              <div class="form-group" style="margin-bottom: 8px">
                <label class="rel-checkbox">
                  <input
                    v-model="relIsDefaultFlow"
                    type="checkbox"
                    @change="
                      relIsDefaultFlow && (relConditionExpression = '');
                      relDirty = true
                    "
                  />
                  <span>Standardfluss (Default Flow /)</span>
                </label>
              </div>
              <div v-if="!relIsDefaultFlow" class="form-group" style="margin-bottom: 0">
                <label class="form-label" for="insp-rel-cond">Bedingungsausdruck (◇)</label>
                <input
                  id="insp-rel-cond"
                  v-model="relConditionExpression"
                  type="text"
                  maxlength="500"
                  class="form-input mono-input"
                  placeholder="z. B. amount > 1000"
                  @input="relDirty = true"
                />
              </div>
            </div>

            <div v-if="showEdgeUmlMultiplicity" class="uml-rel-ends-box">
              <div class="uml-rel-ends-title">Endpunkte (Multiplizität & Rollen)</div>
              <div class="routing-grid">
                <div class="form-group routing-field">
                  <label class="form-label" for="insp-src-mult">Quell-Mult.</label>
                  <input
                    id="insp-src-mult"
                    v-model="relSourceMultiplicity"
                    type="text"
                    maxlength="40"
                    class="form-input mono-input"
                    placeholder="z. B. 1"
                    @input="relDirty = true"
                  />
                </div>
                <div class="form-group routing-field">
                  <label class="form-label" for="insp-tgt-mult">Ziel-Mult.</label>
                  <input
                    id="insp-tgt-mult"
                    v-model="relTargetMultiplicity"
                    type="text"
                    maxlength="40"
                    class="form-input mono-input"
                    placeholder="z. B. 0..*"
                    @input="relDirty = true"
                  />
                </div>
              </div>
              <div class="rel-presets" style="margin-bottom: 8px">
                <button
                  v-for="p in multiplicityPresets"
                  :key="`imp-${p}`"
                  type="button"
                  class="btn btn-xs btn-secondary"
                  title="Als Ziel-Multiplizität setzen"
                  @click="
                    relTargetMultiplicity = relTargetMultiplicity === p ? '' : p;
                    relDirty = true
                  "
                >
                  Ziel: {{ p }}
                </button>
              </div>
              <div class="routing-grid">
                <div class="form-group routing-field" style="margin-bottom: 0">
                  <label class="form-label" for="insp-src-role">Quell-Rolle</label>
                  <input
                    id="insp-src-role"
                    v-model="relSourceRole"
                    type="text"
                    maxlength="100"
                    class="form-input"
                    placeholder="z. B. owner"
                    @input="relDirty = true"
                  />
                </div>
                <div class="form-group routing-field" style="margin-bottom: 0">
                  <label class="form-label" for="insp-tgt-role">Ziel-Rolle</label>
                  <input
                    id="insp-tgt-role"
                    v-model="relTargetRole"
                    type="text"
                    maxlength="100"
                    class="form-input"
                    placeholder="z. B. items"
                    @input="relDirty = true"
                  />
                </div>
              </div>
            </div>

          </fieldset>
        </InspectorSection>

        <InspectorSection
          v-if="workspace.selectedEdge"
          id="layout"
          :title="SECTION_LABELS.layout"
          :open="isOpen('layout')"
          @toggle="toggleSection('layout')"
        >
          <div v-if="workspace.canEditActiveViewContent" class="edge-routing-box">
            <div class="section-head">
              <span class="section-title">Verlauf & Anschlüsse</span>
              <span v-if="workspace.selectedEdge.waypoints && workspace.selectedEdge.waypoints.length > 0" class="badge badge-neutral">
                {{ workspace.selectedEdge.waypoints.length }} Knickpunkt{{ workspace.selectedEdge.waypoints.length === 1 ? '' : 'e' }}
              </span>
            </div>

            <div class="routing-grid">
              <div class="form-group routing-field">
                <label class="form-label" for="edge-src-handle">Quell-Anschluss</label>
                <select
                  id="edge-src-handle"
                  class="form-select"
                  :value="workspace.selectedEdge.sourceHandle ?? ''"
                  @change="handleEdgeHandleChange('sourceHandle', ($event.target as HTMLSelectElement).value)"
                >
                  <option value="">Automatisch</option>
                  <option v-for="h in ALL_EDGE_HANDLES" :key="h" :value="h">
                    {{ EDGE_HANDLE_LABELS[h] }}
                  </option>
                </select>
              </div>

              <div class="form-group routing-field">
                <label class="form-label" for="edge-tgt-handle">Ziel-Anschluss</label>
                <select
                  id="edge-tgt-handle"
                  class="form-select"
                  :value="workspace.selectedEdge.targetHandle ?? ''"
                  @change="handleEdgeHandleChange('targetHandle', ($event.target as HTMLSelectElement).value)"
                >
                  <option value="">Automatisch</option>
                  <option v-for="h in ALL_EDGE_HANDLES" :key="h" :value="h">
                    {{ EDGE_HANDLE_LABELS[h] }}
                  </option>
                </select>
              </div>
            </div>

            <p class="form-hint routing-hint">
              Parallele Pfeile werden automatisch aufgefächert. Doppelklick auf einen Pfeil oder Ziehen
              der „+“-Punkte setzt Knickpunkte; Doppel-/Rechtsklick auf einen Punkt entfernt ihn.
            </p>

            <div class="routing-actions">
              <button
                class="btn btn-secondary btn-xs"
                type="button"
                @click="handleAddEdgeWaypoint"
              >
                <Plus :size="12" /> Knickpunkt hinzufügen
              </button>
              <button
                v-if="edgeHasCustomRouting"
                class="btn btn-ghost btn-xs"
                type="button"
                @click="handleResetEdgeRouting"
              >
                Auf Automatik zurücksetzen
              </button>
            </div>
          </div>


          <div v-if="workspace.canEditActiveViewContent" class="layout-remove">
            <button class="btn btn-secondary btn-sm full-width" type="button" @click="handleRemoveEdgeFromView">
              <Unlink :size="14" /> Kante aus dieser View entfernen
            </button>
            <p class="form-hint">Die Beziehung bleibt im Modell erhalten.</p>
          </div>
        </InspectorSection>

        <div v-if="workspace.canEdit" class="inspector-save-bar">
          <button
            class="btn btn-primary btn-sm"
            type="button"
            :disabled="!relDirty || savingRel"
            @click="saveRelationshipDetails"
          >
            <Save :size="14" />
            {{ savingRel ? 'Speichert …' : 'Beziehung speichern' }}
          </button>
        </div>

        <div v-if="workspace.canEdit" class="section danger-zone">
          <button
            class="btn btn-danger-outline btn-sm full-width"
            type="button"
            @click="handleDeleteRelationship(selectedEdgeRelationship.id)"
          >
            <Trash2 :size="14" /> Semantische Beziehung vollständig löschen
          </button>
        </div>
      </template>

      <!-- Portfolio without a selection: hint and key figures, never a view of the model (PF-45) -->
      <div v-else-if="portfolioMode" class="empty-inspector portfolio-hint">
        <p>
          {{
            areaHint ??
            (portfolioSummary?.kind === 'technologies'
              ? 'Wähle eine Technologie in der Liste.'
              : 'Wähle eine Applikation in der Matrix oder Liste.')
          }}
        </p>
        <dl v-if="portfolioSummary" class="portfolio-figures">
          <div>
            <dt>{{ portfolioSummary.kind === 'technologies' ? 'Technologien' : 'Applikationen' }}</dt>
            <dd>
              {{ portfolioSummary.total }}
              <span v-if="portfolioSummary.total !== portfolioSummary.all" class="figure-of">von {{ portfolioSummary.all }}</span>
            </dd>
          </div>
          <div v-for="rec in portfolioSummary.byRecommendation" :key="rec.label">
            <dt><span class="figure-dot" :style="{ background: rec.color }" />{{ rec.label }}</dt>
            <dd>{{ rec.count }}</dd>
          </div>
          <div>
            <dt>Pflegebedarf</dt>
            <dd>{{ portfolioSummary.needs }}</dd>
          </div>
        </dl>
      </div>

      <!-- 3. Active View Inspector -->
      <template v-else-if="workspace.activeView">
        <InspectorSectionNav :sections="navSections" @jump="jumpToSection" />

        <InspectorSection
          id="identity"
          :title="SECTION_LABELS.identity"
          :open="isOpen('identity')"
          @toggle="toggleSection('identity')"
        >
          <template #actions>
            <button
              class="icon-btn"
              type="button"
              title="ID kopieren"
              aria-label="ID kopieren"
              @click="copyUuid(workspace.activeView!.id)"
            >
              <Check v-if="copiedUuid" :size="13" class="ok-icon" />
              <Copy v-else :size="13" />
            </button>
          </template>

          <div class="meta-top">
            <div class="view-meta-badges">
              <span
                class="badge"
                :class="getViewBadgeClass(workspace.activeView.viewType)"
              >
                {{ VIEW_TYPE_LABELS[workspace.activeView.viewType] }}
              </span>
              <span v-if="isActiveViewDefault" class="badge badge-default-view">
                <Star :size="11" fill="currentColor" /> Standard-View
              </span>
            </div>
            <div class="origin-line">
              <FolderTree :size="12" />
              <span>{{ workspace.getPackagePathLabel(workspace.activeView.packageId) }}</span>
            </div>
            <div v-if="activeViewOwner?.teamName" class="origin-line">
              <Building2 :size="12" />
              <span>Pflegehoheit: <strong>{{ activeViewOwner.teamName }}</strong></span>
            </div>
            <div class="form-hint">
              {{ workspace.activeView.nodes.length }} Darstellungen ·
              {{ workspace.activeView.edges.length }} Beziehungen
              <template v-if="workspace.activeView.updatedByDisplayName">
                · Zuletzt von {{ workspace.activeView.updatedByDisplayName }}
              </template>
            </div>

          </div>

          <fieldset :disabled="!workspace.canEditActiveViewContent" class="inspector-fieldset">
            <div class="form-group">
              <label class="form-label" for="insp-v-name">View-Name *</label>
              <input
                id="insp-v-name"
                v-model="viewName"
                type="text"
                class="form-input"
                required
                @input="viewDirty = true"
                @keydown.enter.prevent="saveViewDetails"
              />
            </div>

            <div v-if="packageSelectOptions.length > 0" class="form-group">
              <label class="form-label" for="insp-v-pkg">Package</label>
              <select
                id="insp-v-pkg"
                v-model="viewPackageId"
                class="form-select"
                :disabled="!workspace.canDeleteView(workspace.activeView.id)"
                @change="viewDirty = true"
              >
                <option v-for="opt in packageSelectOptions" :key="opt.id" :value="opt.id">
                  {{ opt.label }}
                </option>
              </select>
            </div>

          </fieldset>
        </InspectorSection>

        <InspectorSection
          id="description"
          :title="SECTION_LABELS.description"
          :open="isOpen('description')"
          @toggle="toggleSection('description')"
        >
          <fieldset :disabled="!workspace.canEditActiveViewContent" class="inspector-fieldset">
            <div class="form-group">
              <label class="form-label" for="insp-v-desc">Beschreibung</label>
              <textarea
                id="insp-v-desc"
                v-model="viewDescription"
                class="form-textarea"
                placeholder="Beschreibung dieser Sicht …"
                @input="viewDirty = true"
              />
            </div>

          </fieldset>
        </InspectorSection>

        <InspectorSection
          id="ownership"
          :title="SECTION_LABELS.ownership"
          :open="isOpen('ownership')"
          @toggle="toggleSection('ownership')"
        >
          <EntityOwnershipPanel
            :key="`own-view-${workspace.activeView.id}`"
            entity-kind="View"
            :entity-id="workspace.activeView.id"
          />
        </InspectorSection>

        <InspectorSection
          id="status"
          :title="SECTION_LABELS.status"
          :open="isOpen('status')"
          @toggle="toggleSection('status')"
        >
            <div class="view-governance-row">
              <select
                v-if="workspace.canManageActiveView && !workspace.hasStagedAiDraft"
                class="form-select view-gov-select"
                :value="workspace.activeView.status ?? 'Draft'"
                @change="handleInspectorViewStatusChange(($event.target as HTMLSelectElement).value as ViewStatus)"
              >
                <option v-for="st in ALL_VIEW_STATUSES" :key="st" :value="st">
                  Status: {{ VIEW_STATUS_LABELS[st] }}
                </option>
              </select>
              <span v-else class="badge badge-neutral">
                Status: {{ VIEW_STATUS_LABELS[workspace.activeView.status ?? 'Draft'] }}
              </span>

              <button
                v-if="workspace.canManageActiveView && !workspace.hasStagedAiDraft"
                class="btn btn-sm"
                :class="workspace.activeView.isLocked ? 'btn-secondary' : 'btn-ghost'"
                type="button"
                @click="handleInspectorToggleViewLock"
              >
                <Lock v-if="workspace.activeView.isLocked" :size="13" />
                <Unlock v-else :size="13" />
                {{ workspace.activeView.isLocked ? 'Entsperren' : 'Sperren' }}
              </button>
            </div>

            <div v-if="workspace.canManageActiveView && !workspace.hasStagedAiDraft" class="view-quick-actions">
              <button
                v-if="workspace.canManageProject"
                class="btn btn-sm full-width default-view-toggle-btn"
                :class="isActiveViewDefault ? 'is-default' : 'btn-secondary'"
                type="button"
                :disabled="togglingDefaultView"
                @click="toggleActiveViewDefault"
              >
                <Star :size="14" :fill="isActiveViewDefault ? 'currentColor' : 'none'" />
                {{
                  isActiveViewDefault
                    ? 'Standard-View für Workspace aufheben'
                    : 'Als Standard-View für Workspace festlegen'
                }}
              </button>
              <button
                class="btn btn-secondary btn-sm full-width"
                type="button"
                :disabled="duplicatingView"
                @click="duplicateActiveView"
              >
                <Copy :size="14" />
                {{ duplicatingView ? 'Dupliziert …' : 'View duplizieren' }}
              </button>
            </div>
        </InspectorSection>

        <div v-if="workspace.canEdit" class="inspector-save-bar">
          <button
            class="btn btn-primary btn-sm"
            type="button"
            :disabled="!viewDirty || savingView"
            @click="saveViewDetails"
          >
            <Save :size="14" />
            {{ savingView ? 'Speichert …' : 'View speichern' }}
          </button>
        </div>

        <div v-if="workspace.canDeleteView(workspace.activeView.id)" class="section danger-zone">
          <button
            class="btn btn-danger-outline btn-sm full-width"
            type="button"
            @click="deleteActiveView"
          >
            <Trash2 :size="14" /> View löschen
          </button>
        </div>
      </template>

      <!-- 4. Nothing Selected -->
      <div v-else class="empty-inspector">
        <p>Wähle ein Element im Modell-Explorer oder auf der View aus, um Eigenschaften, Tags und Beziehungen zu bearbeiten.</p>
      </div>
    </div>
  </aside>
</template>

<style scoped>
.foreign-owner-notice {
  display: flex;
  align-items: flex-start;
  gap: 7px;
  padding: 7px 9px;
  margin-top: 8px;
  border-radius: var(--radius-sm);
  background: var(--bg-subtle);
  border: 1px solid var(--border);
  font-size: 0.74rem;
  color: var(--text-secondary, var(--text-muted));
  line-height: 1.35;
}

.view-governance-row {
  display: flex;
  align-items: center;
  gap: 6px;
  margin-top: 8px;
}

.view-gov-select {
  flex: 1;
  min-width: 0;
  font-size: 0.78rem;
  padding: 4px 8px;
}
.inspector-panel {
  position: relative;
  flex-shrink: 0;
  min-width: 320px;
  max-width: 55vw;
  background: var(--bg-surface);
  border-left: 1px solid var(--border);
  display: flex;
  flex-direction: column;
  height: 100%;
  overflow: hidden;
}

.inspector-resize-handle {
  position: absolute;
  top: 0;
  bottom: 0;
  left: 0;
  width: 8px;
  cursor: col-resize;
  z-index: 25;
  display: flex;
  align-items: center;
  justify-content: flex-start;
  padding-left: 2px;
  touch-action: none;
}

.inspector-resize-handle::before {
  content: '';
  position: absolute;
  top: 0;
  bottom: 0;
  left: 0;
  width: 2px;
  background: transparent;
  transition: background 0.14s ease;
}

.inspector-resize-handle:hover::before,
.inspector-resize-handle:focus-visible::before,
.inspector-panel.resizing .inspector-resize-handle::before {
  background: var(--accent);
}

.inspector-resize-handle:focus-visible {
  outline: none;
}

.resize-handle-grip {
  width: 3px;
  height: 32px;
  border-radius: 999px;
  background: var(--border-strong);
  opacity: 0.65;
  transition: background 0.14s ease, opacity 0.14s ease, height 0.14s ease;
}

.inspector-resize-handle:hover .resize-handle-grip,
.inspector-resize-handle:focus-visible .resize-handle-grip,
.inspector-panel.resizing .resize-handle-grip {
  background: var(--accent);
  opacity: 1;
  height: 44px;
}

.badge-ai-head {
  display: inline-flex;
  align-items: center;
  gap: 4px;
  background: #eef2ff;
  color: #4338ca;
  border: 1px solid #c7d2fe;
}

.inspector-ai-host {
  flex: 1;
  min-height: 0;
  display: flex;
  flex-direction: column;
  overflow: hidden;
}

.inspector-fieldset {
  border: none;
  padding: 0;
  margin: 0;
  min-width: 0;
}

.view-meta-badges {
  display: flex;
  align-items: center;
  flex-wrap: wrap;
  gap: 6px;
}

.badge-default-view {
  display: inline-flex;
  align-items: center;
  gap: 4px;
  background: #fef3c7;
  color: #b45309;
  border: 1px solid #fcd34d;
}

.view-quick-actions {
  display: flex;
  flex-direction: column;
  gap: 6px;
  width: 100%;
  margin-top: 4px;
}

.default-view-toggle-btn {
  margin-top: 0;
}

.default-view-toggle-btn.is-default {
  background: #fef3c7;
  border: 1px solid #f59e0b;
  color: #b45309;
}

.default-view-toggle-btn.is-default:hover:not(:disabled) {
  background: #fde68a;
  border-color: #d97706;
  color: #92400e;
}

.inspector-tabs {
  display: flex;
  gap: 4px;
  padding: 8px 8px;
  background: var(--bg-subtle);
  border-bottom: 1px solid var(--border);
  flex-shrink: 0;
}

.inspector-tab-btn {
  flex: 1 1 0;
  min-width: 0;
  display: inline-flex;
  align-items: center;
  justify-content: center;
  gap: 4px;
  padding: 6px 6px;
  border: 1px solid transparent;
  border-radius: 6px;
  background: transparent;
  color: var(--text-secondary);
  font-size: 11.5px;
  font-weight: 600;
  white-space: nowrap;
  cursor: pointer;
  transition: background 0.12s ease, color 0.12s ease, border-color 0.12s ease, box-shadow 0.12s ease;
}

.inspector-tab-btn:hover {
  color: var(--text-primary);
  background: rgba(15, 23, 42, 0.05);
}

.inspector-tab-btn.active {
  background: var(--accent);
  color: #ffffff;
  border-color: var(--accent);
  box-shadow: 0 1px 3px rgba(15, 23, 42, 0.16);
}

.inspector-tab-btn.active:hover {
  background: var(--accent-hover);
  color: #ffffff;
}

.inspector-tab-btn.analysis-tab-btn.has-impact:not(.active) {
  color: #b91c1c;
  background: rgba(220, 38, 38, 0.08);
  border-color: rgba(220, 38, 38, 0.25);
}

.tab-dot {
  width: 7px;
  height: 7px;
  border-radius: 50%;
  background: #f59e0b;
  flex-shrink: 0;
}

.rel-top-actions {
  display: inline-flex;
  align-items: center;
  gap: 3px;
}

.rel-comment-btn {
  display: inline-flex;
  align-items: center;
  gap: 3px;
  height: 22px;
  padding: 0 5px;
  border: none;
  border-radius: 4px;
  background: transparent;
  color: var(--text-muted);
  font-size: 10.5px;
  font-weight: 700;
  cursor: pointer;
}

.rel-comment-btn:hover {
  background: var(--accent-soft);
  color: var(--accent);
}

.rel-comment-btn.has-comments {
  background: var(--warning-soft);
  color: #b45309;
}

.panel-title {
  font-size: 13px;
  font-weight: 700;
}

.inspector-scroll {
  flex: 1;
  overflow-y: auto;
}

/* Context panel on the detail page: icon bar + overlay (PF-42), overlay in a narrow work area (PF-52) */
.inspector-rail {
  flex: 0 0 44px;
  width: 44px;
  display: flex;
  flex-direction: column;
  align-items: center;
  gap: 4px;
  padding: 8px 0;
  background: var(--bg-surface);
  border-left: 1px solid var(--border);
}

.rail-btn {
  position: relative;
  display: inline-flex;
  align-items: center;
  justify-content: center;
  width: 32px;
  height: 32px;
  border: 0;
  border-radius: var(--radius-sm);
  background: transparent;
  color: var(--text-secondary);
  cursor: pointer;
}

.rail-btn:hover {
  background: var(--bg-hover);
  color: var(--text-primary);
}

.rail-btn.active {
  background: var(--accent-soft);
  color: var(--accent);
}

.rail-btn:focus-visible {
  outline: 2px solid var(--accent);
  outline-offset: 1px;
}

.rail-dot {
  position: absolute;
  top: 6px;
  right: 6px;
  width: 7px;
  height: 7px;
  border-radius: 999px;
  background: var(--accent);
}

.rail-spacer {
  flex: 1;
}

.inspector-panel.overlay {
  position: absolute;
  top: 0;
  right: 0;
  bottom: 0;
  z-index: 30;
  max-width: calc(100% - 16px);
  box-shadow: var(--shadow-lg);
}

.inspector-panel.overlay.with-rail {
  right: 44px;
}

.overlay-bar {
  display: flex;
  align-items: center;
  gap: 4px;
  padding: 4px 8px 4px 14px;
  border-bottom: 1px solid var(--border);
  background: var(--bg-subtle);
  flex-shrink: 0;
}

.overlay-title {
  flex: 1;
  font-size: 11.5px;
  font-weight: 700;
  letter-spacing: 0.04em;
  text-transform: uppercase;
  color: var(--text-muted);
}

.portfolio-hint {
  display: flex;
  flex-direction: column;
  gap: 14px;
}

.portfolio-figures {
  display: flex;
  flex-direction: column;
  gap: 6px;
  margin: 0;
  text-align: left;
}

.portfolio-figures > div {
  display: flex;
  align-items: baseline;
  justify-content: space-between;
  gap: 8px;
  padding: 4px 0;
  border-bottom: 1px solid var(--border);
  font-size: 12.5px;
}

.portfolio-figures dt {
  display: inline-flex;
  align-items: center;
  gap: 6px;
  color: var(--text-secondary);
}

.portfolio-figures dd {
  margin: 0;
  font-weight: 700;
  color: var(--text-primary);
}

.figure-dot {
  width: 8px;
  height: 8px;
  border-radius: 999px;
}

.figure-of {
  font-weight: 500;
  color: var(--text-muted);
  font-size: 11.5px;
}

.section {
  padding: 14px;
  border-bottom: 1px solid var(--border);
}

.meta-top {
  display: flex;
  flex-direction: column;
  align-items: flex-start;
  gap: 6px;
  margin-bottom: 10px;
}

.meta-top-bar {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
  width: 100%;
  flex-wrap: wrap;
}

.meta-view-action {
  flex-shrink: 0;
}

.uuid-row {
  display: flex;
  align-items: center;
  gap: 4px;
  width: 100%;
  background: var(--bg-subtle);
  border: 1px solid var(--border);
  border-radius: 5px;
  padding: 3px 4px 3px 8px;
}

.uuid-code {
  flex: 1;
  font-family: var(--font-mono);
  font-size: 10.5px;
  color: var(--text-secondary);
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.ok-icon {
  color: var(--success);
}

.origin-line {
  display: flex;
  align-items: center;
  gap: 5px;
  font-size: 11.5px;
  color: var(--text-secondary);
}

.coords-row {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 6px;
  width: 100%;
  font-size: 11.5px;
  color: var(--text-secondary);
  background: var(--bg-subtle);
  padding: 5px 8px;
  border-radius: 5px;
}

.size-row {
  flex-wrap: wrap;
}

.size-label {
  flex-shrink: 0;
}

.size-inputs {
  display: inline-flex;
  align-items: center;
  gap: 4px;
  flex-wrap: wrap;
}

.size-field {
  display: inline-flex;
  align-items: center;
  gap: 3px;
  font-size: 10.5px;
  font-weight: 600;
  color: var(--text-muted);
}

.size-input {
  width: 58px;
  padding: 2px 5px;
  border-radius: 4px;
  border: 1px solid var(--border);
  background: var(--bg-surface);
  color: var(--text-primary);
  font-family: var(--font-mono);
  font-size: 11px;
  font-weight: 600;
  text-align: right;
}

.size-input:focus {
  outline: none;
  border-color: var(--accent);
  box-shadow: 0 0 0 2px var(--accent-ring);
}

.size-sep {
  font-size: 11px;
  color: var(--text-muted);
}

.size-reset-btn {
  margin-left: 2px;
}

.tag-editor {
  display: flex;
  flex-direction: column;
  gap: 6px;
}

.tag-row {
  display: grid;
  grid-template-columns: 1fr 1fr auto;
  gap: 5px;
  align-items: center;
}

.tag-input {
  padding: 6px 8px;
  font-size: 12px;
}

.form-actions {
  display: flex;
  align-items: center;
  gap: 8px;
}

.section-head {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
  margin-bottom: 10px;
}

.section-title {
  display: inline-flex;
  align-items: center;
  gap: 5px;
  font-size: 12px;
  font-weight: 700;
  color: var(--text-primary);
}

.empty-hint {
  font-size: 12px;
  color: var(--text-muted);
}

.chip-list {
  display: flex;
  flex-direction: column;
  gap: 6px;
}

.view-jump-btn {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
  padding: 7px 10px;
  border-radius: 6px;
  border: 1px solid var(--border);
  background: var(--bg-subtle);
  cursor: pointer;
  font-size: 12.5px;
  font-weight: 500;
  color: var(--text-primary);
  text-align: left;
  transition: border-color 0.12s ease, background 0.12s ease;
}

.view-jump-btn:hover {
  border-color: var(--accent);
  background: var(--accent-soft);
}

.view-jump-btn.current {
  border-color: var(--accent);
  background: var(--accent-soft);
  color: var(--archi-text);
  font-weight: 600;
}

.jump-name {
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.rel-list {
  display: flex;
  flex-direction: column;
  gap: 4px;
}

.rel-card {
  padding: 2px 6px;
  border-radius: 7px;
  border: 1px solid var(--border);
  background: var(--bg-subtle);
}

.rel-line {
  display: flex;
  align-items: center;
  gap: 4px;
  min-width: 0;
}

.rel-toggle {
  flex: 1;
  min-width: 0;
  display: flex;
  align-items: center;
  gap: 5px;
  padding: 4px 0;
  border: none;
  background: transparent;
  font: inherit;
  text-align: left;
  cursor: pointer;
  color: inherit;
}

.rel-toggle:focus-visible {
  outline: 2px solid var(--accent);
  outline-offset: 1px;
  border-radius: 4px;
}

.rel-chevron {
  flex-shrink: 0;
  color: var(--text-muted);
  transition: transform 0.12s ease;
}

.rel-card.expanded .rel-chevron {
  transform: rotate(90deg);
}

.rel-toggle .dir-icon,
.rel-cross-icon {
  flex-shrink: 0;
}

.rel-cross-icon {
  color: #7e22ce;
}

.rel-toggle .rel-type {
  flex-shrink: 0;
}

.rel-line-target {
  min-width: 0;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
  font-size: 12.5px;
  font-weight: 600;
  color: var(--text-primary);
}

.rel-details {
  padding: 2px 0 8px 18px;
  border-top: 1px dashed var(--border);
  margin-top: 2px;
}

.rel-detail-badge {
  margin-top: 6px;
}

.rel-detail-actions {
  margin-top: 6px;
}

.rel-card.cross {
  border-color: #d8b4fe;
  background: #faf5ff;
}

.rel-top {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 6px;
}

.rel-type-row {
  display: flex;
  align-items: center;
  gap: 5px;
  flex-wrap: wrap;
}

.dir-icon {
  color: var(--text-muted);
}

.rel-type {
  font-size: 11.5px;
  font-weight: 700;
  color: var(--text-secondary);
}

.rel-name {
  font-size: 12px;
  font-style: italic;
  color: var(--text-secondary);
  margin-top: 2px;
}

.rel-target {
  margin-top: 5px;
}

.target-link {
  border: none;
  background: transparent;
  padding: 0;
  color: var(--accent-hover);
  cursor: pointer;
  font-size: 12.5px;
  display: inline-flex;
  align-items: center;
  gap: 5px;
  text-align: left;
}

.target-link:hover {
  text-decoration: underline;
}

.alias-mini {
  font-family: var(--font-mono);
  font-size: 10.5px;
  color: var(--text-muted);
}

.target-meta {
  font-size: 11px;
  color: var(--text-muted);
  margin-top: 2px;
}

.target-views {
  display: flex;
  align-items: center;
  flex-wrap: wrap;
  gap: 4px;
  margin-top: 6px;
}

.tv-label {
  font-size: 10.5px;
  color: var(--text-muted);
}

.tv-pill {
  display: inline-flex;
  align-items: center;
  gap: 3px;
  padding: 2px 6px;
  border-radius: 4px;
  border: 1px solid var(--border-strong);
  background: var(--bg-surface);
  font-size: 11px;
  cursor: pointer;
  color: var(--text-primary);
}

.tv-pill:hover {
  border-color: var(--accent);
  color: var(--accent-hover);
}

.edge-label-box {
  font-size: 12.5px;
  margin-bottom: 12px;
}

.edge-endpoints {
  display: flex;
  flex-direction: column;
  gap: 10px;
  margin-bottom: 14px;
}

.edge-ep {
  padding: 8px 10px;
  border-radius: 6px;
  background: var(--bg-subtle);
  border: 1px solid var(--border);
  display: flex;
  flex-direction: column;
  gap: 3px;
}

.edge-routing-box {
  padding: 10px;
  border-radius: 6px;
  background: var(--bg-subtle);
  border: 1px solid var(--border);
  margin-bottom: 14px;
}

.routing-grid {
  display: grid;
  grid-template-columns: 1fr 1fr;
  gap: 8px;
}

.routing-field {
  margin-bottom: 8px;
}

.routing-field .form-select {
  padding: 6px 8px;
  font-size: 12px;
}

.routing-hint {
  margin: 0 0 10px;
  line-height: 1.4;
}

.routing-actions {
  display: flex;
  flex-wrap: wrap;
  gap: 6px;
}

.edge-actions {
  display: flex;
  flex-direction: column;
  gap: 8px;
}

.type-badge-archi {
  border: 1px solid transparent;
}

.rel-edit-form {
  margin-bottom: 10px;
}

.rel-mod-row {
  display: flex;
  flex-direction: column;
  gap: 6px;
}

.rel-presets {
  display: flex;
  flex-wrap: wrap;
  gap: 4px;
}

.rel-checkbox {
  display: flex;
  align-items: center;
  gap: 7px;
  font-size: 12.5px;
  cursor: pointer;
}

.mono-textarea {
  font-family: var(--font-mono);
  font-size: 11.5px;
  min-height: 66px;
}

.mono-input {
  font-family: var(--font-mono);
  font-size: 11.5px;
}

.uml-rel-ends-box {
  padding: 9px 10px;
  border-radius: 6px;
  background: #f8faff;
  border: 1px solid #c7d2fe;
  margin-bottom: 10px;
}

.uml-rel-ends-title {
  font-size: 11px;
  font-weight: 700;
  color: #312e81;
  margin-bottom: 6px;
}

.rel-stereo-tag {
  font-family: var(--font-mono);
  font-size: 10.5px;
  font-style: normal;
  font-weight: 600;
  color: #4f46e5;
  margin-right: 4px;
}

.rel-mult-tag {
  font-family: var(--font-mono);
  font-size: 10.5px;
  font-style: normal;
  color: var(--text-muted);
  margin-left: 4px;
}

.danger-zone {
  border-bottom: none;
}

.full-width {
  width: 100%;
}

.empty-inspector {
  padding: 28px 18px;
  text-align: center;
  color: var(--text-muted);
  font-size: 12.5px;
}

.portfolio-compact-row {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
  padding: 0 0 8px;
}

.portfolio-compact-left {
  display: flex;
  align-items: center;
  gap: 6px;
  min-width: 0;
  flex-wrap: wrap;
}

.portfolio-compact-icon {
  color: var(--accent);
  flex-shrink: 0;
}

.portfolio-compact-label {
  font-size: 12px;
  font-weight: 600;
  color: var(--text-primary);
}

.portfolio-mini-badge {
  display: inline-flex;
  align-items: center;
  gap: 4px;
  padding: 2px 8px;
  border-radius: 999px;
  border: 1px solid transparent;
  font-size: 11px;
  font-weight: 600;
}

.portfolio-tech-pill {
  display: inline-flex;
  align-items: center;
  padding: 2px 7px;
  border-radius: 999px;
  background: var(--bg-subtle);
  border: 1px solid var(--border);
  font-size: 11px;
  font-weight: 600;
  color: var(--text-secondary);
}

.inspector-save-bar {
  position: sticky;
  bottom: 0;
  z-index: 2;
  display: flex;
  align-items: center;
  gap: 8px;
  padding: 8px 14px;
  background: var(--bg-surface);
  border-top: 1px solid var(--border);
}

.catalog-reference-head {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
  margin-bottom: 8px;
  font-size: 12px;
  color: var(--text-secondary);
}

.usage-subhead {
  display: flex;
  align-items: center;
  gap: 5px;
  margin-bottom: 8px;
  font-size: 11.5px;
  font-weight: 700;
  color: var(--text-secondary);
}

.usage-subhead-spaced {
  margin-top: 14px;
}

.layout-rows {
  display: flex;
  flex-direction: column;
  gap: 6px;
}

.layout-remove {
  margin-top: 10px;
}

.layout-remove .form-hint {
  margin: 6px 0 0;
}

</style>
