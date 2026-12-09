<script setup lang="ts">
import ViewpointSelect from '@/components/viewpoints/ViewpointSelect.vue'
import { isArchiMateRelationship, relationshipEndLabel, relationshipEndpointTypes } from '@/utils/relationshipEndpoints'
import { getAllowedRelationshipTypesInGraph } from '@/utils/junctionRules'
import { computed, nextTick, onBeforeUnmount, onMounted, ref, watch } from 'vue'
import {
  Copy,
  Check,
  Save,
  Plus,
  Trash2,
  FolderTree,
  Unlink,
  MessageSquare,
  Sparkles,
  Star,
  Building2,
  Lock,
  Unlock,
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
  ALL_EDGE_HANDLES,
  ALL_VIEW_STATUSES,
  EDGE_HANDLE_LABELS,
  RELATIONSHIP_TYPE_META,
  VIEW_STATUS_LABELS,
  VIEW_TYPE_LABELS,
  dataLevelOf,
  getViewBadgeClass,
  isArchiMateElement,
  isBpmnElement,
  isDataElementType,
  isUmlElement,
  supportsUmlMultiplicity,
  type AccessType,
  type CommentTargetType,
  type EdgeHandleId,
  type RelationshipType,
  type ViewStatus,
} from '@/types/models'
import { CRUD_FLAG_OPTIONS, normalizeCrudFlags } from '@/utils/dataPortfolio'
import CommentThreadPanel from '@/components/CommentThreadPanel.vue'
import ModelChatPanel from '@/components/ModelChatPanel.vue'
import AnalysisDrawer from '@/components/AnalysisDrawer.vue'
import EntityOwnershipPanel from '@/components/governance/EntityOwnershipPanel.vue'
import InspectorSection from '@/components/inspector/InspectorSection.vue'
import InspectorSectionNav from '@/components/inspector/InspectorSectionNav.vue'
import ElementPropertiesForm from '@/components/inspector/ElementPropertiesForm.vue'
import UnsavedHint from '@/components/inspector/UnsavedHint.vue'
import {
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
import { isSaveShortcut, stashFailedDraft, takeFailedDraft } from '@/utils/inspectorDraftRecovery'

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
    /** Focus mode of the diagram: the panel is an icon bar and opens as overlay on top of the canvas. */
    focusMode?: boolean
  }>(),
  { portfolioMode: false, detailMode: false, compact: false, focusMode: false },
)

