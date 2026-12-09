<script setup lang="ts">
import type { EnrichedRelationship } from '@/stores/workspace'
import { relationshipEndLabel } from '@/utils/relationshipEndpoints'
import { isJunctionType } from '@/data/archimate32'
import CatalogReferenceUsage from '@/components/CatalogReferenceUsage.vue'
import PublicPortfolioProfile from '@/components/PublicPortfolioProfile.vue'
import { computed, nextTick, onBeforeUnmount, ref, useId, watch } from 'vue'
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
  Link2,
  Unlink,
  MapPin,
  MessageSquare,
  RotateCcw,
  Building2,
  PieChart,
  Activity,
} from 'lucide-vue-next'
import { useWorkspaceStore } from '@/stores/workspace'
import { useAuthStore } from '@/stores/auth'
import { useToastStore } from '@/stores/toast'
import {
  ALL_BPMN_LOOP_CHARACTERISTICS,
  BPMN_EVENT_DEFINITION_LABELS,
  BPMN_LOOP_CHARACTERISTIC_LABELS,
  DATA_CLASSIFICATION_LABELS,
  DATA_CONFLICT_LABELS,
  DATA_RESIDENCY_LABELS,
  ELEMENT_TYPE_META,
  TECHNOLOGY_STANDARD_STATUS_LABELS,
  formatUmlStereotype,
  getAllowedBpmnEventDefinitions,
  getElementPalette,
  isBpmnActivityType,
  isBpmnDataType,
  isBpmnElement,
  isBpmnEventType,
  isBpmnResizableType,
  isBpmnSubProcessType,
  isDataElementType,
  isOwnerRelevantElementType,
  isTechnologyElementType,
  isUmlElement,
  type BpmnEventDefinition,
  type BpmnLoopCharacteristic,
  type ElementTagDto,
  type ModelElementDto,
} from '@/types/models'
import ArchiMateIcon from '@/components/ArchiMateIcon.vue'
import MarkdownNotesField from '@/components/MarkdownNotesField.vue'
import EntityOwnershipPanel from '@/components/governance/EntityOwnershipPanel.vue'
import SynchronizationPointSection from '@/components/SynchronizationPointSection.vue'
import ElementLinkRow from '@/components/inspector/ElementLinkRow.vue'
import InspectorSection from '@/components/inspector/InspectorSection.vue'
import InspectorSectionNav from '@/components/inspector/InspectorSectionNav.vue'
import UnsavedHint from '@/components/inspector/UnsavedHint.vue'
import {
  ELEMENT_SECTION_ORDER,
  INSPECTOR_SECTION_LABELS,
  isSectionOpen,
  loadSectionState,
  saveSectionState,
  type InspectorSectionId,
  type InspectorSectionState,
} from '@/utils/inspectorSectionState'
import { elementHasNotationSection } from '@/utils/elementDetailTabs'
import { getRecommendationStyle } from '@/utils/portfolioCalculator'
import { formatDataMissingField, formatRetention } from '@/utils/dataPortfolio'
import { stashFailedDraft, takeFailedDraft } from '@/utils/inspectorDraftRecovery'

/**
 * Property sections of a model element (identity, usage, description, ownership, notation, data, catalog, tags,
 * layout). Used by the context panel for the selected element and by the element editor popup. Unsaved input is kept
 * while the same element updates remotely. With `autoSaveOnLeave` (context panel), switching to another element or
 * closing the form saves the input of the element left behind; if that fails, the element is selected again and the
 * input restored.
 */
const props = withDefaults(
  defineProps<{
    elementId: string
    /** ViewNode in the active view; enables the layout section. */
    nodeId?: string | null
    /** Sections to leave out (e.g. the portfolio data when the popup shows the portfolio tabs). */
    hiddenSections?: readonly InspectorSectionId[]
    /** Whitelist: only these sections are shown (the tabs of the element detail view). */
    visibleSections?: readonly InspectorSectionId[]
    showNav?: boolean
    /**
     * Flat presentation (element detail view): no jump bar, sections as static headings, no own save bar – the shell
     * saves every tab with one button.
     */
    flat?: boolean
    /** Save unsaved input automatically when the form switches to another element or is closed. */
    autoSaveOnLeave?: boolean
  }>(),
  {
    nodeId: null,
    hiddenSections: () => [],
    visibleSections: undefined,
    showNav: true,
    flat: false,
    autoSaveOnLeave: false,
  },
)

const emit = defineEmits<{
  'dirty-change': [dirty: boolean]
  'open-publication': []
  'create-relationship': [payload: { sourceElementId: string }]
  'open-portfolio-matrix': [elementId: string]
  'open-impact': [elementId: string]
}>()

const workspace = useWorkspaceStore()
const auth = useAuthStore()
const toast = useToastStore()

const uid = useId()
const sectionIdPrefix = `${uid}-section`
const rootRef = ref<HTMLElement | null>(null)
const SECTION_LABELS = INSPECTOR_SECTION_LABELS

const element = computed(() => workspace.elementById.get(props.elementId) ?? null)
const node = computed(() => {
  if (!props.nodeId) return null
  return (
    workspace.activeView?.nodes.find((n) => n.id === props.nodeId && n.elementId === props.elementId) ?? null
  )
})

const canEditSelectedElement = computed(() => workspace.canEditElement(element.value?.id))
const selectedElementOwner = computed(() =>
  element.value ? workspace.getEffectivePackageOwner(element.value.packageId) : null,
)

