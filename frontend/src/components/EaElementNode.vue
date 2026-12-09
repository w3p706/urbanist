<script setup lang="ts">
import { isJunctionType } from '@/data/archimate32'
import { computed, inject, onBeforeUnmount, ref, watch } from 'vue'
import { Handle, Position, useVueFlow } from '@vue-flow/core'
import { Link2, FolderTree, FileText, MessageSquare, Settings } from 'lucide-vue-next'
import ArchiMateIcon from '@/components/ArchiMateIcon.vue'
import BpmnNodeShape from '@/components/BpmnNodeShape.vue'
import { useWorkspaceStore } from '@/stores/workspace'
import { useToastStore } from '@/stores/toast'
import { FREE_SHAPE_SIZE_STEP, nodeSizeStepFor, snapNodeSize } from '@/utils/nodeSizing'
import { shouldShowNodeGear } from '@/utils/radialMenu'
import { NODE_ACTION_MENU_KEY } from '@/components/canvas/nodeActionMenu'
import {
  ELEMENT_TYPE_META,
  formatUmlStereotype,
  getElementPalette,
  isArchiMateElement,
  isBpmnElement,
  type UmlShapeVariant,
} from '@/types/models'

const props = defineProps<{
  id: string
  selected?: boolean
  data: {
    elementId: string
    nodeId: string
    isDropTarget?: boolean
    sequenceMinHeight?: number
  }
  autoActivationBars?: Array<{ topOffset: number; height: number }>
}>()

const workspace = useWorkspaceStore()
const toast = useToastStore()
const { viewport, updateNodeInternals } = useVueFlow()

const wrapRef = ref<HTMLElement | null>(null)
const draftWidth = ref<number | null>(null)
const draftHeight = ref<number | null>(null)
let resizeCleanup: (() => void) | null = null

// Reactive read directly from store -> instant live rename/tag/alias/compartment updates without moving the node
const element = computed(() => workspace.elementById.get(props.data.elementId))
const viewNode = computed(() => workspace.activeViewNodeById.get(props.data.nodeId))
const meta = computed(() => (element.value ? ELEMENT_TYPE_META[element.value.elementType] : null))
const isArchi = computed(() => (element.value ? isArchiMateElement(element.value.elementType) : true))
const isBpmn = computed(() => (element.value ? isBpmnElement(element.value.elementType) : false))
const umlShape = computed<UmlShapeVariant | null>(() =>
  !isArchi.value && !isBpmn.value ? (meta.value?.umlShape ?? 'classifier') : null,
)
const palette = computed(() =>
  element.value
    ? getElementPalette(element.value.elementType)
    : getElementPalette('ArchiMate_ApplicationComponent'),
)

const isIncompleteJunction = computed(() => workspace.incompleteJunctionIds.has(props.data.elementId))
const isJunction = computed(() => isJunctionType(element.value?.elementType))
const isCompactSymbol = computed(() =>
  isJunction.value || Boolean(
    umlShape.value &&
      ['initial', 'final', 'flow-final', 'diamond', 'fork-join', 'history', 'actor', 'execution', 'port'].includes(
        umlShape.value,
      ),
  ),
)

const shapeClass = computed(() => {
  if (isArchi.value) return `shape-${meta.value?.shape ?? 'structure'}`
  return `uml-shape-${umlShape.value ?? 'classifier'}`
})

const isMotivation = computed(() => isArchi.value && meta.value?.shape === 'motivation')
const isGrouping = computed(() => element.value?.elementType === 'ArchiMate_Grouping')
const isUmlPackage = computed(() => umlShape.value === 'package')
const isUmlFrame = computed(() => umlShape.value === 'frame')
const isUmlCollaboration = computed(() => element.value?.elementType === 'UML_Collaboration')
const isUmlModel = computed(() => element.value?.elementType === 'UML_Model')
const isContainerShape = computed(() => isGrouping.value || isUmlPackage.value || isUmlFrame.value)
const isExpandableContainer = computed(() => {
  const t = element.value?.elementType
  return (
    t === 'ArchiMate_Location' ||
    t === 'ArchiMate_Node' ||
    t === 'ArchiMate_Plateau' ||
    t === 'UML_Node' ||
    t === 'UML_Device' ||
    t === 'UML_ExecutionEnvironment' ||
    t === 'UML_Component' ||
    t === 'UML_State'
  )
})
const isLifeline = computed(() => umlShape.value === 'lifeline')
const isExecution = computed(() => umlShape.value === 'execution')
const isResizableNode = computed(
  () => !isBpmn.value && !isCompactSymbol.value && Boolean(element.value),
)

const EXECUTION_BAR_WIDTH = 22

function getMinDimensions(): { minW: number; minH: number } {
  if (isExecution.value) return { minW: EXECUTION_BAR_WIDTH, minH: 40 }
  if (isLifeline.value) return { minW: 150, minH: 150 }
  if (isContainerShape.value) return { minW: 180, minH: 90 }
  if (umlShape.value === 'oval') return { minW: 150, minH: 72 }
  return { minW: 160, minH: 70 }
}

const effectiveExecutionHeight = computed(() => {
  if (draftHeight.value !== null) return Math.max(40, draftHeight.value)
  const h = viewNode.value?.height
  return typeof h === 'number' && h >= 40 ? Math.round(h) : 100
})

const effectiveWidth = computed<number | null>(() => {
  if (!isResizableNode.value) return null
  if (draftWidth.value !== null) return draftWidth.value
  const w = viewNode.value?.width
  if (typeof w === 'number' && w > 0) {
    const { minW } = getMinDimensions()
    return Math.max(minW, Math.round(w))
  }
  return null
})

const effectiveHeight = computed<number | null>(() => {
  if (!isResizableNode.value) return null
  if (draftHeight.value !== null) return draftHeight.value
  const h = viewNode.value?.height
  if (typeof h === 'number' && h > 0) {
    return Math.round(h)
  }
  return null
})

const isExpandedContainer = computed(() => {
  if (isContainerShape.value) return true
  if (isExpandableContainer.value) {
    return Boolean((effectiveWidth.value ?? 0) > 290 || (effectiveHeight.value ?? 0) > 140)
  }
  return false
})

const lifelineStemHeight = computed(() => {
  const vnHeight = effectiveHeight.value ?? viewNode.value?.height ?? 0
  const seqHeight = draftHeight.value !== null ? 0 : (props.data.sequenceMinHeight ?? 0)
  const barsBottom =
    draftHeight.value !== null || !props.autoActivationBars?.length
      ? 0
      : Math.max(...props.autoActivationBars.map((b) => b.topOffset + b.height)) + 26
  const targetTotal = Math.max(170, vnHeight, seqHeight, barsBottom)
  return Math.max(112, Math.round(targetTotal - 54))
})

function cleanupResize() {
  if (resizeCleanup) {
    resizeCleanup()
    resizeCleanup = null
  }
}

onBeforeUnmount(() => {
  cleanupResize()
})