const emit = defineEmits<{
  browseViewpoints: []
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

const viewpointSelectVersion = ref(0)

async function changeViewpoint(id: string) {
  const view = workspace.activeView
  if (!view) return
  try {
    await workspace.updateView(view.id, { viewpointId: id || null })
  } catch (error) {
    viewpointSelectVersion.value++
    toast.error(error instanceof Error ? error.message : 'Der Viewpoint konnte nicht gespeichert werden.')
  }
}

const activeViewOwner = computed(() =>
  workspace.activeView ? workspace.getEffectivePackageOwner(workspace.activeView.packageId) : null,
)

async function handleInspectorViewStatusChange(nextStatus: ViewStatus) {
  const view = workspace.activeView
  if (!view || !workspace.canManageActiveView) return
  const prevUndoId = workspace.lastUndoEntryId
  try {
    await workspace.updateView(view.id, { status: nextStatus })
    toast.success(
      `View-Status auf „${VIEW_STATUS_LABELS[nextStatus]}“ gesetzt.`,
      workspace.consumeUndoToastAction(prevUndoId),
    )
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Status konnte nicht geändert werden.')
  }
}

async function handleInspectorToggleViewLock() {
  const view = workspace.activeView
  if (!view || !workspace.canManageActiveView) return
  const prevUndoId = workspace.lastUndoEntryId
  const nextLocked = !Boolean(view.isLocked)
  try {
    await workspace.updateView(view.id, { isLocked: nextLocked })
    toast.info(
      nextLocked ? 'Schreibschutz aktiviert.' : 'Schreibschutz aufgehoben.',
      workspace.consumeUndoToastAction(prevUndoId),
    )
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Schreibschutz konnte nicht geändert werden.')
  }
}

const copiedUuid = ref(false)

// Element properties live in ElementPropertiesForm; the panel only tracks whether it holds unsaved input
const elementFormRef = ref<InstanceType<typeof ElementPropertiesForm> | null>(null)
const elementDirty = ref(false)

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
const relCrud = ref<string[]>([])
const relIsSystemOfRecord = ref(false)
const relExchangedObjectIds = ref<string[]>([])
const flowObjectSearch = ref('')
const relDirty = ref(false)

// Expose unsaved input globally so the global bar can ask before leaving (tenant / workspace switch).
watch([elementDirty, viewDirty, relDirty], ([element, view, relationship]) => {
  workspace.inspectorDirty = element || view || relationship
})
/** Set while unmounting: the forms no longer show anything, whatever their ids still say. */
let unmounting = false
onBeforeUnmount(() => {
  unmounting = true
  // Closing the panel saves what is still open, like switching the selection does
  void flushPendingInput()
  unregisterInspectorFlush()
  workspace.inspectorDirty = false
})

/** Saves all pending inspector input (element, relationship, view); false if any save failed. */
async function flushPendingInput(): Promise<boolean> {
  const results = await Promise.all([
    elementFormRef.value?.flush() ?? Promise.resolve(true),
    autoSaveLeftRelationship(),
    autoSaveLeftView(workspace.activeViewId),
  ])
  return results.every(Boolean)
}
const unregisterInspectorFlush = workspace.registerInspectorFlush(flushPendingInput)
const savingRel = ref(false)
const influencePresets = ['+', '++', '-', '--', '+/-']
const multiplicityPresets = ['1', '0..1', '0..*', '1..*', '*']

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
  (_id, previousId) => {
    autoSaveLeftView(previousId)
    viewDirty.value = false
    if (workspace.activeView) {
      viewName.value = workspace.activeView.name
      viewDescription.value = workspace.activeView.description || ''
      viewPackageId.value = workspace.activeView.packageId
      const failed = takeFailedDraft<ViewFormDraft>(viewDraftKey(workspace.activeView.id))
      if (failed) {
        viewName.value = failed.name
        viewDescription.value = failed.description
        viewPackageId.value = failed.packageId
        viewDirty.value = true
      }
    }
  },
)

// The view form is hidden as soon as something is selected: save its input instead of leaving it hidden
watch(
  () => Boolean(workspace.selectedElementId || workspace.selectedRelationshipId),
  (hasSelection) => {
    if (hasSelection) autoSaveLeftView(workspace.activeViewId, { keepForm: true })
  },
)

interface ViewFormDraft {
  name: string
  description: string
  packageId: string
}

function viewDraftKey(id: string) {
  return `view:${id}`
}

/**
 * Saves unsaved view input in the background when the view form is left. `keepForm`: the form stays for the same
 * view (only hidden by a selection), so on failure the input simply stays in it.
 */
function autoSaveLeftView(viewId: string | null | undefined, options: { keepForm?: boolean } = {}): Promise<boolean> {
  if (!viewDirty.value || !viewId) return Promise.resolve(true)
  const view = workspace.views.find((v) => v.id === viewId)
  if (!view || !workspace.canEdit) return Promise.resolve(true)
  const draft: ViewFormDraft = {
    name: viewName.value,
    description: viewDescription.value,
    packageId: viewPackageId.value,
  }
  viewDirty.value = false
  const label = draft.name.trim() || view.name
  return persistViewDraft(viewId, draft, {
    success: `Änderungen an View «${label}» gespeichert.`,
    failurePrefix: `Änderungen an View «${label}» nicht gespeichert`,
  }).then((ok) => {
    if (ok) return true
    if (!unmounting && workspace.activeViewId === viewId) {
      // Same view still active: the input is still in the form; show it again if a selection hid it
      viewDirty.value = true
      if (options.keepForm) {
        workspace.clearSelection()
        workspace.setInspectorTab('properties')
      }
    } else {
      stashFailedDraft(viewDraftKey(viewId), draft)
    }
    return false
  })
}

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
    const src = relationshipEndLabel(rel.sourceElementId, rel.sourceRelationshipId, workspace.elementById, workspace.relationshipById)
    const tgt = relationshipEndLabel(rel.targetElementId, rel.targetRelationshipId, workspace.elementById, workspace.relationshipById)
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