const selectedElementIsApplicationComponent = computed(
  () => element.value?.elementType === 'ArchiMate_ApplicationComponent',
)
const selectedElementIsPortfolioTechnology = computed(() => isTechnologyElementType(element.value?.elementType))
const selectedElementIsCapability = computed(() => element.value?.elementType === 'ArchiMate_Capability')
const selectedElementIsDataObject = computed(() => isDataElementType(element.value?.elementType))
const selectedDataGovernance = computed(() => element.value?.dataGovernance ?? null)
const selectedDataItem = computed(() =>
  selectedElementIsDataObject.value && element.value ? workspace.getDataItemForElement(element.value.id) : null,
)
const selectedElementHasPortfolioLink = computed(
  () =>
    selectedElementIsDataObject.value ||
    selectedElementIsApplicationComponent.value ||
    selectedElementIsPortfolioTechnology.value ||
    selectedElementIsCapability.value,
)
const selectedPortfolioItem = computed(() =>
  selectedElementIsApplicationComponent.value && element.value
    ? workspace.getPortfolioItemForElement(element.value.id)
    : null,
)
const selectedCapabilityItem = computed(() =>
  selectedElementIsCapability.value && element.value
    ? workspace.getCapabilityItemForElement(element.value.id)
    : null,
)

watch(
  () =>
    [
      workspace.project?.id ?? null,
      element.value?.id ?? null,
      selectedElementIsApplicationComponent.value || selectedElementIsCapability.value,
    ] as const,
  ([projectId, elId, needsPortfolio]) => {
    if (projectId && elId && needsPortfolio && !workspace.portfolioConfig && !workspace.portfolioLoading) {
      void workspace.ensurePortfolioLoaded().catch(() => {})
    }
  },
  { immediate: true },
)

const packageSelectOptions = computed(() =>
  workspace.packages
    .map((pkg) => ({ id: pkg.id, label: workspace.getPackagePathLabel(pkg.id) }))
    .sort((a, b) => a.label.localeCompare(b.label)),
)

// Form state with dirty tracking so remote updates never overwrite unsaved edits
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
const savingExternalUrl = ref(false)
const copiedUuid = ref(false)

watch(isDirty, (dirty) => emit('dirty-change', dirty))
/** Set while unmounting: the form no longer shows anything, whatever `formElementId` still says. */
let unmounting = false
onBeforeUnmount(() => {
  unmounting = true
  // The isDirty watcher no longer runs once unmounting: tell the parent directly
  if (isDirty.value) emit('dirty-change', false)
  void autoSaveLeftElement()
})

/** Snapshot of the form input, so it can be saved for an element that is no longer shown. */
interface ElementFormDraft {
  packageId: string
  title: string
  alias: string
  description: string
  notes: string
  stereotype: string
  attributesText: string
  operationsText: string
  bpmnEventDef: BpmnEventDefinition
  bpmnIsInterrupting: boolean
  bpmnLoop: BpmnLoopCharacteristic
  bpmnIsForCompensation: boolean
  bpmnIsAdHoc: boolean
  bpmnIsExpanded: boolean
  bpmnIsCollection: boolean
  bpmnDataState: string
  tags: ElementTagDto[]
}

function captureDraft(): ElementFormDraft {
  return {
    packageId: formPackageId.value,
    title: formTitle.value,
    alias: formAlias.value,
    description: formDescription.value,
    notes: formNotes.value,
    stereotype: formStereotype.value,
    attributesText: formAttributesText.value,
    operationsText: formOperationsText.value,
    bpmnEventDef: formBpmnEventDef.value,
    bpmnIsInterrupting: formBpmnIsInterrupting.value,
    bpmnLoop: formBpmnLoop.value,
    bpmnIsForCompensation: formBpmnIsForCompensation.value,
    bpmnIsAdHoc: formBpmnIsAdHoc.value,
    bpmnIsExpanded: formBpmnIsExpanded.value,
    bpmnIsCollection: formBpmnIsCollection.value,
    bpmnDataState: formBpmnDataState.value,
    tags: formTags.value.map((t) => ({ key: t.key, value: t.value })),
  }
}

function applyDraft(draft: ElementFormDraft) {
  formPackageId.value = draft.packageId
  formTitle.value = draft.title
  formAlias.value = draft.alias
  formDescription.value = draft.description
  formNotes.value = draft.notes
  formStereotype.value = draft.stereotype
  formAttributesText.value = draft.attributesText
  formOperationsText.value = draft.operationsText
  formBpmnEventDef.value = draft.bpmnEventDef
  formBpmnIsInterrupting.value = draft.bpmnIsInterrupting
  formBpmnLoop.value = draft.bpmnLoop
  formBpmnIsForCompensation.value = draft.bpmnIsForCompensation
  formBpmnIsAdHoc.value = draft.bpmnIsAdHoc
  formBpmnIsExpanded.value = draft.bpmnIsExpanded
  formBpmnIsCollection.value = draft.bpmnIsCollection
  formBpmnDataState.value = draft.bpmnDataState
  formTags.value = draft.tags.map((t) => ({ ...t }))
}

function syncElementFormFromStore(el: typeof element.value) {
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
  // Input whose automatic save failed when this element was left comes back, still unsaved
  const failed = takeFailedDraft<ElementFormDraft>(elementDraftKey(el.id))
  if (failed) {
    applyDraft(failed)
    isDirty.value = true
  }
}

function elementDraftKey(id: string) {
  return `element:${id}`
}

/**
 * Saves the input of the element being left (switch, close, leaving the workspace). The draft is taken synchronously,
 * so the caller may move on right away. Resolves false if the save failed.
 */
function autoSaveLeftElement(): Promise<boolean> {
  if (!props.autoSaveOnLeave || !isDirty.value || !formElementId.value) return Promise.resolve(true)
  const id = formElementId.value
  const draft = captureDraft()
  isDirty.value = false
  return autoSaveElementDraft(id, draft)
}