function startResize(event: PointerEvent, direction: 'e' | 's' | 'se') {
  if (event.button !== 0 || !viewNode.value || !workspace.canEdit) return
  event.stopPropagation()
  event.preventDefault()

  cleanupResize()

  const vn = viewNode.value
  const zoom = viewport.value.zoom || 1
  const rect = wrapRef.value?.getBoundingClientRect()
  const renderedW = rect && rect.width > 0 ? Math.round(rect.width / zoom) : 0
  const renderedH = rect && rect.height > 0 ? Math.round(rect.height / zoom) : 0

  const startW = isExecution.value
    ? EXECUTION_BAR_WIDTH
    : renderedW || vn.width || meta.value?.defaultWidth || 220
  const startH = isExecution.value
    ? effectiveExecutionHeight.value
    : renderedH || vn.height || meta.value?.defaultHeight || 96
  const startClientX = event.clientX
  const startClientY = event.clientY
  const { minW, minH } = getMinDimensions()
  const step = nodeSizeStepFor(element.value?.elementType)
  const freeStep = step === FREE_SHAPE_SIZE_STEP

  workspace.startDraggingNode(vn.id)
  // Free block shapes also normalise the axis that is not being dragged, so legacy
  // odd sizes snap onto the 20px size grid as soon as the node is resized at all.
  draftWidth.value = freeStep ? snapNodeSize(startW, minW, step) : startW
  draftHeight.value = freeStep ? snapNodeSize(startH, minH, step) : startH

  const onMove = (e: PointerEvent) => {
    const dx = (e.clientX - startClientX) / zoom
    const dy = (e.clientY - startClientY) / zoom
    if (!isExecution.value && (direction === 'e' || direction === 'se')) {
      draftWidth.value = snapNodeSize(startW + dx, minW, step)
    }
    if (direction === 's' || direction === 'se') {
      draftHeight.value = snapNodeSize(startH + dy, minH, step)
    }
  }

  const onUp = async () => {
    cleanupResize()
    const finalW = isExecution.value ? EXECUTION_BAR_WIDTH : (draftWidth.value ?? startW)
    const finalH = draftHeight.value ?? startH
    draftWidth.value = null
    draftHeight.value = null

    if (finalW !== vn.width || finalH !== vn.height) {
      try {
        await workspace.commitNodePosition(vn.viewId, vn.id, vn.x, vn.y, finalW, finalH)
        updateNodeInternals([props.id])
      } catch (err) {
        toast.error(err instanceof Error ? err.message : 'Grösse konnte nicht gespeichert werden.')
      }
    } else {
      workspace.stopDraggingNode(vn.id)
    }
  }

  window.addEventListener('pointermove', onMove)
  window.addEventListener('pointerup', onUp, { once: true })
  window.addEventListener('pointercancel', onUp, { once: true })
  resizeCleanup = () => {
    window.removeEventListener('pointermove', onMove)
    window.removeEventListener('pointerup', onUp)
    window.removeEventListener('pointercancel', onUp)
  }
}

const displayStereotype = computed(() => {
  if (isArchi.value) return meta.value?.stereotype ?? 'Element'
  const custom = formatUmlStereotype(element.value?.stereotype)
  if (custom) return custom
  return meta.value?.stereotype ?? ''
})

const frameKeyword = computed(() => {
  if (!isUmlFrame.value) return ''
  const custom = element.value?.stereotype?.trim()
  if (custom) return custom.replace(/^«|»$/g, '')
  return meta.value?.frameKeyword ?? 'frame'
})

const attributes = computed(() => (element.value?.attributes ?? []).filter((l) => l.trim().length > 0))
const operations = computed(() => (element.value?.operations ?? []).filter((l) => l.trim().length > 0))
const visibleAttributes = computed(() => attributes.value.slice(0, 8))
const hiddenAttributesCount = computed(() => Math.max(0, attributes.value.length - 8))
const visibleOperations = computed(() => operations.value.slice(0, 8))
const hiddenOperationsCount = computed(() => Math.max(0, operations.value.length - 8))

const originPath = computed(() =>
  element.value ? workspace.getPackagePathLabel(element.value.packageId) : '',
)
const hasCrossLinks = computed(() => workspace.hasCrossNotationLinks(props.data.elementId))
const hasNotes = computed(() => Boolean(element.value?.notes && element.value.notes.trim().length > 0))
const openCommentCount = computed(() =>
  workspace.getOpenCommentCount('Element', props.data.elementId),
)
const aiDraftStatus = computed(() => workspace.getAiDraftNodeStatus(props.data.nodeId))
const impactOverlayState = computed(
  () => workspace.impactOverlayByElementId.get(props.data.elementId) ?? null,
)
const isImpactDimmed = computed(
  () => workspace.hasActiveImpactOverlay && !impactOverlayState.value,
)

// Radial action menu: gear on hover (only when the node is big enough on screen), see DiagramCanvas.
const nodeMenu = inject(NODE_ACTION_MENU_KEY, null)
const hovered = ref(false)
const gearEligible = ref(false)
const gearRef = ref<HTMLButtonElement | null>(null)

function measureGearEligibility() {
  const rect = wrapRef.value?.getBoundingClientRect()
  gearEligible.value = rect ? shouldShowNodeGear(rect) : false
}

function onNodePointerEnter() {
  hovered.value = true
  measureGearEligibility()
}

function onNodePointerLeave() {
  hovered.value = false
}

watch(
  () => viewport.value.zoom,
  () => {
    if (hovered.value) measureGearEligibility()
  },
)

/** Keeps the gear at a constant on-screen size regardless of the canvas zoom. */
const gearScale = computed(() => 1 / Math.max(0.1, viewport.value.zoom || 1))

const isMenuOpenForNode = computed(() => nodeMenu?.openNodeId.value === props.data.nodeId)
const showGear = computed(
  () =>
    Boolean(nodeMenu && element.value) &&
    !aiDraftStatus.value &&
    workspace.draggingNodeId === null &&
    draftWidth.value === null &&
    draftHeight.value === null &&
    (isMenuOpenForNode.value || (hovered.value && gearEligible.value)),
)

function openMenuFromGear() {
  if (!nodeMenu) return
  const rect = gearRef.value?.getBoundingClientRect()
  nodeMenu.open({
    elementId: props.data.elementId,
    nodeId: props.data.nodeId,
    anchor: rect
      ? { x: rect.left + rect.width / 2, y: rect.top + rect.height / 2 }
      : { x: window.innerWidth / 2, y: window.innerHeight / 2 },
    source: 'gear',
    returnFocus: gearRef.value,
  })
}

function onOpenNodeComments(event: MouseEvent) {
  event.stopPropagation()
  workspace.selectElement(props.data.elementId, props.data.nodeId)
  workspace.setInspectorTab('comments')
}
const isSelected = computed(
  () =>
    props.selected ||
    workspace.selectedNodeId === props.data.nodeId ||
    (!workspace.selectedNodeId && workspace.selectedElementId === props.data.elementId),
)
const visibleTags = computed(() => (element.value?.tags ?? []).slice(0, 2))
const hiddenTagCount = computed(() => Math.max(0, (element.value?.tags?.length ?? 0) - 2))

const nodeVars = computed(() => {
  const vars: Record<string, string> = {
    '--node-bg': palette.value.bg,
    '--node-header': palette.value.header,
    '--node-border': palette.value.border,
    '--node-text': palette.value.text,
  }
  if (isJunction.value) {
    vars.width = `${viewNode.value?.width ?? 20}px`
    vars.height = `${viewNode.value?.height ?? 20}px`
  } else if (effectiveWidth.value) {
    vars.width = `${effectiveWidth.value}px`
  }
  return vars
})

const cardBodyStyle = computed(() => {
  if (!isResizableNode.value || isLifeline.value || !effectiveHeight.value) return undefined
  const tabAllowance = isGrouping.value || isUmlPackage.value ? 22 : 0
  const targetMinH = Math.max(64, effectiveHeight.value - tabAllowance)
  return {
    minHeight: `${targetMinH}px`,
  }
})
</script>