function selectedRelationshipEndLabel(elementId: string | null, relationshipId?: string | null) {
  return relationshipEndLabel(elementId, relationshipId, workspace.elementById, workspace.relationshipById)
}

function selectRelationshipEndpoint(elementId: string | null, relationshipId?: string | null) {
  if (elementId) workspace.selectElement(elementId)
  else if (relationshipId) workspace.selectRelationship(relationshipId)
}

const selectedEdgeEndpoints = computed(() => {
  const rel = selectedEdgeRelationship.value
  if (!rel) return { src: undefined, tgt: undefined }
  return {
    src: workspace.elementById.get(rel.sourceElementId ?? ''),
    tgt: workspace.elementById.get(rel.targetElementId ?? ''),
  }
})

/** CRUD semantics only make sense for access to a business/data object. */
const showCrudControls = computed(() => isDataElementType(selectedEdgeEndpoints.value.tgt?.elementType))

const canEditSelectedRel = computed(() =>
  Boolean(workspace.canEdit && selectedEdgeRelationship.value && workspace.canEditRelationship(selectedEdgeRelationship.value.id)),
)

const selectedExchangedObjects = computed(() =>
  relExchangedObjectIds.value
    .map((id) => workspace.elementById.get(id))
    .filter((el): el is NonNullable<typeof el> => Boolean(el)),
)

const filteredDataObjectCandidates = computed(() => {
  const selected = new Set(relExchangedObjectIds.value)
  const q = flowObjectSearch.value.trim().toLowerCase()
  return workspace.elements
    .filter((el) => isDataElementType(el.elementType) && !selected.has(el.id))
    .filter((el) => {
      if (!q) return true
      const path = workspace.getPackagePathLabel(el.packageId).toLowerCase()
      return el.title.toLowerCase().includes(q) || el.alias.toLowerCase().includes(q) || path.includes(q)
    })
    .sort((a, b) => a.title.localeCompare(b.title, 'de'))
})

function addExchangedObject(elementId: string) {
  if (!canEditSelectedRel.value || relExchangedObjectIds.value.includes(elementId)) return
  relExchangedObjectIds.value = [...relExchangedObjectIds.value, elementId]
  relDirty.value = true
}

function removeExchangedObject(elementId: string) {
  if (!canEditSelectedRel.value) return
  relExchangedObjectIds.value = relExchangedObjectIds.value.filter((id) => id !== elementId)
  relDirty.value = true
}

const selectedEdgeNotationMode = computed<'ArchiMate' | 'UML' | 'BPMN' | 'Cross'>(() =>
  selectedEdgeRelationship.value ? notationModeOfRelationship(selectedEdgeRelationship.value.id) : 'Cross',
)

const showEdgeUmlMultiplicity = computed(
  () =>
    selectedEdgeNotationMode.value !== 'ArchiMate' &&
    selectedEdgeNotationMode.value !== 'BPMN' &&
    supportsUmlMultiplicity(relType.value),
)