async function autoSaveElementDraft(id: string, draft: ElementFormDraft): Promise<boolean> {
  const el = workspace.elementById.get(id)
  if (!el || !workspace.canEditElement(id)) return true
  const label = draft.title.trim() || el.title
  const ok = await persistElementDraft(el, draft, {
    success: `Änderungen an «${label}» gespeichert.`,
    failurePrefix: `Änderungen an «${label}» nicht gespeichert`,
  })
  if (ok || !workspace.elementById.has(id)) return ok
  if (!unmounting && formElementId.value === id) {
    // Still shown: the input is still in the form
    isDirty.value = true
    return false
  }
  // Bring the element back with the input, so nothing is lost silently
  stashFailedDraft(elementDraftKey(id), draft)
  workspace.selectElement(id)
  workspace.setInspectorTab('properties')
  return false
}

// Re-sync when switching element, or when the same element updates remotely while NOT dirty
watch(
  element,
  (el) => {
    if (!el) {
      void autoSaveLeftElement()
      syncElementFormFromStore(null)
      return
    }
    if (el.id !== formElementId.value) {
      void autoSaveLeftElement()
      syncElementFormFromStore(el)
    } else if (!isDirty.value) {
      syncElementFormFromStore(el)
    }
  },
  { immediate: true, deep: true },
)

const elementViews = computed(() => (element.value ? workspace.getViewsForElement(element.value.id) : []))
function otherEndpointLabel(item: EnrichedRelationship): string {
  if (item.otherElement) return item.otherElement.title
  const relationshipId = item.direction === 'outgoing'
    ? item.relationship.targetRelationshipId : item.relationship.sourceRelationshipId
  return relationshipEndLabel(null, relationshipId, workspace.elementById, workspace.relationshipById)
}

const elementRelationships = computed(() =>
  element.value ? workspace.getRelationshipsForElement(element.value.id) : [],
)

const exchangedInFlows = computed(() => {
  const el = element.value
  if (!el || !isDataElementType(el.elementType)) return []
  return workspace.relationships
    .filter((r) => r.relationshipType === 'Flow' && r.exchangedObjectIds?.includes(el.id))
    .map((rel) => ({
      rel,
      sourceTitle: relationshipEndLabel(rel.sourceElementId, rel.sourceRelationshipId, workspace.elementById, workspace.relationshipById),
      targetTitle: relationshipEndLabel(rel.targetElementId, rel.targetRelationshipId, workspace.elementById, workspace.relationshipById),
    }))
})

const selectedElementMeta = computed(() => (element.value ? ELEMENT_TYPE_META[element.value.elementType] : null))
const selectedElementIsUml = computed(() => (element.value ? isUmlElement(element.value.elementType) : false))
const selectedElementIsBpmn = computed(() => (element.value ? isBpmnElement(element.value.elementType) : false))
const selectedElementIsBpmnEvent = computed(() =>
  element.value ? isBpmnEventType(element.value.elementType) : false,
)
const selectedElementIsBpmnActivity = computed(() =>
  element.value ? isBpmnActivityType(element.value.elementType) : false,
)
const selectedElementIsBpmnSubProcess = computed(() =>
  element.value ? isBpmnSubProcessType(element.value.elementType) : false,
)
const selectedElementIsBpmnData = computed(() => (element.value ? isBpmnDataType(element.value.elementType) : false))
const allowedSelectedBpmnEventDefs = computed(() =>
  element.value ? getAllowedBpmnEventDefinitions(element.value.elementType) : [],
)
const selectedElementPalette = computed(() => (element.value ? getElementPalette(element.value.elementType) : null))

// ---------------------------------------------------------------- layout of the node in the active view
const selectedNodeParentLabel = computed(() => {
  const vn = node.value
  if (!vn?.parentNodeId || !workspace.activeView) return null
  const parentNode = workspace.activeView.nodes.find((n) => n.id === vn.parentNodeId)
  if (!parentNode) return null
  const parentEl = workspace.elementById.get(parentNode.elementId)
  return parentEl ? `${parentEl.title} (${ELEMENT_TYPE_META[parentEl.elementType].shortLabel})` : null
})

const selectedNodeIsResizable = computed(() => {
  const el = element.value
  if (!node.value || !el) return false
  if (isBpmnElement(el.elementType)) {
    return isBpmnResizableType(el.elementType)
  }
  const meta = ELEMENT_TYPE_META[el.elementType]
  if (
    meta.umlShape &&
    ['initial', 'final', 'flow-final', 'diamond', 'fork-join', 'history', 'actor', 'port'].includes(meta.umlShape)
  ) {
    return false
  }
  return true
})

const selectedNodeHeightOnly = computed(() => element.value?.elementType === 'UML_ExecutionSpecification')

const selectedNodeDefaultSize = computed<{ width: number; height: number }>(() => {
  const el = element.value
  if (!el) return { width: 220, height: 96 }
  const meta = ELEMENT_TYPE_META[el.elementType]
  if (el.elementType === 'BPMN_Pool' && el.bpmnIsExpanded === false) {
    return { width: 760, height: 76 }
  }
  return {
    width: meta.defaultWidth || 220,
    height: meta.defaultHeight || 100,
  }
})