<template>
  <div
    ref="wrapRef"
    class="ea-node-wrap"
    :class="{
      'is-selected': isSelected,
      'is-motivation': isMotivation,
      'is-bpmn': isBpmn,
      'is-resizable': isResizableNode,
      'is-resizing': draftWidth !== null || draftHeight !== null,
      'is-expanded-container': isExpandedContainer,
      'is-compact': isCompactSymbol,
      'is-junction': isJunction,
      'is-lifeline': umlShape === 'lifeline',
      'is-execution': umlShape === 'execution',
      'is-actor': umlShape === 'actor',
      'is-port': umlShape === 'port',
      'is-ai-existing': aiDraftStatus === 'existing',
      'is-ai-new': aiDraftStatus === 'new',
      'is-impact-root': impactOverlayState?.role === 'root',
      'is-impact-hit': impactOverlayState?.role === 'impacted',
      'is-impact-critical': impactOverlayState?.impactSeverity === 'Critical',
      'is-impact-dimmed': isImpactDimmed,
    }"
    :style="nodeVars"
    @pointerenter="onNodePointerEnter"
    @pointerleave="onNodePointerLeave"
  >
    <span
      v-if="impactOverlayState"
      class="impact-overlay-badge"
      :class="{
        'impact-badge-root': impactOverlayState.role === 'root',
        'impact-badge-critical': impactOverlayState.impactSeverity === 'Critical',
      }"
      :title="
        impactOverlayState.role === 'root'
          ? 'Start-Element der Auswirkung'
          : `Hop ${impactOverlayState.minHop} · Abgeleiteter Weakest Link: ${impactOverlayState.derivedRelationshipLabel}`
      "
    >
      {{
        impactOverlayState.role === 'root'
          ? impactOverlayState.derivedRelationshipLabel
          : `H${impactOverlayState.minHop} · ${impactOverlayState.derivedRelationshipLabel}`
      }}
    </span>

    <span
      v-if="aiDraftStatus"
      class="ai-draft-badge"
      :class="aiDraftStatus === 'existing' ? 'ai-badge-existing' : 'ai-badge-new'"
      :title="
        aiDraftStatus === 'existing'
          ? 'Bestehendes Modellelement wiederverwendet'
          : 'Neues Element (wird erst beim Übernehmen gespeichert)'
      "
    >
      {{ aiDraftStatus === 'existing' ? 'Bestehend' : 'Neu' }}
    </span>

    <span v-if="workspace.canComment && openCommentCount > 0 && !aiDraftStatus" class="node-corner-cluster">
      <button
        type="button"
        class="node-comment-badge comment-badge-export-hide nodrag nopan"
        :title="`${openCommentCount} offene${openCommentCount === 1 ? 'r Kommentar' : ' Kommentare'} — zum Öffnen klicken`"
        @click="onOpenNodeComments"
      >
        <MessageSquare :size="10" />
        <span>{{ openCommentCount }}</span>
      </button>
    </span>

    <button
      v-if="showGear"
      ref="gearRef"
      type="button"
      class="node-gear comment-badge-export-hide nodrag nopan"
      :class="{ 'is-open': isMenuOpenForNode }"
      :style="{ zoom: gearScale }"
      :aria-label="`Aktionen für «${element?.title ?? 'Element'}»${workspace.canComment && openCommentCount > 0 ? ' (offene Kommentare)' : ''}`"
      title="Aktionen"
      aria-haspopup="menu"
      :aria-expanded="isMenuOpenForNode"
      @pointerdown.stop
      @click.stop="openMenuFromGear"
    >
      <Settings :size="26" />
      <span
        v-if="workspace.canComment && openCommentCount > 0"
        class="node-gear-dot"
        aria-hidden="true"
        title="Offene Kommentare"
      />
    </button>

    <!-- Four handles so edges can be drawn intuitively from any side -->
    <Handle id="top" type="source" :position="Position.Top" />
    <Handle id="right" type="source" :position="Position.Right" />
    <Handle id="bottom" type="source" :position="Position.Bottom" />
    <Handle id="left" type="source" :position="Position.Left" />

    <!-- ================================================================
         0) OMG BPMN 2.0.2 NODE
         ================================================================ -->
    <template v-if="isBpmn && element">
      <BpmnNodeShape
        :element="element"
        :view-node="viewNode"
        :selected="isSelected"
        :is-drop-target="Boolean(data.isDropTarget)"
      />
    </template>

    <!-- ================================================================
         A) ARCHIMATE 3.2 NODE
         ================================================================ -->
    <template v-else-if="isJunction">
      <div class="junction-symbol" :class="{ 'ea-node-selected': isSelected, 'is-incomplete': isIncompleteJunction }"
        :title="isIncompleteJunction ? 'Der Konnektor braucht mindestens eine eingehende und eine ausgehende Beziehung.' : meta?.label">
        <svg viewBox="0 0 20 20" width="100%" height="100%" aria-hidden="true">
          <circle cx="10" cy="10" r="8" :fill="element?.elementType === 'ArchiMate_AndJunction' ? palette.text : 'white'"
            :stroke="palette.text" stroke-width="1.5" />
        </svg>
        <div v-if="element?.title" class="symbol-caption junction-caption">{{ element.title }}</div>
      </div>
    </template>
    <template v-else-if="isArchi">
      <div v-if="isGrouping" class="grouping-tab">
        <span v-if="element" class="ea-type-icon" :title="meta?.label">
          <ArchiMateIcon :type="element.elementType" :size="12" />
        </span>
        <span>{{ displayStereotype }}</span>
        <span
          v-if="hasNotes"
          class="notes-badge"
          title="Markdown-Notizen vorhanden"
        >
          <FileText :size="9" />
        </span>
        <span
          v-if="hasCrossLinks"
          class="cross-badge"
          title="Verknüpft mit Element anderer Notation (ArchiMate ↔ UML)"
        >
          <Link2 :size="9" />
          Link
        </span>
      </div>

      <div
        class="ea-node ea-node-archi"
        :class="[
          shapeClass,
          { 'ea-node-selected': isSelected, 'ea-container-frame': isExpandedContainer },
        ]"
        :style="cardBodyStyle"
      >
        <div v-if="!isGrouping" class="ea-node-header">
          <div class="ea-type-group">
            <span v-if="!isGrouping" class="ea-stereotype">{{ displayStereotype }}</span>
          </div>

          <div class="ea-header-right">
            <span
              v-if="hasNotes"
              class="notes-badge"
              title="Markdown-Notizen vorhanden"
            >
              <FileText :size="10" />
            </span>
            <span
              v-if="hasCrossLinks"
              class="cross-badge"
              title="Verknüpft mit Element anderer Notation (ArchiMate ↔ UML)"
            >
              <Link2 :size="10" />
              Link
            </span>
            <span v-if="element" class="ea-type-icon" :title="meta?.label">
              <ArchiMateIcon :type="element.elementType" :size="15" />
            </span>
          </div>
        </div>

        <div class="ea-node-body">
          <div class="ea-title-line">
            <span class="ea-title">{{ element?.title ?? 'Unbekanntes Element' }}</span>
            <span v-if="element?.alias" class="ea-alias" :title="element.alias">{{ element.alias }}</span>
          </div>

          <div v-if="originPath" class="ea-origin" :title="originPath">
            <FolderTree :size="10" />
            <span>{{ originPath }}</span>
          </div>

          <div v-if="visibleTags.length > 0" class="ea-tags">
            <span v-for="(tag, i) in visibleTags" :key="i" class="ea-tag">
              {{ tag.key }}: {{ tag.value }}
            </span>
            <span v-if="hiddenTagCount > 0" class="ea-tag ea-tag-more">
              +{{ hiddenTagCount }}
            </span>
          </div>
        </div>
      </div>
    </template>

    <!-- ================================================================
         B) UML 2.5.1 COMPACT / SPECIAL SYMBOL SHAPES
         ================================================================ -->

    <!-- 1. UML Actor (Stick figure) -->
    <template v-else-if="umlShape === 'actor'">
      <div
        class="uml-symbol-card uml-actor-card"
        :class="{ 'ea-node-selected': isSelected }"
        :title="`${meta?.label} · ${originPath}`"
      >
        <span v-if="hasCrossLinks" class="cross-badge symbol-cross" title="ArchiMate ↔ UML">
          <Link2 :size="9" />
        </span>
        <span v-if="displayStereotype && displayStereotype !== '«actor»'" class="symbol-stereo">
          {{ displayStereotype }}
        </span>
        <svg class="actor-svg" viewBox="0 0 44 62" width="44" height="62" aria-hidden="true">
          <circle cx="22" cy="11" r="8" fill="#ffffff" :stroke="palette.border" stroke-width="2.2" />
          <line x1="22" y1="19" x2="22" y2="40" :stroke="palette.border" stroke-width="2.2" stroke-linecap="round" />
          <line x1="7" y1="27" x2="37" y2="27" :stroke="palette.border" stroke-width="2.2" stroke-linecap="round" />
          <line x1="22" y1="40" x2="10" y2="57" :stroke="palette.border" stroke-width="2.2" stroke-linecap="round" />
          <line x1="22" y1="40" x2="34" y2="57" :stroke="palette.border" stroke-width="2.2" stroke-linecap="round" />
        </svg>
        <div class="symbol-title">{{ element?.title ?? 'Actor' }}</div>
        <span v-if="element?.alias" class="ea-alias">{{ element.alias }}</span>
      </div>
    </template>

    <!-- 2. Initial Node / Initial Pseudostate (Solid filled circle) -->
    <template v-else-if="umlShape === 'initial'">
      <div
        class="uml-symbol-card"
        :class="{ 'ea-node-selected': isSelected }"
        :title="`${meta?.label} · ${originPath}`"
      >
        <svg viewBox="0 0 36 36" width="32" height="32" aria-hidden="true">
          <circle cx="18" cy="18" r="13" :fill="palette.text" />
        </svg>
        <div v-if="element?.title" class="symbol-caption">{{ element.title }}</div>
      </div>
    </template>

    <!-- 3. Activity Final Node / Final State (Bullseye) -->
    <template v-else-if="umlShape === 'final'">
      <div
        class="uml-symbol-card"
        :class="{ 'ea-node-selected': isSelected }"
        :title="`${meta?.label} · ${originPath}`"
      >
        <svg viewBox="0 0 40 40" width="34" height="34" aria-hidden="true">
          <circle cx="20" cy="20" r="16" fill="#ffffff" :stroke="palette.text" stroke-width="2.4" />
          <circle cx="20" cy="20" r="9.5" :fill="palette.text" />
        </svg>
        <div v-if="element?.title" class="symbol-caption">{{ element.title }}</div>
      </div>
    </template>

    <!-- 4. Flow Final Node (Circle with X) -->
    <template v-else-if="umlShape === 'flow-final'">
      <div
        class="uml-symbol-card"
        :class="{ 'ea-node-selected': isSelected }"
        :title="`${meta?.label} · ${originPath}`"
      >
        <svg viewBox="0 0 40 40" width="34" height="34" aria-hidden="true">
          <circle cx="20" cy="20" r="15.5" fill="#ffffff" :stroke="palette.text" stroke-width="2.2" />
          <line x1="9.5" y1="9.5" x2="30.5" y2="30.5" :stroke="palette.text" stroke-width="2.2" />
          <line x1="30.5" y1="9.5" x2="9.5" y2="30.5" :stroke="palette.text" stroke-width="2.2" />
        </svg>
        <div v-if="element?.title" class="symbol-caption">{{ element.title }}</div>
      </div>
    </template>

    <!-- 5. Decision / Merge / Choice Diamond -->
    <template v-else-if="umlShape === 'diamond'">
      <div
        class="uml-symbol-card"
        :class="{ 'ea-node-selected': isSelected }"
        :title="`${meta?.label} · ${originPath}`"
      >
        <svg viewBox="0 0 54 54" width="46" height="46" aria-hidden="true">
          <polygon
            points="27,3 51,27 27,51 3,27"
            :fill="palette.bg"
            :stroke="palette.border"
            stroke-width="2.4"
            stroke-linejoin="round"
          />
        </svg>
        <div v-if="element?.title" class="symbol-caption">{{ element.title }}</div>
      </div>
    </template>

    <!-- 6. Fork / Join Synchronization Bar -->
    <template v-else-if="umlShape === 'fork-join'">
      <div
        class="uml-symbol-card uml-fork-card"
        :class="{ 'ea-node-selected': isSelected }"
        :title="`${meta?.label} · ${originPath}`"
      >
        <div class="uml-fork-bar" />
        <div v-if="element?.title" class="symbol-caption">{{ element.title }}</div>
      </div>
    </template>

    <!-- 7. History Pseudostate (Circle with H) -->
    <template v-else-if="umlShape === 'history'">
      <div
        class="uml-symbol-card"
        :class="{ 'ea-node-selected': isSelected }"
        :title="`${meta?.label} · ${originPath}`"
      >
        <svg viewBox="0 0 40 40" width="34" height="34" aria-hidden="true">
          <circle cx="20" cy="20" r="15.5" :fill="palette.bg" :stroke="palette.border" stroke-width="2.2" />
          <text
            x="20"
            y="25.5"
            text-anchor="middle"
            font-size="16"
            font-weight="800"
            :fill="palette.text"
          >
            {{ element?.stereotype?.includes('*') ? 'H*' : 'H' }}
          </text>
        </svg>
        <div v-if="element?.title" class="symbol-caption">{{ element.title }}</div>
      </div>
    </template>

    <!-- 8. Lifeline (Head Box + Dashed Vertical Stem + Auto Activation Bars) -->
    <template v-else-if="umlShape === 'lifeline'">
      <div
        class="uml-lifeline-wrap"
        :class="{ 'ea-node-selected': isSelected, 'is-drop-target': Boolean(data.isDropTarget) }"
        :title="`${meta?.label} · ${originPath}`"
      >
        <div class="uml-lifeline-head">
          <div v-if="displayStereotype" class="uml-lifeline-stereo">{{ displayStereotype }}</div>
          <div class="uml-lifeline-title">{{ element?.title ?? ':Lifeline' }}</div>
          <span v-if="element?.alias" class="ea-alias" :title="element.alias">{{ element.alias }}</span>
        </div>
        <div class="uml-lifeline-stem" :style="{ height: `${lifelineStemHeight}px` }" />
        <div
          v-for="(bar, bIdx) in autoActivationBars ?? []"
          :key="`auto-act-${bIdx}`"
          class="uml-auto-activation-bar"
          :style="{
            top: `${bar.topOffset}px`,
            height: `${bar.height}px`,
          }"
        />
      </div>
    </template>

    <!-- 9. Execution Specification (Activation Bar — exact 22px flush bar with vertical resizing) -->
    <template v-else-if="umlShape === 'execution'">
      <div
        class="uml-execution-wrap"
        :class="{ 'ea-node-selected': isSelected }"
        :title="`${element?.title || meta?.label}${originPath ? ' · ' + originPath : ''}`"
      >
        <div
          class="uml-execution-bar"
          :style="{ height: `${effectiveExecutionHeight}px` }"
        />
        <span
          v-if="element?.title"
          class="uml-execution-caption"
          :title="element.title"
        >
          {{ element.title }}
        </span>
      </div>
    </template>

    <!-- 10. Port (Compact Box) -->
    <template v-else-if="umlShape === 'port'">
      <div
        class="uml-port-box"
        :class="{ 'ea-node-selected': isSelected }"
        :title="`${meta?.label} · ${originPath}`"
      >
        <span v-if="displayStereotype" class="port-stereo">{{ displayStereotype }}</span>
        <div class="port-title-row">
          <ArchiMateIcon v-if="element" :type="element.elementType" :size="13" />
          <span class="port-title">{{ element?.title ?? 'Port' }}</span>
        </div>
      </div>
    </template>

    <!-- ================================================================
         C) UML 2.5.1 STRUCTURED / CONTAINER / SPECIAL BOX SHAPES
            (classifier, abstract, object, oval, package, cube, artifact,
             action, state, frame, note)
         ================================================================ -->
    <template v-else>
      <!-- Optional folder tab for UML Package / Model / Profile -->
      <div v-if="isUmlPackage" class="uml-package-tab">
        <span v-if="displayStereotype">{{ displayStereotype }}</span>
        <span v-else>{{ meta?.shortLabel }}</span>
        <svg v-if="isUmlModel" viewBox="0 0 12 10" width="10" height="9" aria-hidden="true">
          <polygon points="6,1 11,9 1,9" fill="none" stroke="currentColor" stroke-width="1.3" />
        </svg>
      </div>

      <div
        class="ea-node ea-node-uml"
        :class="[
          shapeClass,
          {
            'ea-node-selected': isSelected,
            'uml-collaboration': isUmlCollaboration,
            'ea-container-frame': isExpandedContainer,
          },
        ]"
        :style="cardBodyStyle"
      >
        <!-- Folded dog-ear corner for Artifact & Note -->
        <span v-if="umlShape === 'note' || umlShape === 'artifact'" class="uml-dogear" />

        <!-- 3D Cube Top/Right Bevel for Deployment Node / Device / ExecutionEnvironment -->
        <template v-if="umlShape === 'cube'">
          <span class="uml-cube-top" />
          <span class="uml-cube-side" />
        </template>

        <!-- UML Frame Pentagon Header (Interaction, CombinedFragment, InteractionUse, Activity, StateMachine, SystemBoundary, ActivityPartition) -->
        <div v-if="isUmlFrame" class="uml-frame-top">
          <div class="uml-frame-pentagon">
            <span class="uml-frame-kw">{{ frameKeyword }}</span>
            <span class="uml-frame-name">{{ element?.title ?? 'Frame' }}</span>
          </div>
          <div class="ea-header-right" style="padding: 4px 8px">
            <span v-if="hasCrossLinks" class="cross-badge" title="ArchiMate ↔ UML">
              <Link2 :size="10" /> Link
            </span>
            <span v-if="element" class="ea-type-icon" :title="meta?.label">
              <ArchiMateIcon :type="element.elementType" :size="14" />
            </span>
          </div>
        </div>

        <!-- Standard Header (skipped on oval, action, state, package, frame, note where header is integrated in body) -->
        <div
          v-else-if="
            umlShape !== 'oval' &&
            umlShape !== 'action' &&
            umlShape !== 'state' &&
            umlShape !== 'note' &&
            umlShape !== 'package'
          "
          class="ea-node-header"
        >
          <div class="ea-type-group">
            <span class="ea-stereotype">{{ displayStereotype || meta?.shortLabel }}</span>
          </div>

          <div class="ea-header-right">
            <span
              v-if="hasNotes"
              class="notes-badge"
              title="Markdown-Notizen vorhanden"
            >
              <FileText :size="10" />
            </span>
            <span
              v-if="hasCrossLinks"
              class="cross-badge"
              title="Verknüpft mit Element anderer Notation (ArchiMate ↔ UML)"
            >
              <Link2 :size="10" />
              Link
            </span>
            <span v-if="element" class="ea-type-icon" :title="meta?.label">
              <ArchiMateIcon :type="element.elementType" :size="15" />
            </span>
          </div>
        </div>

        <!-- Body -->
        <div
          class="ea-node-body"
          :class="{
            'uml-body-centered': umlShape === 'oval' || umlShape === 'action' || umlShape === 'state',
          }"
        >
          <!-- Inline Stereotype for shapes without header bar -->
          <div
            v-if="
              (umlShape === 'oval' ||
                umlShape === 'action' ||
                umlShape === 'state' ||
                umlShape === 'note') &&
              (displayStereotype || hasCrossLinks)
            "
            class="uml-inline-top"
          >
            <span v-if="displayStereotype" class="uml-inline-stereo">{{ displayStereotype }}</span>
            <span v-if="hasCrossLinks" class="cross-badge" title="ArchiMate ↔ UML">
              <Link2 :size="9" /> Link
            </span>
          </div>

          <!-- Title line (Frame already shows title in pentagon) -->
          <div v-if="!isUmlFrame" class="ea-title-line" :class="{ centered: umlShape === 'oval' || umlShape === 'action' || umlShape === 'state' }">
            <span
              class="ea-title"
              :class="{
                'uml-title-italic': umlShape === 'abstract',
                'uml-title-underline': umlShape === 'object',
              }"
            >
              {{ element?.title ?? 'Unbekanntes Element' }}
            </span>
            <span v-if="element?.alias" class="ea-alias" :title="element.alias">{{ element.alias }}</span>
          </div>

          <!-- Note description snippet -->
          <div v-if="umlShape === 'note' && element?.description" class="uml-note-desc">
            {{ element.description }}
          </div>

          <!-- Frame alias/origin -->
          <div v-if="isUmlFrame && element?.alias" class="ea-title-line">
            <span class="ea-alias" :title="element.alias">{{ element.alias }}</span>
          </div>

          <!-- Attributes / Literals / Slots / Extension Points / Operands Compartment -->
          <div
            v-if="visibleAttributes.length > 0"
            class="uml-compartment"
            :class="{ 'uml-operands': isUmlFrame }"
          >
            <div v-for="(line, idx) in visibleAttributes" :key="`a-${idx}`" class="uml-comp-line">
              {{ line }}
            </div>
            <div v-if="hiddenAttributesCount > 0" class="uml-comp-more">
              +{{ hiddenAttributesCount }} weitere
            </div>
          </div>

          <!-- Operations / Internal Behaviors Compartment -->
          <div v-if="visibleOperations.length > 0" class="uml-compartment">
            <div v-for="(line, idx) in visibleOperations" :key="`o-${idx}`" class="uml-comp-line">
              {{ line }}
            </div>
            <div v-if="hiddenOperationsCount > 0" class="uml-comp-more">
              +{{ hiddenOperationsCount }} weitere
            </div>
          </div>

          <!-- Origin path (compact, hidden on oval to keep ellipse clean) -->
          <div v-if="originPath && umlShape !== 'oval'" class="ea-origin" :title="originPath">
            <FolderTree :size="10" />
            <span>{{ originPath }}</span>
          </div>

          <!-- Tags -->
          <div v-if="visibleTags.length > 0" class="ea-tags">
            <span v-for="(tag, i) in visibleTags" :key="i" class="ea-tag">
              {{ tag.key }}: {{ tag.value }}
            </span>
            <span v-if="hiddenTagCount > 0" class="ea-tag ea-tag-more">
              +{{ hiddenTagCount }}
            </span>
          </div>
        </div>
      </div>
    </template>
    <!-- Interactive Vertical Resize Handle for UML Execution Specification (Activation Bar) -->
    <template v-if="isExecution && isSelected && workspace.canEdit">
      <div
        class="ea-resize-handle handle-s handle-exec-s nodrag nopan"
        title="Vertikal ziehen, um die Dauer (Höhe) des Aktivierungsbalkens anzupassen"
        @pointerdown="startResize($event, 's')"
      />
      <div
        v-if="draftHeight !== null"
        class="ea-resize-readout nodrag nopan"
      >
        H: {{ draftHeight }}px
      </div>
    </template>

    <!-- Interactive Resize Handles (ArchiMate & UML, matches BPMN resize UX) -->
    <template v-if="isResizableNode && isSelected && workspace.canEdit">
      <div
        class="ea-resize-handle handle-se nodrag nopan"
        title="Ziehen zum Ändern von Breite & Höhe"
        @pointerdown="startResize($event, 'se')"
      />
      <div
        class="ea-resize-handle handle-e nodrag nopan"
        title="Ziehen zum Ändern der Breite"
        @pointerdown="startResize($event, 'e')"
      />
      <div
        class="ea-resize-handle handle-s nodrag nopan"
        :title="isLifeline ? 'Ziehen zum Verlängern/Verkürzen der Lebenslinie' : 'Ziehen zum Ändern der Höhe'"
        @pointerdown="startResize($event, 's')"
      />
      <div
        v-if="draftWidth !== null && draftHeight !== null"
        class="ea-resize-readout nodrag nopan"
      >
        {{ draftWidth }} × {{ draftHeight }}
      </div>
    </template>
  </div>