const allowedSelectedRelTypes = computed<RelationshipType[]>(() => {
  const { src, tgt } = selectedEdgeEndpoints.value
  const relationship = selectedEdgeRelationship.value
  const endpointId = relationship?.sourceRelationshipId ?? relationship?.targetRelationshipId
  if (endpointId) {
    return relationshipEndpointTypes(
      (src ?? tgt)?.elementType, Boolean(relationship?.sourceRelationshipId),
      isArchiMateRelationship(endpointId, workspace.relationshipById, workspace.elementById),
    )
  }
  if (!src || !tgt) return []
  return getAllowedRelationshipTypesInGraph(src.id, tgt.id, workspace.elementById, workspace.relationships, selectedEdgeRelationship.value?.id)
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
    relCrud.value = []
    relIsSystemOfRecord.value = false
    relExchangedObjectIds.value = []
    flowObjectSearch.value = ''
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
  relCrud.value = (rel.crudFlags ?? '').split('')
  relIsSystemOfRecord.value = Boolean(rel.isSystemOfRecord)
  relExchangedObjectIds.value = [...(rel.exchangedObjectIds ?? [])]
  flowObjectSearch.value = ''
  relDirty.value = false
  // Input whose automatic save failed when this relationship was left comes back, still unsaved
  const failed = takeFailedDraft<RelationshipFormDraft>(relationshipDraftKey(rel.id))
  if (failed) {
    applyRelationshipDraft(failed)
    relDirty.value = true
  }
}

interface RelationshipFormDraft {
  type: RelationshipType
  name: string
  description: string
  accessType: AccessType
  influenceModifier: string
  isDirected: boolean
  sourceMultiplicity: string
  targetMultiplicity: string
  sourceRole: string
  targetRole: string
  stereotype: string
  isDefaultFlow: boolean
  conditionExpression: string
  crud: string[]
  isSystemOfRecord: boolean
  exchangedObjectIds: string[]
}

function captureRelationshipDraft(): RelationshipFormDraft {
  return {
    type: relType.value,
    name: relName.value,
    description: relDescription.value,
    accessType: relAccessType.value,
    influenceModifier: relInfluenceModifier.value,
    isDirected: relIsDirected.value,
    sourceMultiplicity: relSourceMultiplicity.value,
    targetMultiplicity: relTargetMultiplicity.value,
    sourceRole: relSourceRole.value,
    targetRole: relTargetRole.value,
    stereotype: relStereotype.value,
    isDefaultFlow: relIsDefaultFlow.value,
    conditionExpression: relConditionExpression.value,
    crud: [...relCrud.value],
    isSystemOfRecord: relIsSystemOfRecord.value,
    exchangedObjectIds: [...relExchangedObjectIds.value],
  }
}

function applyRelationshipDraft(draft: RelationshipFormDraft) {
  relType.value = draft.type
  relName.value = draft.name
  relDescription.value = draft.description
  relAccessType.value = draft.accessType
  relInfluenceModifier.value = draft.influenceModifier
  relIsDirected.value = draft.isDirected
  relSourceMultiplicity.value = draft.sourceMultiplicity
  relTargetMultiplicity.value = draft.targetMultiplicity
  relSourceRole.value = draft.sourceRole
  relTargetRole.value = draft.targetRole
  relStereotype.value = draft.stereotype
  relIsDefaultFlow.value = draft.isDefaultFlow
  relConditionExpression.value = draft.conditionExpression
  relCrud.value = [...draft.crud]
  relIsSystemOfRecord.value = draft.isSystemOfRecord
  relExchangedObjectIds.value = [...draft.exchangedObjectIds]
}

function relationshipDraftKey(id: string) {
  return `relationship:${id}`
}

/** Saves the input of the relationship being left (switch, close); the draft is taken synchronously. */
function autoSaveLeftRelationship(): Promise<boolean> {
  if (!relDirty.value || !relFormId.value) return Promise.resolve(true)
  const id = relFormId.value
  const draft = captureRelationshipDraft()
  relDirty.value = false
  return autoSaveRelationshipDraft(id, draft)
}

async function autoSaveRelationshipDraft(id: string, draft: RelationshipFormDraft): Promise<boolean> {
  const rel = workspace.relationships.find((r) => r.id === id)
  if (!rel || !workspace.canEdit || !workspace.canEditRelationship(id)) return true
  const label = draft.name.trim() || RELATIONSHIP_TYPE_META[draft.type].label
  const ok = await persistRelationshipDraft(rel.id, draft, {
    success: `Änderungen an Beziehung «${label}» gespeichert.`,
    failurePrefix: `Änderungen an Beziehung «${label}» nicht gespeichert`,
  })
  if (ok || !workspace.relationships.some((r) => r.id === id)) return ok
  if (!unmounting && relFormId.value === id) {
    // Still shown: the input is still in the form
    relDirty.value = true
    return false
  }
  // Bring the relationship back with the input, so nothing is lost silently
  stashFailedDraft(relationshipDraftKey(id), draft)
  workspace.selectRelationship(id)
  workspace.setInspectorTab('properties')
  return false
}

watch(
  selectedEdgeRelationship,
  (rel) => {
    if (!rel) {
      autoSaveLeftRelationship()
      syncRelFormFromStore(null)
      return
    }
    if (rel.id !== relFormId.value) {
      autoSaveLeftRelationship()
      syncRelFormFromStore(rel)
    } else if (!relDirty.value) {
      syncRelFormFromStore(rel)
    }
  },
  { immediate: true, deep: true },
)

async function saveRelationshipDetails() {
  const rel = selectedEdgeRelationship.value
  if (!rel) return
  savingRel.value = true
  try {
    if (await persistRelationshipDraft(rel.id, captureRelationshipDraft(), { success: 'Beziehung gespeichert.' })) {
      relDirty.value = false
    }
  } finally {
    savingRel.value = false
  }
}

function notationModeOfRelationship(relationshipId: string): 'ArchiMate' | 'UML' | 'BPMN' | 'Cross' {
  const rel = workspace.relationships.find((r) => r.id === relationshipId)
  const src = rel ? workspace.elementById.get(rel.sourceElementId ?? '') : undefined
  const tgt = rel ? workspace.elementById.get(rel.targetElementId ?? '') : undefined
  if (rel?.sourceRelationshipId || rel?.targetRelationshipId) return 'ArchiMate'
  if (!src || !tgt) return 'Cross'
  if (isArchiMateElement(src.elementType) && isArchiMateElement(tgt.elementType)) return 'ArchiMate'
  if (isUmlElement(src.elementType) && isUmlElement(tgt.elementType)) return 'UML'
  if (isBpmnElement(src.elementType) && isBpmnElement(tgt.elementType)) return 'BPMN'
  return 'Cross'
}

/** Writes a draft to the relationship (which need not be the one shown any more); toasts the outcome. */
async function persistRelationshipDraft(
  relationshipId: string,
  draft: RelationshipFormDraft,
  messages: { success: string; failurePrefix?: string },
): Promise<boolean> {
  const allowMult =
    supportsUmlMultiplicity(draft.type) && notationModeOfRelationship(relationshipId) !== 'ArchiMate'
  const prevUndoId = workspace.lastUndoEntryId
  try {
    await workspace.updateRelationship(relationshipId, {
      relationshipType: draft.type,
      name: draft.name.trim(),
      description: draft.description.trim(),
      accessType: draft.type === 'Access' ? draft.accessType : null,
      influenceModifier:
        draft.type === 'Influence' && draft.influenceModifier.trim() ? draft.influenceModifier.trim() : null,
      isDirected: draft.type === 'Association' ? draft.isDirected : null,
      sourceMultiplicity: allowMult && draft.sourceMultiplicity.trim() ? draft.sourceMultiplicity.trim() : null,
      targetMultiplicity: allowMult && draft.targetMultiplicity.trim() ? draft.targetMultiplicity.trim() : null,
      sourceRole: allowMult && draft.sourceRole.trim() ? draft.sourceRole.trim() : null,
      targetRole: allowMult && draft.targetRole.trim() ? draft.targetRole.trim() : null,
      stereotype: draft.stereotype.trim() ? draft.stereotype.trim() : null,
      isDefaultFlow: draft.type === 'SequenceFlow' ? draft.isDefaultFlow : null,
      conditionExpression:
        draft.type === 'SequenceFlow' && !draft.isDefaultFlow && draft.conditionExpression.trim()
          ? draft.conditionExpression.trim()
          : null,
      crudFlags: draft.type === 'Access' ? normalizeCrudFlags(draft.crud) : null,
      isSystemOfRecord: draft.type === 'Access' ? draft.isSystemOfRecord : false,
      ...(draft.type === 'Flow' ? { exchangedObjectIds: [...draft.exchangedObjectIds] } : {}),
    })
    toast.success(messages.success, workspace.consumeUndoToastAction(prevUndoId))
    return true
  } catch (err) {
    const message = err instanceof Error ? err.message : 'Beziehung konnte nicht gespeichert werden.'
    toast.error(messages.failurePrefix ? `${messages.failurePrefix}: ${message}` : message)
    return false
  }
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
  const prevUndoId = workspace.lastUndoEntryId
  try {
    await workspace.removeEdgeFromView(workspace.activeViewId, workspace.selectedEdgeId)
    toast.info(
      'Beziehung aus dieser View entfernt (sie bleibt im Modell erhalten).',
      workspace.consumeUndoToastAction(prevUndoId),
    )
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
  const prevUndoId = workspace.lastUndoEntryId
  try {
    await workspace.updateViewEdge(workspace.activeViewId, edge.id, {
      sourceHandle: null,
      targetHandle: null,
      waypoints: [],
    })
    toast.info('Verlauf der Beziehung auf Automatik zurückgesetzt.', workspace.consumeUndoToastAction(prevUndoId))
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
  savingView.value = true
  try {
    const draft: ViewFormDraft = {
      name: viewName.value,
      description: viewDescription.value,
      packageId: viewPackageId.value,
    }
    if (await persistViewDraft(v.id, draft, { success: 'View-Eigenschaften gespeichert.' })) viewDirty.value = false
  } finally {
    savingView.value = false
  }
}

/** Writes a draft to the view (which need not be the active one any more); toasts the outcome. */
async function persistViewDraft(
  viewId: string,
  draft: ViewFormDraft,
  messages: { success: string; failurePrefix?: string },
): Promise<boolean> {
  const fail = (message: string) => {
    toast.error(messages.failurePrefix ? `${messages.failurePrefix}: ${message}` : message)
    return false
  }
  const v = workspace.views.find((view) => view.id === viewId)
  if (!v) return false
  if (!draft.name.trim()) return fail('View-Name darf nicht leer sein.')
  const prevUndoId = workspace.lastUndoEntryId
  try {
    await workspace.updateView(v.id, {
      name: draft.name.trim(),
      description: draft.description.trim(),
      packageId: draft.packageId && draft.packageId !== v.packageId ? draft.packageId : undefined,
    })
    toast.success(messages.success, workspace.consumeUndoToastAction(prevUndoId))
    return true
  } catch (err) {
    return fail(err instanceof Error ? err.message : 'View konnte nicht gespeichert werden.')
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
  const prevUndoId = workspace.lastUndoEntryId
  togglingDefaultView.value = true
  const nextDefaultId = isActiveViewDefault.value ? null : v.id
  try {
    await workspace.setDefaultView(nextDefaultId)
    if (nextDefaultId) {
      toast.success(
        `„${v.name}“ als Standard-View für den Workspace festgelegt.`,
        workspace.consumeUndoToastAction(prevUndoId),
      )
    } else {
      toast.info('Standard-View für den Workspace zurückgesetzt.', workspace.consumeUndoToastAction(prevUndoId))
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

/** Open/closed state is kept per person and type (element type, "Relationship", "View"). */
const sectionTypeKey = computed(() => {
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
const railMode = computed(
  () => props.focusMode || (props.portfolioMode && props.detailMode && !portfolioPrefs.contextPinned),
)
const overlayMode = computed(() => props.focusMode || (props.portfolioMode && (railMode.value || props.compact)))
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
  if (event.key === 'Escape' && overlayMode.value && overlayOpen.value && !event.defaultPrevented) {
    // The key is consumed: the focus mode of the diagram stays on (it needs a second Esc)
    event.preventDefault()
    closeOverlay()
  }
}
onMounted(() => window.addEventListener('keydown', onWindowEscape))
onBeforeUnmount(() => window.removeEventListener('keydown', onWindowEscape))

/** ⌘S / Ctrl+S saves the open inspector input (never the browser's "save page"); the editor popup handles it first. */
function onWindowSaveShortcut(event: KeyboardEvent) {
  if (!isSaveShortcut(event) || event.defaultPrevented || !workspace.project) return
  event.preventDefault()
  if (elementDirty.value) void elementFormRef.value?.save()
  else if (relDirty.value) void saveRelationshipDetails()
  else if (viewDirty.value) void saveViewDetails()
}
onMounted(() => window.addEventListener('keydown', onWindowSaveShortcut))
onBeforeUnmount(() => window.removeEventListener('keydown', onWindowSaveShortcut))

/** Esc inside the panel closes the overlay; the key is consumed so the focus mode of the diagram stays on. */
function onPanelEscape(event: KeyboardEvent) {
  if (!overlayMode.value) return
  event.preventDefault()
  closeOverlay()
}

function togglePin() {
  portfolioPrefs.contextPinned = !portfolioPrefs.contextPinned
  overlayOpen.value = false
}

// Focus mode: AI chat and impact analysis triggered from the canvas open the panel as overlay
watch(
  () => [workspace.aiChatFocusRequest?.seq, workspace.analysisTabRequest?.seq, workspace.commentsFocusRequest?.seq],
  () => {
    if (props.focusMode) overlayOpen.value = true
  },
)

// A section requested from elsewhere (e.g. the owner on the portfolio detail page) opens the panel there
watch(
  () => workspace.inspectorSectionRequest,
  async (request) => {
    if (!request) return
    if (overlayMode.value) overlayOpen.value = true
    await nextTick()
    if (workspace.selectedElement) await elementFormRef.value?.jumpToSection(request.section)
    else await jumpToSection(request.section)
  },
)

// Key figures of the current filtering for the portfolio without a selection (PF-45)
const portfolioSummary = computed(() => {
  if (!props.portfolioMode || props.areaHint) return null
  if (String(route.name ?? '').includes('portfolio-data')) {
    const list = portfolioFilters.filteredDataObjects.value
    return {
      kind: 'data' as const,
      total: list.length,
      all: portfolioFilters.dataItems.value.length,
      needs: portfolioFilters.dataNeedsCount.value,
      byRecommendation: [
        { label: 'Mit Personendaten', color: '#a35b00', count: list.filter((i) => i.containsPersonalData).length },
        { label: 'Mit Konflikten', color: '#b91c1c', count: list.filter((i) => i.conflictCodes.length > 0).length },
      ],
    }
  }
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

const relationshipHasNotation = computed(() => {
  if (!selectedEdgeRelationship.value) return false
  return (
    relType.value === 'Access' ||
    relType.value === 'Flow' ||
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
  if (selectedEdgeRelationship.value) {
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
    <button v-if="canPin" type="button" class="rail-btn" title="Kontextpanel anheften" aria-label="Kontextpanel anheften" @click="togglePin">
      <Pin :size="15" />
    </button>
  </nav>

  <aside
    v-show="panelVisible"
    class="inspector-panel"
    :class="{ resizing: isResizing, overlay: overlayMode, 'with-rail': railMode }"
    :style="{ width: `${panelWidth}px` }"
    :aria-label="overlayMode ? 'Kontextpanel' : undefined"
    @keydown.esc="onPanelEscape"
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
        <span
          v-if="workspace.inspectorDirty"
          class="tab-dot tab-dot-unsaved"
          role="img"
          aria-label="Ungespeicherte Änderungen"
          title="Ungespeicherte Änderungen"
        />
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
      <ElementPropertiesForm
        v-else-if="workspace.selectedElement"
        ref="elementFormRef"
        :element-id="workspace.selectedElement.id"
        :node-id="workspace.selectedNodeId"
        auto-save-on-leave
        @dirty-change="elementDirty = $event"
        @open-publication="emit('open-publication')"
        @create-relationship="emit('create-relationship', $event)"
        @open-portfolio-matrix="emit('open-portfolio-matrix', $event)"
        @open-impact="emit('open-impact', $event)"
      />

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
                @click="selectRelationshipEndpoint(selectedEdgeRelationship.sourceElementId, selectedEdgeRelationship.sourceRelationshipId)"
              >
                {{
                  selectedRelationshipEndLabel(selectedEdgeRelationship.sourceElementId, selectedEdgeRelationship.sourceRelationshipId)
                }}
              </button>
            </div>
            <div class="edge-ep">
              <span class="form-label">Ziel</span>
              <button
                type="button"
                class="target-link"
                @click="selectRelationshipEndpoint(selectedEdgeRelationship.targetElementId, selectedEdgeRelationship.targetRelationshipId)"
              >
                {{
                  selectedRelationshipEndLabel(selectedEdgeRelationship.targetElementId, selectedEdgeRelationship.targetRelationshipId)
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
          <fieldset :disabled="!canEditSelectedRel" class="inspector-fieldset">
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

            <fieldset v-if="relType === 'Access' && showCrudControls" class="form-group crud-fieldset">
              <legend class="form-label">CRUD-Semantik</legend>
              <div class="crud-checks">
                <label v-for="f in CRUD_FLAG_OPTIONS" :key="f.flag" class="crud-check">
                  <input v-model="relCrud" type="checkbox" :value="f.flag" @change="relDirty = true" />
                  <span><b>{{ f.flag }}</b> {{ f.label }}</span>
                </label>
              </div>
              <p class="form-hint">
                Ohne Angabe wird die Semantik aus der Zugriffsrichtung abgeleitet (Lesen → R, Schreiben → C/U).
                Löschen (D) musst du immer ausdrücklich angeben.
              </p>
              <label class="crud-check">
                <input v-model="relIsSystemOfRecord" type="checkbox" @change="relDirty = true" />
                <span>Ist führende Quelle für dieses Objekt</span>
              </label>
            </fieldset>

            <div v-else-if="relType === 'Flow'" class="form-group flow-exchanged-box">
              <label class="form-label" for="insp-flow-obj-search">Ausgetauschte Geschäfts-/Datenobjekte</label>
              <div v-if="selectedExchangedObjects.length > 0" class="flow-exchanged-chips">
                <span
                  v-for="obj in selectedExchangedObjects"
                  :key="obj.id"
                  class="flow-exchanged-chip"
                  :title="workspace.getPackagePathLabel(obj.packageId)"
                >
                  <span class="flow-obj-badge">{{ dataLevelOf(obj.elementType) }}</span>
                  <span class="flow-obj-name">{{ obj.title }}</span>
                  <button
                    v-if="canEditSelectedRel"
                    type="button"
                    class="flow-chip-remove"
                    :aria-label="`${obj.title} entfernen`"
                    @click="removeExchangedObject(obj.id)"
                  >
                    <X :size="11" />
                  </button>
                </span>
              </div>
              <div v-else class="form-hint" style="margin-bottom: 6px">
                Noch keine Business Objects oder Data Objects zugeordnet.
              </div>
              <template v-if="canEditSelectedRel">
                <input
                  id="insp-flow-obj-search"
                  v-model="flowObjectSearch"
                  type="search"
                  class="form-input"
                  placeholder="Business Object / Data Object suchen …"
                />
                <div v-if="filteredDataObjectCandidates.length > 0" class="flow-obj-candidates">
                  <button
                    v-for="cand in filteredDataObjectCandidates.slice(0, 12)"
                    :key="cand.id"
                    type="button"
                    class="flow-obj-candidate"
                    @click="addExchangedObject(cand.id)"
                  >
                    <span class="flow-obj-badge">{{ dataLevelOf(cand.elementType) }}</span>
                    <span class="flow-cand-title">{{ cand.title }}</span>
                    <span class="flow-cand-path">{{ workspace.getPackagePathLabel(cand.packageId) }}</span>
                  </button>
                </div>
              </template>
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

        <div v-if="workspace.canEdit" class="inspector-save-bar" :class="{ 'is-dirty': relDirty }">
          <button
            class="btn btn-primary btn-sm"
            type="button"
            :disabled="!relDirty || savingRel"
            @click="saveRelationshipDetails"
          >
            <Save :size="14" />
            {{ savingRel ? 'Speichert …' : 'Beziehung speichern' }}
          </button>
          <UnsavedHint v-if="relDirty" />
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
              : portfolioSummary?.kind === 'data'
                ? 'Wähle ein Business Object oder Data Object in der Landkarte, Matrix oder Liste.'
                : 'Wähle eine Applikation in der Matrix oder Liste.')
          }}
        </p>
        <dl v-if="portfolioSummary" class="portfolio-figures">
          <div>
            <dt>
              {{
                portfolioSummary.kind === 'technologies'
                  ? 'Technologien'
                  : portfolioSummary.kind === 'data'
                    ? 'Objekte'
                    : 'Applikationen'
              }}
            </dt>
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

          <ViewpointSelect v-if="workspace.activeView.viewType.startsWith('ArchiMate')"
            :key="`${workspace.activeView.id}:${viewpointSelectVersion}`" id="insp-viewpoint"
            :disabled="!workspace.canEditActiveViewContent" :model-value="workspace.activeView.viewpointId ?? ''"
            :viewpoints="workspace.viewpoints" :highlight="workspace.highlightViewpointDeviations"
            @update:model-value="changeViewpoint" @update:highlight="workspace.highlightViewpointDeviations = $event"
            @browse="emit('browseViewpoints')" />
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

        <div v-if="workspace.canEdit" class="inspector-save-bar" :class="{ 'is-dirty': viewDirty }">
          <button
            class="btn btn-primary btn-sm"
            type="button"
            :disabled="!viewDirty || savingView"
            @click="saveViewDetails"
          >
            <Save :size="14" />
            {{ savingView ? 'Speichert …' : 'View speichern' }}
          </button>
          <UnsavedHint v-if="viewDirty" />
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

<style scoped src="./inspector/inspectorShared.css"></style>