const selectedNodeMinSize = computed<{ minW: number; minH: number }>(() => {
  const el = element.value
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
  () => [node.value?.id ?? null, node.value?.width ?? null, node.value?.height ?? null],
  () => {
    const vn = node.value
    if (!vn) return
    nodeWidthInput.value = Math.round(vn.width || selectedNodeDefaultSize.value.width)
    nodeHeightInput.value = Math.round(vn.height || selectedNodeDefaultSize.value.height)
  },
  { immediate: true },
)

const selectedNodeHasCustomSize = computed(() => {
  const vn = node.value
  if (!vn) return false
  return (
    Math.round(vn.width) !== selectedNodeDefaultSize.value.width ||
    Math.round(vn.height) !== selectedNodeDefaultSize.value.height
  )
})

async function commitSelectedNodeSize() {
  const vn = node.value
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
  const vn = node.value
  const view = workspace.activeView
  if (!vn || !view || !workspace.canEdit || savingNodeSize.value) return
  const def = selectedNodeDefaultSize.value
  nodeWidthInput.value = def.width
  nodeHeightInput.value = def.height
  const prevUndoId = workspace.lastUndoEntryId
  savingNodeSize.value = true
  try {
    await workspace.commitNodePosition(view.id, vn.id, vn.x, vn.y, def.width, def.height)
    toast.info(
      `Standardgrösse (${def.width} × ${def.height} px) wiederhergestellt.`,
      workspace.consumeUndoToastAction(prevUndoId),
    )
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Standardgrösse konnte nicht gesetzt werden.')
  } finally {
    savingNodeSize.value = false
  }
}

async function detachSelectedNodeFromParent() {
  const vn = node.value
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
  const prevUndoId = workspace.lastUndoEntryId
  try {
    await workspace.commitNodePosition(view.id, vn.id, absX, absY, undefined, undefined, {
      parentNodeId: null,
      updateParent: true,
    })
    toast.info('Darstellung aus dem Container gelöst.', workspace.consumeUndoToastAction(prevUndoId))
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Darstellung konnte nicht gelöst werden.')
  }
}

// ---------------------------------------------------------------- editing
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

/** Saves the changed fields; returns false if nothing could be saved (validation or server error). */
async function saveElement(): Promise<boolean> {
  const el = element.value
  if (!el) return false
  savingElement.value = true
  try {
    const ok = await persistElementDraft(el, captureDraft(), { success: 'Element gespeichert.' })
    if (ok) isDirty.value = false
    return ok
  } finally {
    savingElement.value = false
  }
}

async function changeJunctionVariant(element: ModelElementDto, event: Event) {
  const select = event.target as HTMLSelectElement
  const type = select.value
  if (type !== 'ArchiMate_AndJunction' && type !== 'ArchiMate_OrJunction') return
  try {
    await workspace.updateElement(element.id, { elementType: type })
  } catch (error) {
    select.value = element.elementType
    toast.error(error instanceof Error ? error.message : 'Die Variante konnte nicht gespeichert werden.')
  }
}

/** Writes a draft to `el` (which need not be the element shown any more); toasts the outcome. */
async function persistElementDraft(
  el: ModelElementDto,
  draft: ElementFormDraft,
  messages: { success: string; failurePrefix?: string },
): Promise<boolean> {
  const fail = (message: string) => {
    toast.error(messages.failurePrefix ? `${messages.failurePrefix}: ${message}` : message)
    return false
  }
  if (!draft.title.trim() && !isJunctionType(el.elementType)) return fail('Titel darf nicht leer sein.')

  const type = el.elementType
  const meta = ELEMENT_TYPE_META[type]
  const isBpmnActivity = isBpmnActivityType(type)
  const isBpmnSubProcess = isBpmnSubProcessType(type)

  const cleanedTags = draft.tags
    .map((t) => ({ key: t.key.trim(), value: t.value.trim() }))
    .filter((t) => t.key.length > 0)

  const cleanedAttributes = draft.attributesText
    .split('\n')
    .map((l) => l.trim())
    .filter((l) => l.length > 0)

  const cleanedOperations = draft.operationsText
    .split('\n')
    .map((l) => l.trim())
    .filter((l) => l.length > 0)

  try {
    // Column-granular PATCH: only send fields that actually changed so concurrent editors don't clobber each other
    const patch: Parameters<typeof workspace.updateElement>[1] = {}
    if (draft.title.trim() !== el.title) patch.title = draft.title.trim()
    if (draft.packageId && draft.packageId !== el.packageId) patch.packageId = draft.packageId
    if (draft.alias.trim() !== (el.alias || '')) patch.alias = draft.alias.trim()
    if (draft.description.trim() !== (el.description || '')) patch.description = draft.description.trim()
    if (draft.notes !== (el.notes || '')) patch.notes = draft.notes

    const prevTagsJson = JSON.stringify((el.tags || []).map((t) => ({ key: t.key, value: t.value })))
    if (JSON.stringify(cleanedTags) !== prevTagsJson) patch.tags = cleanedTags

    if ((isUmlElement(type) || el.stereotype) && draft.stereotype.trim() !== (el.stereotype || '')) {
      patch.stereotype = draft.stereotype.trim() || null
    }
    if (
      (meta?.supportsAttributes || (el.attributes?.length ?? 0) > 0) &&
      JSON.stringify(cleanedAttributes) !== JSON.stringify(el.attributes || [])
    ) {
      patch.attributes = cleanedAttributes
    }
    if (
      (meta?.supportsOperations || (el.operations?.length ?? 0) > 0) &&
      JSON.stringify(cleanedOperations) !== JSON.stringify(el.operations || [])
    ) {
      patch.operations = cleanedOperations
    }

    if (isBpmnElement(type)) {
      if (isBpmnEventType(type) && draft.bpmnEventDef !== (el.bpmnEventDefinition ?? 'None')) {
        patch.bpmnEventDefinition = draft.bpmnEventDef
      }
      if (
        (type === 'BPMN_StartEvent' || type === 'BPMN_BoundaryEvent') &&
        draft.bpmnIsInterrupting !== (el.bpmnIsInterrupting !== false)
      ) {
        patch.bpmnIsInterrupting = draft.bpmnIsInterrupting
      }
      if (isBpmnActivity && draft.bpmnLoop !== (el.bpmnLoopCharacteristic ?? 'None')) {
        patch.bpmnLoopCharacteristic = draft.bpmnLoop
      }
      if (isBpmnActivity && draft.bpmnIsForCompensation !== Boolean(el.bpmnIsForCompensation)) {
        patch.bpmnIsForCompensation = draft.bpmnIsForCompensation
      }
      if (isBpmnSubProcess && draft.bpmnIsAdHoc !== Boolean(el.bpmnIsAdHoc)) {
        patch.bpmnIsAdHoc = draft.bpmnIsAdHoc
      }
      if (
        (isBpmnSubProcess || type === 'BPMN_Pool') &&
        draft.bpmnIsExpanded !== (el.bpmnIsExpanded !== false)
      ) {
        patch.bpmnIsExpanded = draft.bpmnIsExpanded
      }
      if (
        (type === 'BPMN_DataObject' || type === 'BPMN_DataInput' || type === 'BPMN_DataOutput') &&
        draft.bpmnIsCollection !== Boolean(el.bpmnIsCollection)
      ) {
        patch.bpmnIsCollection = draft.bpmnIsCollection
      }
      if (isBpmnDataType(type) && draft.bpmnDataState.trim() !== (el.bpmnDataState || '')) {
        patch.bpmnDataState = draft.bpmnDataState.trim() || null
      }
    }

    const prevUndoId = workspace.lastUndoEntryId
    if (Object.keys(patch).length > 0) {
      await workspace.updateElement(el.id, patch)
    }
    toast.success(messages.success, workspace.consumeUndoToastAction(prevUndoId))
    return true
  } catch (err) {
    return fail(err instanceof Error ? err.message : 'Änderungen konnten nicht gespeichert werden.')
  }
}

function discardElementChanges() {
  syncElementFormFromStore(element.value)
}

async function saveElementExternalUrl(nextUrl: string | null) {
  const el = element.value
  if (!el || !canEditSelectedElement.value || savingExternalUrl.value) return
  if ((el.externalUrl ?? null) === nextUrl) return
  const prevUndoId = workspace.lastUndoEntryId
  savingExternalUrl.value = true
  try {
    await workspace.updateElement(el.id, { externalUrl: nextUrl })
    toast.success(
      nextUrl ? 'Link gespeichert.' : 'Link entfernt.',
      workspace.consumeUndoToastAction(prevUndoId),
    )
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Link konnte nicht gespeichert werden.')
  } finally {
    savingExternalUrl.value = false
  }
}

async function deleteSelectedElement() {
  const el = element.value
  if (!el) return
  if (!window.confirm(`Element „${el.title}“ vollständig aus dem Modell und allen Views löschen?`)) {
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
  if (!workspace.activeViewId || !node.value) return
  const prevUndoId = workspace.lastUndoEntryId
  try {
    await workspace.removeNodeFromView(workspace.activeViewId, node.value.id)
    toast.info('Darstellung aus aktueller View entfernt.', workspace.consumeUndoToastAction(prevUndoId))
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Darstellung konnte nicht entfernt werden.')
  }
}

async function placeSelectedElementInActiveView() {
  const el = element.value
  if (!el || !workspace.activeViewId) return
  const prevUndoId = workspace.lastUndoEntryId
  try {
    await workspace.placeExistingElementInActiveView(el.id)
    toast.success(`„${el.title}“ in aktueller View platziert.`, workspace.consumeUndoToastAction(prevUndoId))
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

// ---------------------------------------------------------------- sections (REQ-IA-02 MO-40…44)
/** Relationships of the usage section are one line each; the ids of the unfolded ones are kept per element. */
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
  () => props.elementId,
  () => {
    expandedRelIds.value = new Set()
  },
)

/** Open/closed state is kept per person and element type. */
const sectionTypeKey = computed(() => element.value?.elementType ?? 'Element')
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
  const section = rootRef.value?.querySelector<HTMLElement>(`[data-section-id="${CSS.escape(id)}"]`)
  const container = section?.closest<HTMLElement>('.inspector-scroll')
  if (!section || !container) return
  // The jump bar is sticky and wraps onto several lines, so its real height is the offset
  const navHeight = container.querySelector<HTMLElement>('.inspector-section-nav')?.offsetHeight ?? 0
  const top =
    section.getBoundingClientRect().top - container.getBoundingClientRect().top + container.scrollTop - navHeight
  container.scrollTo({ top: Math.max(0, top), behavior: 'smooth' })
}

const selectedElementHasNotation = computed(() => (element.value ? elementHasNotationSection(element.value) : false))

/** Sections an element actually has; sections without content are left out (MO-40). */
const elementSectionSet = computed(() => {
  const el = element.value
  const present = new Set<InspectorSectionId>()
  if (!el) return present
  present.add('identity')
  present.add('description')
  if (isOwnerRelevantElementType(el.elementType)) present.add('ownership')
  if (selectedElementHasNotation.value) present.add('notation')
  if (selectedElementHasPortfolioLink.value) present.add('data')
  if (el.elementType === 'ArchiMate_ImplementationEvent') present.add('sync')
  if (el.catalogReference || workspace.canEditPackage(el.packageId)) present.add('catalog')
  if (canEditSelectedElement.value || formTags.value.length > 0) present.add('tags')
  present.add('usage')
  if (node.value) present.add('layout')
  for (const hidden of props.hiddenSections) present.delete(hidden)
  if (props.visibleSections) {
    for (const id of [...present]) if (!props.visibleSections.includes(id)) present.delete(id)
  }
  return present
})

/** Sections whose drafts differ from the element, so the detail view can mark the tab they sit in. */
const dirtySections = computed(() => {
  const dirty = new Set<InspectorSectionId>()
  const el = element.value
  if (!el || !isDirty.value) return dirty
  if (formTitle.value !== el.title || formAlias.value !== (el.alias || '') || formPackageId.value !== el.packageId) {
    dirty.add('identity')
  }
  if (formDescription.value !== (el.description || '') || formNotes.value !== (el.notes || '')) dirty.add('description')
  const draftTags = JSON.stringify(formTags.value.map((t) => [t.key, t.value]))
  if (draftTags !== JSON.stringify((el.tags || []).map((t) => [t.key, t.value]))) dirty.add('tags')
  if (
    formStereotype.value !== (el.stereotype || '') ||
    formAttributesText.value !== (el.attributes || []).join('\n') ||
    formOperationsText.value !== (el.operations || []).join('\n') ||
    formBpmnEventDef.value !== (el.bpmnEventDefinition ?? 'None') ||
    formBpmnIsInterrupting.value !== (el.bpmnIsInterrupting !== false) ||
    formBpmnLoop.value !== (el.bpmnLoopCharacteristic ?? 'None') ||
    formBpmnIsForCompensation.value !== Boolean(el.bpmnIsForCompensation) ||
    formBpmnIsAdHoc.value !== Boolean(el.bpmnIsAdHoc) ||
    formBpmnIsExpanded.value !== (el.bpmnIsExpanded !== false) ||
    formBpmnIsCollection.value !== Boolean(el.bpmnIsCollection) ||
    formBpmnDataState.value !== (el.bpmnDataState || '')
  ) {
    dirty.add('notation')
  }
  // Something is marked dirty but no tracked field differs (e.g. catalog input): attribute it to the identity
  if (dirty.size === 0) dirty.add('identity')
  return dirty
})

const navSections = computed(() =>
  ELEMENT_SECTION_ORDER.filter((id) => elementSectionSet.value.has(id)).map((id) => ({
    id,
    label: INSPECTOR_SECTION_LABELS[id],
  })),
)

defineExpose({
  isDirty,
  save: saveElement,
  /** Saves pending input like leaving the element does (only with `autoSaveOnLeave`); false if that failed. */
  flush: autoSaveLeftElement,
  discard: discardElementChanges,
  jumpToSection,
  navSections,
  dirtySections,
})
</script>

<template>
  <div ref="rootRef" class="element-properties-form">
    <template v-if="element">
      <InspectorSectionNav v-if="showNav && !flat" :sections="navSections" @jump="jumpToSection" />

      <!-- 1. Identität -->
      <InspectorSection
        v-if="elementSectionSet.has('identity')"
        :id-prefix="sectionIdPrefix"
        id="identity"
        :title="SECTION_LABELS.identity"
        :open="isOpen('identity')"
        :static="flat"
        @toggle="toggleSection('identity')"
      >
        <template #actions>
          <button
            class="icon-btn"
            type="button"
            title="ID kopieren"
            aria-label="ID kopieren"
            @click="copyUuid(element!.id)"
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
              <ArchiMateIcon :type="element.elementType" :size="13" />
              {{ ELEMENT_TYPE_META[element.elementType].label }}
            </span>

            <button
              class="btn btn-xs btn-secondary"
              type="button"
              title="Auswirkung dieses Elements analysieren"
              @click="emit('open-impact', element.id)"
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
            <label class="form-label" :for="`${uid}-title`">Titel{{ isJunctionType(element?.elementType) ? '' : ' *' }}</label>
            <input
              :id="`${uid}-title`"
              v-model="formTitle"
              type="text"
              class="form-input"
              :required="!isJunctionType(element.elementType)"
              @input="markDirty"
              @keydown.enter.prevent="saveElement"
            />
          </div>
          <div v-if="isJunctionType(element.elementType)" class="form-group">
            <label class="form-label" :for="`${uid}-junction-variant`">Variante</label>
            <select :id="`${uid}-junction-variant`" class="form-input" :value="element.elementType"
              @change="changeJunctionVariant(element, $event)">
              <option value="ArchiMate_AndJunction">Und (alle nehmen teil)</option>
              <option value="ArchiMate_OrJunction">Oder (mindestens eines nimmt teil)</option>
            </select>
          </div>
        </fieldset>

        <ElementLinkRow
          :url="element.externalUrl"
          :can-edit="canEditSelectedElement"
          :saving="savingExternalUrl"
          :entity-key="element.id"
          @save="saveElementExternalUrl"
        />

        <fieldset :disabled="!canEditSelectedElement" class="inspector-fieldset">
          <div class="form-group">
            <label class="form-label" :for="`${uid}-alias`">Alias</label>
            <input
              :id="`${uid}-alias`"
              v-model="formAlias"
              type="text"
              class="form-input"
              placeholder="z. B. GPM"
              @input="markDirty"
              @keydown.enter.prevent="saveElement"
            />
          </div>

          <div v-if="packageSelectOptions.length > 0" class="form-group">
            <label class="form-label" :for="`${uid}-el-pkg`">Package</label>
            <select
              :id="`${uid}-el-pkg`"
              v-model="formPackageId"
              class="form-select"
              :disabled="!workspace.canManageElement(element?.id)"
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
        v-if="elementSectionSet.has('usage')"
        :id-prefix="sectionIdPrefix"
        id="usage"
        :title="SECTION_LABELS.usage"
        :open="isOpen('usage')"
        :static="flat"
        @toggle="toggleSection('usage')"
      >
        <template #actions>
          <button
            v-if="!node && workspace.activeViewId && workspace.canEditActiveViewContent"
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
            @click="emit('create-relationship', { sourceElementId: element!.id })"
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
            @click="workspace.jumpToElementInView(v.id, element!.id)"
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
                <span class="rel-line-target">{{ otherEndpointLabel(item) }}</span>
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

        <template v-if="element && isDataElementType(element.elementType)">
          <div class="usage-subhead usage-subhead-spaced">
            <GitBranch :size="13" />
            Ausgetauscht in Flow-Beziehungen ({{ exchangedInFlows.length }})
          </div>
          <div v-if="exchangedInFlows.length === 0" class="empty-hint">
            Dieses Objekt ist keiner Flow-Beziehung zugeordnet.
          </div>
          <div v-else class="flow-usage-list">
            <button
              v-for="entry in exchangedInFlows"
              :key="entry.rel.id"
              type="button"
              class="flow-usage-btn"
              @click="workspace.selectRelationship(entry.rel.id)"
            >
              <span>{{ entry.sourceTitle }} → {{ entry.targetTitle }}</span>
              <span v-if="entry.rel.name" class="alias-mini">{{ entry.rel.name }}</span>
            </button>
          </div>
        </template>
      </InspectorSection>

      <!-- 2. Beschreibung & Notizen -->
      <InspectorSection
        v-if="elementSectionSet.has('description')"
        :id-prefix="sectionIdPrefix"
        id="description"
        :title="SECTION_LABELS.description"
        :open="isOpen('description')"
        :static="flat"
        @toggle="toggleSection('description')"
      >
        <fieldset :disabled="!canEditSelectedElement" class="inspector-fieldset">
          <div class="form-group">
            <label class="form-label" :for="`${uid}-desc`">Beschreibung</label>
            <textarea
              :id="`${uid}-desc`"
              v-model="formDescription"
              class="form-textarea"
              placeholder="Fachliche / technische Beschreibung …"
              @input="markDirty"
            />
          </div>

          <div class="form-group">
            <MarkdownNotesField
              :id="`${uid}-notes`"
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
        :id-prefix="sectionIdPrefix"
        v-if="elementSectionSet.has('ownership')"
        id="ownership"
        :title="SECTION_LABELS.ownership"
        :open="isOpen('ownership')"
        :static="flat"
        @toggle="toggleSection('ownership')"
      >
        <EntityOwnershipPanel
          :key="`own-el-${element.id}`"
          entity-kind="Element"
          :entity-id="element.id"
        />
      </InspectorSection>

      <!-- 4. Notation -->
      <InspectorSection
        :id-prefix="sectionIdPrefix"
        v-if="elementSectionSet.has('notation')"
        id="notation"
        :title="SECTION_LABELS.notation"
        :open="isOpen('notation')"
        :static="flat"
        @toggle="toggleSection('notation')"
      >
        <fieldset :disabled="!canEditSelectedElement" class="inspector-fieldset">
          <!-- BPMN 2.0.2 Properties -->
          <div v-if="selectedElementIsBpmn" class="uml-rel-ends-box" style="margin-bottom: 10px">
            <div class="uml-rel-ends-title">BPMN-Eigenschaften</div>

            <div v-if="selectedElementIsBpmnEvent" class="form-group">
              <label class="form-label" :for="`${uid}-bpmn-ev`">Event-Trigger</label>
              <select
                :id="`${uid}-bpmn-ev`"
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
                element.elementType === 'BPMN_StartEvent' ||
                element.elementType === 'BPMN_BoundaryEvent'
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
              <label class="form-label" :for="`${uid}-bpmn-loop`">Schleifen- / Multi-Instanz-Marker</label>
              <select
                :id="`${uid}-bpmn-loop`"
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
                element.elementType === 'BPMN_Pool'
              "
              class="form-group"
            >
              <label class="rel-checkbox">
                <input v-model="formBpmnIsExpanded" type="checkbox" @change="markDirty" />
                <span>
                  {{
                    element.elementType === 'BPMN_Pool'
                      ? 'White-Box Pool (aufgeklappt)'
                      : 'Aufgeklappt (Container)'
                  }}
                </span>
              </label>
            </div>

            <div v-if="selectedElementIsBpmnData" class="form-group">
              <label class="form-label" :for="`${uid}-bpmn-state`">Daten-Zustand</label>
              <input
                :id="`${uid}-bpmn-state`"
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
                element.elementType === 'BPMN_DataObject' ||
                element.elementType === 'BPMN_DataInput' ||
                element.elementType === 'BPMN_DataOutput'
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
          <div v-if="selectedElementIsUml || element.stereotype" class="form-group">
            <label class="form-label" :for="`${uid}-stereo`">UML-Stereotyp</label>
            <input
              :id="`${uid}-stereo`"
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
              (element.attributes?.length ?? 0) > 0
            "
            class="form-group"
          >
            <label class="form-label" :for="`${uid}-attrs`">
              {{ selectedElementMeta?.attributesLabel || 'Attribute' }} (1 Zeile / Eintrag)
            </label>
            <textarea
              :id="`${uid}-attrs`"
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
              (element.operations?.length ?? 0) > 0
            "
            class="form-group"
          >
            <label class="form-label" :for="`${uid}-ops`">
              {{ selectedElementMeta?.operationsLabel || 'Operationen' }} (1 Zeile / Eintrag)
            </label>
            <textarea
              :id="`${uid}-ops`"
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
        :id-prefix="sectionIdPrefix"
        v-if="elementSectionSet.has('data')"
        id="data"
        :title="SECTION_LABELS.data"
        :open="isOpen('data')"
        :static="flat"
        @toggle="toggleSection('data')"
      >
      <div v-if="selectedElementHasPortfolioLink && element" class="portfolio-compact-row">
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
              element.technologyStandardStatus
            "
            class="portfolio-tech-pill"
          >
            {{ TECHNOLOGY_STANDARD_STATUS_LABELS[element.technologyStandardStatus] }}
          </span>
          <span
            v-else-if="selectedElementIsDataObject && selectedDataGovernance?.classification"
            class="portfolio-tech-pill"
          >
            {{ DATA_CLASSIFICATION_LABELS[selectedDataGovernance.classification] }}
          </span>
          <span
            v-else-if="selectedElementIsCapability && selectedCapabilityItem"
            class="portfolio-tech-pill"
          >
            L{{ selectedCapabilityItem.level }} · {{ selectedCapabilityItem.activeApplicationCount }}
            {{ selectedCapabilityItem.activeApplicationCount === 1 ? 'App' : 'Apps' }}
          </span>
        </div>

        <button
          type="button"
          class="btn btn-xs btn-secondary"
          @click="emit('open-portfolio-matrix', element.id)"
        >
          Im Portfolio öffnen <ExternalLink :size="11" />
        </button>
      </div>

      <dl v-if="selectedElementIsDataObject && element" class="data-summary" aria-label="Datenangaben">
        <div>
          <dt>Personendaten</dt>
          <dd>
            {{
              selectedDataGovernance?.containsPersonalData == null
                ? 'Offen'
                : selectedDataGovernance.containsPersonalData
                  ? selectedDataGovernance.isSensitive
                    ? 'Ja, besonders schützenswert'
                    : 'Ja'
                  : 'Nein'
            }}
          </dd>
        </div>
        <div>
          <dt>Aufbewahrung</dt>
          <dd>{{ formatRetention(selectedDataGovernance?.retentionMonths) }}</dd>
        </div>
        <div>
          <dt>Datenhaltung</dt>
          <dd>{{ selectedDataGovernance?.residency ? DATA_RESIDENCY_LABELS[selectedDataGovernance.residency] : '–' }}</dd>
        </div>
        <div v-if="selectedDataItem">
          <dt>Führendes System</dt>
          <dd>{{ selectedDataItem.systemOfRecordTitle || '–' }}</dd>
        </div>
        <div v-if="selectedDataItem && selectedDataItem.missingFields.length > 0" class="data-summary-needs">
          <dt>Pflegebedarf</dt>
          <dd>{{ selectedDataItem.missingFields.map(formatDataMissingField).join(' · ') }}</dd>
        </div>
        <div v-if="selectedDataItem && selectedDataItem.conflictCodes.length > 0" class="data-summary-needs">
          <dt>Konflikte</dt>
          <dd>{{ selectedDataItem.conflictCodes.map((c) => DATA_CONFLICT_LABELS[c]).join(' · ') }}</dd>
        </div>
      </dl>
      </InspectorSection>

      <!-- Synchronisation (Implementation Event) -->
      <InspectorSection
        :id-prefix="sectionIdPrefix"
        v-if="elementSectionSet.has('sync')"
        id="sync"
        :title="SECTION_LABELS.sync"
        :open="isOpen('sync')"
        :static="flat"
        @toggle="toggleSection('sync')"
      >
        <SynchronizationPointSection
          :key="`sync-${element.id}`"
          :element-id="element.id"
          :pending-title="formTitle"
        />
      </InspectorSection>

      <!-- 6. Katalog -->
      <InspectorSection
        :id-prefix="sectionIdPrefix"
        v-if="elementSectionSet.has('catalog')"
        id="catalog"
        :title="SECTION_LABELS.catalog"
        :open="isOpen('catalog')"
        :static="flat"
        @toggle="toggleSection('catalog')"
      >
        <div v-if="element.catalogReference" class="catalog-reference-head">
          <span>
            {{ element.catalogReference.publisher }} · Version
            {{ element.catalogReference.version }}
            {{ element.catalogReference.deprecated ? ' · Auslaufend' : '' }}
          </span>
          <button
            v-if="workspace.canEditPackage(element.packageId)"
            class="btn btn-xs btn-secondary"
            type="button"
            @click="emit('open-publication')"
          >
            Referenz verwalten
          </button>
        </div>
        <button
          v-else-if="workspace.canEditPackage(element.packageId)"
          class="btn btn-xs btn-secondary"
          type="button"
          @click="emit('open-publication')"
        >
          Veröffentlichung verwalten
        </button>
        <CatalogReferenceUsage
          v-if="element.catalogReference"
          :key="element.id"
          :project-id="element.projectId"
          :reference-id="element.id"
        />
        <PublicPortfolioProfile
          v-if="
            element.catalogReference &&
            (element.elementType === 'ArchiMate_ApplicationComponent' || selectedElementIsDataObject)
          "
          :profile="element.catalogReference"
          :purpose="element.description"
          :kind="selectedElementIsDataObject ? 'data' : undefined"
        />
      </InspectorSection>

      <!-- 7. Tags -->
      <InspectorSection
        :id-prefix="sectionIdPrefix"
        v-if="elementSectionSet.has('tags')"
        id="tags"
        :title="SECTION_LABELS.tags"
        :open="isOpen('tags')"
        :static="flat"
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
        :id-prefix="sectionIdPrefix"
        v-if="elementSectionSet.has('layout') && node"
        id="layout"
        :title="SECTION_LABELS.layout"
        :open="isOpen('layout')"
        :static="flat"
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
              x={{ Math.round(node.x) }}, y={{ Math.round(node.y) }}
            </strong>
          </div>

            <div
              v-if="node && selectedNodeIsResizable"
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
                {{ Math.round(node.width) }} × {{ Math.round(node.height) }}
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

      <div v-if="canEditSelectedElement && !flat" class="inspector-save-bar" :class="{ 'is-dirty': isDirty }">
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
        <UnsavedHint v-if="isDirty" />
      </div>

      <!-- Danger zone -->
      <div
        v-if="workspace.canManageElement(element?.id) && (!flat || elementSectionSet.has('identity'))"
        class="section danger-zone"
      >
        <button
          class="btn btn-danger-outline btn-sm full-width"
          type="button"
          @click="deleteSelectedElement"
        >
          <Trash2 :size="14" /> Element vollständig aus Modell löschen
        </button>
      </div>
    </template>
  </div>
</template>

<style scoped src="./inspectorShared.css"></style>