</template>

<style scoped>
.ea-node-wrap {
  position: relative;
  min-width: 215px;
  max-width: 280px;
  font-family: var(--font-sans);
}

.ea-node-wrap.is-bpmn {
  min-width: auto;
  max-width: none;
}

.ea-node-wrap.is-resizable {
  min-width: 150px;
  max-width: none;
}

.ea-node-wrap.is-expanded-container {
  min-width: 180px;
  max-width: none;
}

/* Interactive Resize Handles (ArchiMate & UML) */
.ea-resize-handle {
  position: absolute;
  z-index: 25;
  background: #ffffff;
  border: 1.8px solid var(--accent);
  border-radius: 2px;
  transition: background 0.1s ease;
}

.ea-resize-handle:hover {
  background: var(--accent-soft);
}

.ea-resize-handle.handle-se {
  right: -5px;
  bottom: -5px;
  width: 10px;
  height: 10px;
  cursor: nwse-resize;
}

.ea-resize-handle.handle-e {
  right: -4px;
  top: 50%;
  transform: translateY(-50%);
  width: 8px;
  height: 22px;
  cursor: ew-resize;
}

.ea-resize-handle.handle-s {
  bottom: -4px;
  left: 50%;
  transform: translateX(-50%);
  width: 22px;
  height: 8px;
  cursor: ns-resize;
}

.ea-resize-readout {
  position: absolute;
  right: 0;
  bottom: -26px;
  z-index: 30;
  padding: 2px 6px;
  border-radius: 4px;
  background: rgba(15, 23, 42, 0.88);
  color: #ffffff;
  font-family: var(--font-mono);
  font-size: 10px;
  font-weight: 600;
  white-space: nowrap;
  pointer-events: none;
}

.ea-node-wrap.is-compact {
  min-width: 84px;
  max-width: 170px;
}

.ea-node-wrap.is-junction {
  min-width: 0;
  max-width: none;
}

.ea-node-wrap.is-actor {
  min-width: 112px;
  max-width: 165px;
}

.ea-node-wrap.is-lifeline {
  min-width: 150px;
  max-width: none;
}

/* Anchor Lifeline left/right handles neatly on the head box and fade out handles until hovered/selected */
.ea-node-wrap.is-lifeline :deep(.vue-flow__handle) {
  opacity: 0;
  transition: opacity 0.14s ease, background 0.12s ease, border-color 0.12s ease, box-shadow 0.12s ease;
}

.ea-node-wrap.is-lifeline :deep(.vue-flow__handle-left),
.ea-node-wrap.is-lifeline :deep(.vue-flow__handle-right) {
  top: 22px;
}

.ea-node-wrap.is-lifeline:hover :deep(.vue-flow__handle),
.ea-node-wrap.is-lifeline.is-selected :deep(.vue-flow__handle),
.ea-node-wrap.is-lifeline :deep(.vue-flow__handle:hover) {
  opacity: 1;
}

.ea-node-wrap.is-execution {
  width: 22px;
  min-width: 22px;
  max-width: 22px;
}

.ea-node-wrap.is-port {
  min-width: 115px;
  max-width: 175px;
}

.ea-node {
  position: relative;
  width: 100%;
  background: linear-gradient(180deg, #ffffff 0%, var(--node-bg) 100%);
  border: 1.5px solid var(--node-border);
  box-shadow: 0 2px 8px rgba(15, 23, 42, 0.08);
  overflow: hidden;
  transition: box-shadow 0.14s ease, border-color 0.14s ease;
}

.ea-node.ea-container-frame {
  background: color-mix(in srgb, var(--node-bg) 50%, transparent);
  box-shadow: 0 1px 4px rgba(15, 23, 42, 0.06);
}

.ea-node.uml-shape-frame.ea-container-frame {
  background: color-mix(in srgb, var(--node-bg) 50%, transparent);
}

/* ArchiMate 3.2 Aspect Shape Conventions */
.shape-structure {
  border-radius: 3px;
}

.shape-behavior,
.shape-event {
  border-radius: 13px;
}

.shape-service {
  border-radius: 20px;
}

.shape-passive {
  border-radius: 3px;
  border-top-width: 3px;
}

.shape-grouping {
  border-radius: 0 4px 4px 4px;
  border-style: dashed;
  border-width: 1.75px;
}

/* ArchiMate Motivation: chamfered / diagonal corners */
.shape-motivation {
  border-radius: 2px;
  clip-path: polygon(
    10px 0%,
    calc(100% - 10px) 0%,
    100% 10px,
    100% calc(100% - 10px),
    calc(100% - 10px) 100%,
    10px 100%,
    0% calc(100% - 10px),
    0% 10px
  );
}

.is-motivation {
  filter: drop-shadow(0 0 0.7px var(--node-border)) drop-shadow(0 2px 6px rgba(15, 23, 42, 0.08));
}

.is-motivation.is-selected {
  filter: drop-shadow(0 0 2px var(--node-border)) drop-shadow(0 0 4px rgba(124, 58, 237, 0.35));
}

/* ============================================================
   UML 2.5.1 Shape Variants
   ============================================================ */
.uml-shape-classifier,
.uml-shape-abstract,
.uml-shape-object {
  border-radius: 3px;
}

.uml-shape-oval {
  border-radius: 999px;
  padding: 6px 14px;
  min-height: 76px;
  display: flex;
  align-items: center;
  justify-content: center;
}

.uml-shape-oval.uml-collaboration {
  border-style: dashed;
  border-width: 1.8px;
}

.uml-shape-package {
  border-radius: 0 4px 4px 4px;
}

.uml-package-tab {
  display: inline-flex;
  align-items: center;
  gap: 5px;
  padding: 2px 10px;
  font-size: 10px;
  font-weight: 700;
  color: var(--node-text);
  background: var(--node-header);
  border: 1.5px solid var(--node-border);
  border-bottom: none;
  border-radius: 4px 4px 0 0;
  margin-bottom: -1.5px;
  position: relative;
  z-index: 1;
}

.uml-shape-action {
  border-radius: 22px;
  border-width: 1.7px;
  min-height: 62px;
}

.uml-shape-state {
  border-radius: 14px;
  border-width: 1.7px;
  min-height: 66px;
}

.uml-shape-frame {
  border-radius: 4px;
  min-height: 92px;
  background: color-mix(in srgb, var(--node-bg) 82%, #ffffff);
}

.uml-frame-top {
  display: flex;
  align-items: flex-start;
  justify-content: space-between;
  gap: 6px;
}

.uml-frame-pentagon {
  display: inline-flex;
  align-items: center;
  gap: 5px;
  padding: 3px 14px 4px 9px;
  background: var(--node-header);
  color: var(--node-text);
  border-right: 1.5px solid var(--node-border);
  border-bottom: 1.5px solid var(--node-border);
  clip-path: polygon(0 0, 100% 0, 100% calc(100% - 7px), calc(100% - 8px) 100%, 0 100%);
  max-width: 82%;
}

.uml-frame-kw {
  font-family: var(--font-mono);
  font-size: 10.5px;
  font-weight: 800;
  flex-shrink: 0;
}

.uml-frame-name {
  font-size: 11.5px;
  font-weight: 700;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

/* 3D Cube (Deployment Node / Device / ExecutionEnvironment) */
.uml-shape-cube {
  border-radius: 2px;
  overflow: visible;
  margin-top: 8px;
  margin-right: 8px;
  width: calc(100% - 8px);
}

.uml-cube-top {
  position: absolute;
  top: -9px;
  left: 3px;
  right: -5px;
  height: 8px;
  background: var(--node-header);
  border: 1.5px solid var(--node-border);
  border-bottom: none;
  transform: skewX(-45deg);
  pointer-events: none;
}

.uml-cube-side {
  position: absolute;
  top: -5px;
  right: -9px;
  bottom: 3px;
  width: 8px;
  background: color-mix(in srgb, var(--node-header) 75%, var(--node-border));
  border: 1.5px solid var(--node-border);
  border-left: none;
  transform: skewY(-45deg);
  pointer-events: none;
}

/* Dog-ear corner (Note & Artifact) */
.uml-shape-note,
.uml-shape-artifact {
  border-radius: 2px;
  clip-path: polygon(0 0, calc(100% - 14px) 0, 100% 14px, 100% 100%, 0 100%);
}

.uml-shape-note {
  background: linear-gradient(180deg, #fefce8 0%, #fef9c3 100%);
}

.uml-dogear {
  position: absolute;
  top: 0;
  right: 0;
  width: 14px;
  height: 14px;
  background: color-mix(in srgb, var(--node-border) 22%, #ffffff);
  border-left: 1.4px solid var(--node-border);
  border-bottom: 1.4px solid var(--node-border);
  z-index: 2;
  pointer-events: none;
}

.uml-shape-artifact .ea-node-header {
  padding-right: 18px;
}

.uml-note-desc {
  font-size: 11px;
  color: var(--text-secondary);
  line-height: 1.35;
  display: -webkit-box;
  -webkit-line-clamp: 3;
  -webkit-box-orient: vertical;
  overflow: hidden;
  white-space: pre-wrap;
}

/* Compact UML Control / Actor / Lifeline / Execution / Port Shapes */
.uml-symbol-card {
  position: relative;
  display: flex;
  flex-direction: column;
  align-items: center;
  justify-content: center;
  gap: 4px;
  padding: 6px 10px;
  border-radius: 10px;
  background: rgba(255, 255, 255, 0.85);
  border: 1.5px solid transparent;
  transition: box-shadow 0.14s ease, border-color 0.14s ease, background 0.14s ease;
}

.uml-symbol-card:hover {
  border-color: color-mix(in srgb, var(--node-border) 45%, transparent);
  background: rgba(255, 255, 255, 0.96);
}

.uml-symbol-card.ea-node-selected {
  border-color: var(--node-border);
  background: #ffffff;
}

.symbol-cross {
  position: absolute;
  top: 2px;
  right: 2px;
}

.symbol-stereo {
  font-size: 9.5px;
  font-weight: 700;
  color: var(--node-text);
}

.symbol-title {
  font-size: 12px;
  font-weight: 700;
  color: var(--text-primary);
  text-align: center;
  line-height: 1.2;
  word-break: break-word;
}

.junction-symbol.is-incomplete circle {
  stroke-dasharray: 2 2;
}

.junction-caption {
  position: absolute;
  top: 100%;
  left: 50%;
  transform: translateX(-50%);
  white-space: nowrap;
}

.junction-symbol {
  position: relative;
  width: 100%;
  height: 100%;
}

.symbol-caption {
  font-size: 10.5px;
  font-weight: 600;
  color: var(--text-secondary);
  text-align: center;
  line-height: 1.2;
  max-width: 145px;
  word-break: break-word;
}

.uml-fork-card {
  padding: 10px 8px 6px;
}

.uml-fork-bar {
  width: 128px;
  height: 9px;
  border-radius: 4px;
  background: var(--node-text);
  box-shadow: 0 1px 3px rgba(15, 23, 42, 0.2);
}

.uml-lifeline-wrap {
  position: relative;
  display: flex;
  flex-direction: column;
  align-items: center;
  border-radius: 6px;
  transition: box-shadow 0.14s ease;
}

.uml-lifeline-head {
  position: relative;
  z-index: 2;
  width: 100%;
  padding: 7px 10px;
  background: linear-gradient(180deg, #ffffff 0%, var(--node-header) 100%);
  border: 1.6px solid var(--node-border);
  border-radius: 4px;
  text-align: center;
  display: flex;
  flex-direction: column;
  align-items: center;
  gap: 2px;
  box-shadow: 0 2px 6px rgba(15, 23, 42, 0.08);
}

.uml-lifeline-stereo {
  font-size: 9.5px;
  font-weight: 700;
  color: var(--node-text);
}

.uml-lifeline-title {
  font-size: 12.5px;
  font-weight: 700;
  color: var(--text-primary);
  text-decoration: underline;
  word-break: break-word;
}

.uml-lifeline-stem {
  position: relative;
  z-index: 0;
  width: 0;
  height: 112px;
  border-left: 2px dashed var(--node-border);
}

.uml-auto-activation-bar {
  position: absolute;
  left: 50%;
  transform: translateX(-50%);
  z-index: 1;
  width: 14px;
  box-sizing: border-box;
  background: #ffffff;
  border: 1.6px solid var(--node-border);
  border-radius: 2px;
  box-shadow: 0 1px 3px rgba(15, 23, 42, 0.1);
  pointer-events: none;
}

.uml-lifeline-wrap.is-drop-target .uml-lifeline-head {
  border-color: var(--accent);
  box-shadow: 0 0 0 3px var(--accent-ring);
}

.uml-lifeline-wrap.is-drop-target .uml-lifeline-stem {
  border-left-color: var(--accent);
  border-left-width: 3px;
}

.uml-execution-wrap {
  position: relative;
  width: 22px;
  display: flex;
  flex-direction: column;
  align-items: center;
  padding: 0;
  border-radius: 3px;
}

.uml-execution-bar {
  width: 22px;
  min-height: 40px;
  box-sizing: border-box;
  background: linear-gradient(180deg, #ffffff 0%, var(--node-header) 100%);
  border: 1.8px solid var(--node-border);
  border-radius: 3px;
  box-shadow: 0 1px 4px rgba(15, 23, 42, 0.14);
}

.uml-execution-wrap.ea-node-selected .uml-execution-bar {
  box-shadow: 0 0 0 2.5px color-mix(in srgb, var(--node-border) 35%, transparent),
    0 3px 10px rgba(15, 23, 42, 0.16);
}

.uml-execution-caption {
  position: absolute;
  left: calc(100% + 6px);
  top: 50%;
  transform: translateY(-50%);
  max-width: 120px;
  padding: 1px 5px;
  border-radius: 4px;
  background: rgba(255, 255, 255, 0.88);
  border: 1px solid rgba(203, 213, 225, 0.65);
  font-size: 10px;
  font-weight: 600;
  color: var(--text-secondary);
  line-height: 1.2;
  white-space: nowrap;
  overflow: hidden;
  text-overflow: ellipsis;
  pointer-events: none;
}

.ea-resize-handle.handle-exec-s {
  width: 18px;
  height: 7px;
  bottom: -4px;
}

.uml-port-box {
  display: flex;
  flex-direction: column;
  align-items: center;
  gap: 2px;
  padding: 6px 9px;
  background: var(--node-bg);
  border: 2px solid var(--node-border);
  border-radius: 3px;
  box-shadow: 0 2px 6px rgba(15, 23, 42, 0.09);
}

.port-stereo {
  font-size: 9px;
  font-weight: 700;
  color: var(--node-text);
}

.port-title-row {
  display: flex;
  align-items: center;
  gap: 4px;
  color: var(--node-text);
}

.port-title {
  font-size: 11.5px;
  font-weight: 700;
  color: var(--text-primary);
}

/* UML Compartments (Attributes / Operations / Internal Behaviors / Operands) */
.uml-compartment {
  margin: 2px -10px 0;
  padding: 5px 10px 3px;
  border-top: 1px solid color-mix(in srgb, var(--node-border) 50%, transparent);
  display: flex;
  flex-direction: column;
  gap: 2px;
}

.uml-compartment.uml-operands {
  border-top-style: dashed;
}

.uml-comp-line {
  font-family: var(--font-mono);
  font-size: 10.5px;
  line-height: 1.3;
  color: var(--text-primary);
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.uml-comp-more {
  font-size: 9.5px;
  font-weight: 600;
  color: var(--text-muted);
}

.uml-inline-top {
  display: flex;
  align-items: center;
  justify-content: center;
  gap: 5px;
}

.uml-inline-stereo {
  font-size: 10px;
  font-weight: 700;
  color: var(--node-text);
}

.uml-body-centered {
  align-items: stretch;
  text-align: center;
}

.uml-title-italic {
  font-style: italic;
}

.uml-title-underline {
  text-decoration: underline;
}

/* Shared ArchiMate & UML Header/Body Styles */
.grouping-tab {
  display: inline-flex;
  align-items: center;
  gap: 5px;
  padding: 2px 9px;
  font-size: 10px;
  font-weight: 700;
  letter-spacing: 0.02em;
  color: var(--node-text);
  background: var(--node-header);
  border: 1.5px dashed var(--node-border);
  border-bottom: none;
  border-radius: 4px 4px 0 0;
  margin-bottom: -1.5px;
  position: relative;
  z-index: 1;
}

.ea-node-header {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 6px;
  padding: 4px 9px;
  font-size: 10.5px;
  font-weight: 700;
  letter-spacing: 0.01em;
  background: var(--node-header);
  color: var(--node-text);
  border-bottom: 1px solid color-mix(in srgb, var(--node-border) 55%, transparent);
}

.shape-motivation .ea-node-header {
  padding-left: 13px;
  padding-right: 13px;
}

.shape-service .ea-node-header {
  padding-left: 14px;
  padding-right: 14px;
}

.ea-node-selected {
  box-shadow: 0 0 0 3px color-mix(in srgb, var(--node-border) 38%, transparent),
    0 6px 16px rgba(15, 23, 42, 0.14);
}

.ea-type-group {
  display: flex;
  align-items: center;
  gap: 5px;
  min-width: 0;
}

.ea-header-right {
  display: inline-flex;
  align-items: center;
  gap: 5px;
  flex-shrink: 0;
}

.notes-badge {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  width: 17px;
  height: 17px;
  border-radius: 4px;
  background: rgba(255, 255, 255, 0.72);
  color: var(--node-text);
  border: 1px solid color-mix(in srgb, var(--node-border) 45%, transparent);
}

.ea-type-icon {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  flex-shrink: 0;
  color: var(--node-text);
}

.ea-stereotype {
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.cross-badge {
  display: inline-flex;
  align-items: center;
  gap: 3px;
  padding: 1px 5px;
  border-radius: 999px;
  background: var(--purple);
  color: #ffffff;
  font-size: 9px;
  font-weight: 700;
  flex-shrink: 0;
}

.ea-node-body {
  padding: 8px 10px 9px;
  display: flex;
  flex-direction: column;
  gap: 5px;
}

.shape-motivation .ea-node-body {
  padding-left: 13px;
  padding-right: 13px;
}

.ea-title-line {
  display: flex;
  flex-wrap: wrap;
  align-items: baseline;
  justify-content: space-between;
  column-gap: 6px;
  row-gap: 4px;
}

.ea-title-line.centered {
  justify-content: center;
}

.ea-title {
  flex: 1 1 150px;
  min-width: 0;
  font-size: 13px;
  font-weight: 700;
  color: var(--text-primary);
  line-height: 1.25;
  overflow-wrap: anywhere;
  word-break: normal;
}

.ea-title-line.centered .ea-title {
  flex: 0 1 auto;
}

.ea-alias {
  font-family: var(--font-mono);
  font-size: 10px;
  font-weight: 600;
  padding: 1px 5px;
  border-radius: 4px;
  background: rgba(15, 23, 42, 0.08);
  color: var(--text-secondary);
  flex: 0 1 auto;
  max-width: 100%;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.ea-origin {
  display: flex;
  align-items: center;
  gap: 4px;
  font-size: 10.5px;
  color: var(--text-muted);
  overflow: hidden;
}

.ea-origin span {
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.ea-tags {
  display: flex;
  flex-wrap: wrap;
  gap: 4px;
  margin-top: 2px;
}

.ea-tag {
  font-size: 10px;
  padding: 1px 5px;
  border-radius: 4px;
  background: rgba(255, 255, 255, 0.78);
  border: 1px solid rgba(15, 23, 42, 0.12);
  color: var(--text-secondary);
  max-width: 120px;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.ea-tag-more {
  font-weight: 600;
  background: rgba(15, 23, 42, 0.08);
}
.ai-draft-badge {
  position: absolute;
  top: -11px;
  right: 8px;
  z-index: 25;
  font-size: 9.5px;
  font-weight: 700;
  letter-spacing: 0.02em;
  padding: 1.5px 6px;
  border-radius: 999px;
  pointer-events: none;
  box-shadow: 0 1px 4px rgba(15, 23, 42, 0.16);
  white-space: nowrap;
}

.node-corner-cluster {
  position: absolute;
  top: -11px;
  right: -6px;
  z-index: 26;
  display: inline-flex;
  flex-direction: row-reverse;
  align-items: center;
  gap: 4px;
  pointer-events: none;
}

.node-gear {
  /* Inside the shape, over the type icon; zoom keeps size and offset constant on screen */
  position: absolute;
  top: 6px;
  right: 6px;
  z-index: 26;
  display: inline-flex;
  align-items: center;
  justify-content: center;
  width: 44px;
  height: 44px;
  padding: 0;
  border-radius: 999px;
  border: 1px solid var(--border-strong);
  background: var(--bg-surface);
  color: var(--text-secondary);
  box-shadow: 0 2px 6px rgba(15, 23, 42, 0.18);
  cursor: pointer;
  pointer-events: all;
  transition: transform 0.12s ease, color 0.12s ease, border-color 0.12s ease;
}

.node-gear-dot {
  position: absolute;
  top: 1px;
  right: 1px;
  width: 11px;
  height: 11px;
  border-radius: 999px;
  background: var(--accent);
  border: 2px solid var(--bg-surface);
}

/* The menu covers this spot while open; kept in the DOM so focus can return to it */
.node-gear.is-open {
  opacity: 0;
  pointer-events: none;
}

.node-gear:hover,
.node-gear:focus-visible {
  outline: none;
  color: var(--accent);
  border-color: var(--accent);
  transform: rotate(30deg);
}

.node-comment-badge {
  display: inline-flex;
  align-items: center;
  gap: 3px;
  padding: 2px 6px;
  border-radius: 999px;
  border: 1.5px solid #ffffff;
  background: #f59e0b;
  color: #ffffff;
  font-size: 10px;
  font-weight: 700;
  line-height: 1;
  box-shadow: 0 2px 6px rgba(15, 23, 42, 0.22);
  cursor: pointer;
  pointer-events: all;
  transition: transform 0.12s ease, background 0.12s ease;
}

.node-comment-badge:hover {
  background: #d97706;
  transform: scale(1.06);
}

.ai-badge-existing {
  background: #16a34a;
  color: #ffffff;
}

.ai-badge-new {
  background: #7c3aed;
  color: #ffffff;
}

.ea-node-wrap.is-ai-new > .ea-node,
.ea-node-wrap.is-ai-new > .uml-symbol-card {
  outline: 2px dashed rgba(124, 58, 237, 0.65);
  outline-offset: 2px;
}

.ea-node-wrap.is-ai-existing > .ea-node,
.ea-node-wrap.is-ai-existing > .uml-symbol-card {
  outline: 2px dashed rgba(22, 163, 74, 0.65);
  outline-offset: 2px;
}

.ea-node-wrap.is-impact-dimmed {
  opacity: 0.22;
  filter: grayscale(0.4);
  transition: opacity 0.16s ease, filter 0.16s ease;
}

.ea-node-wrap.is-impact-root > .ea-node,
.ea-node-wrap.is-impact-root > .uml-symbol-card {
  outline: 3px solid #991b1b;
  outline-offset: 2px;
  box-shadow: 0 0 0 5px rgba(220, 38, 38, 0.24);
}

.ea-node-wrap.is-impact-hit > .ea-node,
.ea-node-wrap.is-impact-hit > .uml-symbol-card {
  outline: 2.5px solid #ea580c;
  outline-offset: 2px;
  box-shadow: 0 0 0 4px rgba(234, 88, 12, 0.18);
}

.ea-node-wrap.is-impact-critical > .ea-node,
.ea-node-wrap.is-impact-critical > .uml-symbol-card {
  outline: 2.5px solid #dc2626;
  outline-offset: 2px;
  box-shadow: 0 0 0 4px rgba(220, 38, 38, 0.22);
}

.impact-overlay-badge {
  position: absolute;
  top: -12px;
  left: 6px;
  z-index: 27;
  font-size: 9.5px;
  font-weight: 700;
  letter-spacing: 0.01em;
  padding: 2px 7px;
  border-radius: 999px;
  background: #ea580c;
  color: #ffffff;
  border: 1.5px solid #ffffff;
  box-shadow: 0 2px 6px rgba(15, 23, 42, 0.22);
  pointer-events: none;
  white-space: nowrap;
}

.impact-overlay-badge.impact-badge-root {
  background: #991b1b;
}

.impact-overlay-badge.impact-badge-critical {
  background: #dc2626;
}
</style>
