<script setup lang="ts">
import { computed, onBeforeUnmount, ref } from 'vue'
import { useVueFlow } from '@vue-flow/core'
import { Link2 } from 'lucide-vue-next'
import BpmnIcon from '@/components/BpmnIcon.vue'
import { useWorkspaceStore } from '@/stores/workspace'
import { useToastStore } from '@/stores/toast'
import { FREE_SHAPE_SIZE_STEP, nodeSizeStepFor, snapNodeSize } from '@/utils/nodeSizing'
import {
  ELEMENT_TYPE_META,
  getElementPalette,
  isBpmnResizableType,
  type BpmnEventDefinition,
  type ModelElementDto,
  type ViewNodeDto,
} from '@/types/models'

const props = defineProps<{
  element: ModelElementDto
  viewNode: ViewNodeDto | undefined
  selected: boolean
  isDropTarget?: boolean
}>()

const workspace = useWorkspaceStore()
const toast = useToastStore()
const { viewport } = useVueFlow()

const meta = computed(() => ELEMENT_TYPE_META[props.element.elementType])
const shape = computed(() => meta.value.bpmnShape ?? 'task')
const palette = computed(() => getElementPalette(props.element.elementType))
const hasCrossLinks = computed(() => workspace.hasCrossNotationLinks(props.element.id))
const originPath = computed(() => workspace.getPackagePathLabel(props.element.packageId))

const isResizable = computed(() => isBpmnResizableType(props.element.elementType))
const isExpanded = computed(() => props.element.bpmnIsExpanded !== false)
const isInterrupting = computed(() => props.element.bpmnIsInterrupting !== false)
const eventDef = computed<BpmnEventDefinition>(
  () => props.element.bpmnEventDefinition ?? 'None',
)
const isThrowEvent = computed(
  () =>
    props.element.elementType === 'BPMN_IntermediateThrowEvent' ||
    props.element.elementType === 'BPMN_EndEvent',
)
const isDoubleRingEvent = computed(
  () =>
    props.element.elementType === 'BPMN_IntermediateCatchEvent' ||
    props.element.elementType === 'BPMN_IntermediateThrowEvent' ||
    props.element.elementType === 'BPMN_BoundaryEvent',
)
const isTaskWithCornerIcon = computed(
  () =>
    shape.value === 'task' &&
    props.element.elementType !== 'BPMN_Task',
)
const isSubProcessShape = computed(
  () =>
    shape.value === 'subprocess' ||
    shape.value === 'event-subprocess' ||
    shape.value === 'transaction',
)
const isContainerVisual = computed(
  () =>
    (shape.value === 'pool' && isExpanded.value) ||
    shape.value === 'lane' ||
    (isSubProcessShape.value && isExpanded.value) ||
    shape.value === 'group',
)

// Live resize draft state
const draftWidth = ref<number | null>(null)
const draftHeight = ref<number | null>(null)
let resizeCleanup: (() => void) | null = null

const effectiveWidth = computed(
  () => draftWidth.value ?? props.viewNode?.width ?? meta.value.defaultWidth,
)
const effectiveHeight = computed(
  () => draftHeight.value ?? props.viewNode?.height ?? meta.value.defaultHeight,
)

function getMinDimensions(): { minW: number; minH: number } {
  switch (shape.value) {
    case 'pool':
      return isExpanded.value ? { minW: 320, minH: 110 } : { minW: 240, minH: 56 }
    case 'lane':
      return { minW: 280, minH: 90 }
    case 'subprocess':
    case 'event-subprocess':
    case 'transaction':
      return isExpanded.value ? { minW: 200, minH: 120 } : { minW: 130, minH: 64 }
    case 'group':
      return { minW: 140, minH: 90 }
    case 'annotation':
      return { minW: 110, minH: 48 }
    default:
      return { minW: 120, minH: 58 }
  }
}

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
  if (event.button !== 0 || !props.viewNode) return
  event.stopPropagation()
  event.preventDefault()

  cleanupResize()

  const vn = props.viewNode
  const startClientX = event.clientX
  const startClientY = event.clientY
  const startW = vn.width || meta.value.defaultWidth
  const startH = vn.height || meta.value.defaultHeight
  const zoom = viewport.value.zoom || 1
  const { minW, minH } = getMinDimensions()
  const step = nodeSizeStepFor(props.element.elementType)
  const freeStep = step === FREE_SHAPE_SIZE_STEP

  workspace.startDraggingNode(vn.id)
  // Free block shapes also normalise the axis that is not being dragged (see nodeSizing.ts).
  draftWidth.value = freeStep ? snapNodeSize(startW, minW, step) : startW
  draftHeight.value = freeStep ? snapNodeSize(startH, minH, step) : startH

  const onMove = (e: PointerEvent) => {
    const dx = (e.clientX - startClientX) / zoom
    const dy = (e.clientY - startClientY) / zoom
    if (direction === 'e' || direction === 'se') {
      draftWidth.value = snapNodeSize(startW + dx, minW, step)
    }
    if (direction === 's' || direction === 'se') {
      draftHeight.value = snapNodeSize(startH + dy, minH, step)
    }
  }

  const onUp = async () => {
    cleanupResize()
    const finalW = draftWidth.value ?? startW
    const finalH = draftHeight.value ?? startH
    draftWidth.value = null
    draftHeight.value = null
    if (finalW !== startW || finalH !== startH) {
      try {
        await workspace.commitNodePosition(vn.viewId, vn.id, vn.x, vn.y, finalW, finalH)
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

const sizeStyle = computed(() => ({
  width: `${effectiveWidth.value}px`,
  height: `${effectiveHeight.value}px`,
  '--bpmn-bg': palette.value.bg,
  '--bpmn-header': palette.value.header,
  '--bpmn-border': palette.value.border,
  '--bpmn-text': palette.value.text,
}))
</script>

<template>
  <div
    class="bpmn-shape-root"
    :class="{
      'is-selected': selected,
      'is-drop-target': isDropTarget,
      'is-container': isContainerVisual,
    }"
    :style="sizeStyle"
    :title="`${meta.label}${originPath ? ' · ' + originPath : ''}`"
  >
    <!-- ================================================================
         1. BPMN EVENTS (Start, Intermediate Catch/Throw, Boundary, End)
         ================================================================ -->
    <template
      v-if="
        shape === 'event-start' ||
        shape === 'event-intermediate-catch' ||
        shape === 'event-intermediate-throw' ||
        shape === 'event-boundary' ||
        shape === 'event-end'
      "
    >
      <div class="bpmn-symbol-host">
        <span v-if="hasCrossLinks" class="bpmn-cross-dot" title="Verknüpft mit ArchiMate / UML">
          <Link2 :size="9" />
        </span>
        <svg
          :width="effectiveWidth"
          :height="effectiveHeight"
          viewBox="0 0 44 44"
          class="bpmn-event-svg"
          aria-hidden="true"
        >
          <circle
            cx="22"
            cy="22"
            r="19.5"
            :fill="palette.bg"
            :stroke="palette.border"
            :stroke-width="shape === 'event-end' ? 3.6 : 1.9"
            :stroke-dasharray="!isInterrupting ? '4.5 2.5' : undefined"
          />
          <circle
            v-if="isDoubleRingEvent"
            cx="22"
            cy="22"
            r="16.2"
            fill="none"
            :stroke="palette.border"
            stroke-width="1.5"
            :stroke-dasharray="!isInterrupting ? '4.5 2.5' : undefined"
          />
        </svg>
        <span v-if="eventDef !== 'None'" class="bpmn-event-inner-icon" :style="{ color: palette.border }">
          <BpmnIcon
            :event-definition="eventDef"
            :filled="isThrowEvent"
            :size="shape === 'event-boundary' ? 18 : 20"
          />
        </span>
        <div v-if="element.title" class="bpmn-external-label">
          <span class="bpmn-external-label-pill">{{ element.title }}</span>
        </div>
      </div>
    </template>

    <!-- ================================================================
         2. BPMN GATEWAYS (Exclusive, Parallel, Inclusive, EventBased, Complex)
         ================================================================ -->
    <template v-else-if="shape === 'gateway'">
      <div class="bpmn-symbol-host">
        <span v-if="hasCrossLinks" class="bpmn-cross-dot" title="Verknüpft mit ArchiMate / UML">
          <Link2 :size="9" />
        </span>
        <svg
          :width="effectiveWidth"
          :height="effectiveHeight"
          viewBox="0 0 54 54"
          class="bpmn-gateway-svg"
          aria-hidden="true"
        >
          <polygon
            points="27,2.5 51.5,27 27,51.5 2.5,27"
            :fill="palette.bg"
            :stroke="palette.border"
            stroke-width="2.1"
            stroke-linejoin="round"
          />
          <!-- Exclusive X -->
          <template v-if="element.elementType === 'BPMN_ExclusiveGateway'">
            <line x1="19" y1="19" x2="35" y2="35" :stroke="palette.text" stroke-width="2.8" stroke-linecap="round" />
            <line x1="35" y1="19" x2="19" y2="35" :stroke="palette.text" stroke-width="2.8" stroke-linecap="round" />
          </template>
          <!-- Parallel + -->
          <template v-else-if="element.elementType === 'BPMN_ParallelGateway'">
            <line x1="27" y1="15.5" x2="27" y2="38.5" :stroke="palette.text" stroke-width="3" stroke-linecap="round" />
            <line x1="15.5" y1="27" x2="38.5" y2="27" :stroke="palette.text" stroke-width="3" stroke-linecap="round" />
          </template>
          <!-- Inclusive O -->
          <template v-else-if="element.elementType === 'BPMN_InclusiveGateway'">
            <circle cx="27" cy="27" r="9.2" fill="none" :stroke="palette.text" stroke-width="2.8" />
          </template>
          <!-- Event-Based (Double circle + Pentagon) -->
          <template v-else-if="element.elementType === 'BPMN_EventBasedGateway'">
            <circle cx="27" cy="27" r="11.5" fill="none" :stroke="palette.text" stroke-width="1.5" />
            <circle cx="27" cy="27" r="9" fill="none" :stroke="palette.text" stroke-width="1.4" />
            <polygon
              points="27,20.5 33,24.8 30.8,31.8 23.2,31.8 21,24.8"
              fill="none"
              :stroke="palette.text"
              stroke-width="1.5"
              stroke-linejoin="round"
            />
          </template>
          <!-- Complex * -->
          <template v-else-if="element.elementType === 'BPMN_ComplexGateway'">
            <line x1="27" y1="16" x2="27" y2="38" :stroke="palette.text" stroke-width="2.3" stroke-linecap="round" />
            <line x1="16" y1="27" x2="38" y2="27" :stroke="palette.text" stroke-width="2.3" stroke-linecap="round" />
            <line x1="19.2" y1="19.2" x2="34.8" y2="34.8" :stroke="palette.text" stroke-width="2.3" stroke-linecap="round" />
            <line x1="34.8" y1="19.2" x2="19.2" y2="34.8" :stroke="palette.text" stroke-width="2.3" stroke-linecap="round" />
          </template>
        </svg>
        <div v-if="element.title" class="bpmn-external-label">
          <span class="bpmn-external-label-pill">{{ element.title }}</span>
        </div>
      </div>
    </template>

    <!-- ================================================================
         3. BPMN POOL (White-Box Container or Black-Box Collapsed)
         ================================================================ -->
    <template v-else-if="shape === 'pool'">
      <div
        class="bpmn-pool"
        :class="{ 'is-blackbox': !isExpanded, 'is-selected': selected, 'is-drop-target': isDropTarget }"
      >
        <template v-if="isExpanded">
          <div class="bpmn-swimlane-header">
            <span class="bpmn-vertical-title">{{ element.title }}</span>
          </div>
          <div class="bpmn-swimlane-body">
            <span v-if="hasCrossLinks" class="bpmn-corner-cross" title="Verknüpft mit ArchiMate / UML">
              <Link2 :size="10" /> Link
            </span>
          </div>
        </template>
        <template v-else>
          <div class="bpmn-blackbox-inner">
            <span class="bpmn-blackbox-title">{{ element.title }}</span>
            <span v-if="hasCrossLinks" class="bpmn-corner-cross" title="Verknüpft mit ArchiMate / UML">
              <Link2 :size="10" /> Link
            </span>
          </div>
        </template>
      </div>
    </template>

    <!-- ================================================================
         4. BPMN LANE
         ================================================================ -->
    <template v-else-if="shape === 'lane'">
      <div
        class="bpmn-lane"
        :class="{ 'is-selected': selected, 'is-drop-target': isDropTarget }"
      >
        <div class="bpmn-lane-header">
          <span class="bpmn-vertical-title">{{ element.title }}</span>
        </div>
        <div class="bpmn-swimlane-body">
          <span v-if="hasCrossLinks" class="bpmn-corner-cross" title="Verknüpft mit ArchiMate / UML">
            <Link2 :size="10" /> Link
          </span>
        </div>
      </div>
    </template>

    <!-- ================================================================
         5. BPMN ACTIVITIES (Tasks, CallActivity, SubProcess, EventSubProcess, Transaction)
         ================================================================ -->
    <template
      v-else-if="
        shape === 'task' ||
        shape === 'call-activity' ||
        isSubProcessShape
      "
    >
      <div
        class="bpmn-activity"
        :class="{
          'is-call-activity': shape === 'call-activity',
          'is-event-subprocess': shape === 'event-subprocess',
          'is-transaction': shape === 'transaction',
          'is-subprocess-expanded': isSubProcessShape && isExpanded,
          'is-selected': selected,
          'is-drop-target': isDropTarget,
        }"
      >
        <!-- Corner Task Icon (top-left) -->
        <span v-if="isTaskWithCornerIcon" class="bpmn-task-icon" :style="{ color: palette.text }">
          <BpmnIcon :type="element.elementType" :size="16" />
        </span>

        <!-- Cross-Notation Badge (top-right) -->
        <span v-if="hasCrossLinks" class="bpmn-corner-cross" title="Verknüpft mit ArchiMate / UML">
          <Link2 :size="10" /> Link
        </span>

        <!-- Title (top-aligned for expanded SubProcess, centered for Tasks/Collapsed) -->
        <div
          class="bpmn-activity-title-wrap"
          :class="{ 'is-top': isSubProcessShape && isExpanded }"
        >
          <span class="bpmn-activity-title">{{ element.title }}</span>
          <span v-if="element.alias" class="bpmn-alias">{{ element.alias }}</span>
        </div>

        <!-- Bottom Center Activity Markers -->
        <div
          v-if="
            (element.bpmnLoopCharacteristic && element.bpmnLoopCharacteristic !== 'None') ||
            element.bpmnIsForCompensation ||
            element.bpmnIsAdHoc ||
            (isSubProcessShape && !isExpanded)
          "
          class="bpmn-activity-markers"
          :style="{ color: palette.text }"
        >
          <BpmnIcon
            v-if="element.bpmnLoopCharacteristic && element.bpmnLoopCharacteristic !== 'None'"
            :loop-characteristic="element.bpmnLoopCharacteristic"
            :size="14"
          />
          <BpmnIcon v-if="element.bpmnIsForCompensation" marker="compensation" :size="14" />
          <BpmnIcon v-if="element.bpmnIsAdHoc" marker="ad-hoc" :size="14" />
          <BpmnIcon v-if="isSubProcessShape && !isExpanded" marker="collapsed" :size="14" />
        </div>
      </div>
    </template>

    <!-- ================================================================
         6. BPMN DATA OBJECT / DATA INPUT / DATA OUTPUT
         ================================================================ -->
    <template v-else-if="shape === 'data-object'">
      <div class="bpmn-symbol-host">
        <span v-if="hasCrossLinks" class="bpmn-cross-dot" title="Verknüpft mit ArchiMate / UML">
          <Link2 :size="9" />
        </span>
        <svg :width="effectiveWidth" :height="effectiveHeight" viewBox="0 0 48 60" aria-hidden="true">
          <path
            d="M5 3H32L43 14V57H5Z"
            :fill="palette.bg"
            :stroke="palette.border"
            stroke-width="1.9"
            stroke-linejoin="round"
          />
          <polyline
            points="32,3 32,14 43,14"
            fill="#ffffff"
            :stroke="palette.border"
            stroke-width="1.8"
            stroke-linejoin="round"
          />
          <!-- Data Input / Output Arrow -->
          <polygon
            v-if="element.elementType === 'BPMN_DataInput' || element.elementType === 'BPMN_DataOutput'"
            points="10,12 20,12 20,8 27,15 20,22 20,18 10,18"
            :fill="element.elementType === 'BPMN_DataOutput' ? palette.border : '#ffffff'"
            :stroke="palette.border"
            stroke-width="1.5"
            stroke-linejoin="round"
          />
          <!-- Collection marker (|||) -->
          <template v-if="element.bpmnIsCollection">
            <line x1="19" y1="43" x2="19" y2="53" :stroke="palette.text" stroke-width="2" />
            <line x1="24" y1="43" x2="24" y2="53" :stroke="palette.text" stroke-width="2" />
            <line x1="29" y1="43" x2="29" y2="53" :stroke="palette.text" stroke-width="2" />
          </template>
        </svg>
        <div class="bpmn-external-label">
          <span class="bpmn-external-label-pill">
            {{ element.title }}
            <span v-if="element.bpmnDataState" class="bpmn-data-state">[{{ element.bpmnDataState }}]</span>
          </span>
        </div>
      </div>
    </template>

    <!-- ================================================================
         7. BPMN DATA STORE (Database Cylinder)
         ================================================================ -->
    <template v-else-if="shape === 'data-store'">
      <div class="bpmn-symbol-host">
        <span v-if="hasCrossLinks" class="bpmn-cross-dot" title="Verknüpft mit ArchiMate / UML">
          <Link2 :size="9" />
        </span>
        <svg :width="effectiveWidth" :height="effectiveHeight" viewBox="0 0 56 56" aria-hidden="true">
          <path
            d="M6 12V44C6 48.5 15.8 52 28 52C40.2 52 50 48.5 50 44V12Z"
            :fill="palette.bg"
            :stroke="palette.border"
            stroke-width="1.9"
          />
          <ellipse cx="28" cy="12" rx="22" ry="7.2" :fill="palette.header" :stroke="palette.border" stroke-width="1.9" />
          <path d="M6 18.5C6 22.5 15.8 25.5 28 25.5C40.2 25.5 50 22.5 50 18.5" fill="none" :stroke="palette.border" stroke-width="1.5" />
          <path d="M6 24.5C6 28.5 15.8 31.5 28 31.5C40.2 31.5 50 28.5 50 24.5" fill="none" :stroke="palette.border" stroke-width="1.3" />
        </svg>
        <div class="bpmn-external-label">
          <span class="bpmn-external-label-pill">
            {{ element.title }}
            <span v-if="element.bpmnDataState" class="bpmn-data-state">[{{ element.bpmnDataState }}]</span>
          </span>
        </div>
      </div>
    </template>

    <!-- ================================================================
         8. BPMN TEXT ANNOTATION (Open Left Bracket)
         ================================================================ -->
    <template v-else-if="shape === 'annotation'">
      <div class="bpmn-annotation" :class="{ 'is-selected': selected }">
        <span class="bpmn-annotation-text">{{ element.title }}</span>
      </div>
    </template>

    <!-- ================================================================
         9. BPMN GROUP (Dash-Dot Container Frame)
         ================================================================ -->
    <template v-else-if="shape === 'group'">
      <div
        class="bpmn-group"
        :class="{ 'is-selected': selected, 'is-drop-target': isDropTarget }"
      >
        <div class="bpmn-group-label">{{ element.title }}</div>
      </div>
    </template>

    <!-- Interactive Resize Handles (visible when selected on resizable BPMN nodes) -->
    <template v-if="selected && isResizable">
      <div
        class="bpmn-resize-handle handle-e nodrag nopan"
        title="Breite anpassen"
        @pointerdown="startResize($event, 'e')"
      />
      <div
        class="bpmn-resize-handle handle-s nodrag nopan"
        title="Höhe anpassen"
        @pointerdown="startResize($event, 's')"
      />
      <div
        class="bpmn-resize-handle handle-se nodrag nopan"
        title="Grösse anpassen"
        @pointerdown="startResize($event, 'se')"
      />
    </template>
  </div>
</template>

<style scoped>
.bpmn-shape-root {
  position: relative;
  box-sizing: border-box;
  font-family: var(--font-sans);
  user-select: none;
}

.bpmn-symbol-host {
  position: relative;
  width: 100%;
  height: 100%;
  display: flex;
  align-items: center;
  justify-content: center;
}

.bpmn-event-svg,
.bpmn-gateway-svg {
  display: block;
  overflow: visible;
  filter: drop-shadow(0 1px 3px rgba(15, 23, 42, 0.1));
}

.bpmn-shape-root.is-selected .bpmn-event-svg,
.bpmn-shape-root.is-selected .bpmn-gateway-svg {
  filter: drop-shadow(0 0 4px color-mix(in srgb, var(--bpmn-border) 55%, transparent));
}

.bpmn-event-inner-icon {
  position: absolute;
  inset: 0;
  display: flex;
  align-items: center;
  justify-content: center;
  pointer-events: none;
}

.bpmn-external-label {
  position: absolute;
  top: calc(100% + 5px);
  left: 50%;
  transform: translateX(-50%);
  width: 180px;
  display: flex;
  justify-content: center;
  pointer-events: none;
}

.bpmn-external-label-pill {
  display: inline-block;
  max-width: 100%;
  text-align: center;
  font-size: 11px;
  font-weight: 600;
  line-height: 1.25;
  color: var(--text-primary);
  background: rgba(255, 255, 255, 0.9);
  padding: 1px 6px;
  border-radius: 4px;
  word-break: normal;
  overflow-wrap: break-word;
}

.bpmn-data-state {
  display: block;
  font-size: 10px;
  font-weight: 500;
  color: var(--text-secondary);
}

.bpmn-cross-dot {
  position: absolute;
  top: -5px;
  right: -5px;
  width: 16px;
  height: 16px;
  border-radius: 999px;
  background: var(--purple);
  color: #ffffff;
  display: inline-flex;
  align-items: center;
  justify-content: center;
  z-index: 3;
  box-shadow: 0 1px 3px rgba(15, 23, 42, 0.25);
}

.bpmn-corner-cross {
  position: absolute;
  top: 5px;
  right: 6px;
  display: inline-flex;
  align-items: center;
  gap: 3px;
  padding: 1px 5px;
  border-radius: 999px;
  background: var(--purple);
  color: #ffffff;
  font-size: 9px;
  font-weight: 700;
  z-index: 2;
}

/* Activities */
.bpmn-activity {
  position: relative;
  width: 100%;
  height: 100%;
  box-sizing: border-box;
  border-radius: 10px;
  background: linear-gradient(180deg, #ffffff 0%, var(--bpmn-bg) 100%);
  border: 1.8px solid var(--bpmn-border);
  box-shadow: 0 2px 6px rgba(15, 23, 42, 0.08);
  display: flex;
  flex-direction: column;
  justify-content: center;
  align-items: center;
  padding: 10px 12px;
  transition: box-shadow 0.14s ease, border-color 0.14s ease;
}

.bpmn-activity.is-call-activity {
  border-width: 3.4px;
}

.bpmn-activity.is-event-subprocess {
  border-style: dotted;
  border-width: 2.2px;
}

.bpmn-activity.is-transaction {
  border-width: 1.8px;
  box-shadow:
    inset 0 0 0 3px #ffffff,
    inset 0 0 0 4.6px var(--bpmn-border),
    0 2px 6px rgba(15, 23, 42, 0.08);
}

.bpmn-activity.is-subprocess-expanded {
  background: rgba(240, 249, 255, 0.62);
  justify-content: flex-start;
  align-items: stretch;
  padding: 0;
}

.bpmn-activity.is-selected {
  box-shadow:
    0 0 0 3px color-mix(in srgb, var(--bpmn-border) 35%, transparent),
    0 6px 14px rgba(15, 23, 42, 0.12);
}

.bpmn-activity.is-drop-target {
  border-color: var(--accent);
  box-shadow: 0 0 0 3px rgba(39, 100, 134, 0.28);
  background: rgba(216, 233, 243, 0.72);
}

.bpmn-task-icon {
  position: absolute;
  top: 6px;
  left: 7px;
  display: inline-flex;
  align-items: center;
  justify-content: center;
}

.bpmn-activity-title-wrap {
  display: flex;
  flex-direction: column;
  align-items: center;
  text-align: center;
  gap: 2px;
  padding: 4px 6px;
  max-width: 100%;
}

.bpmn-activity-title-wrap.is-top {
  flex-direction: row;
  justify-content: flex-start;
  text-align: left;
  padding: 6px 10px;
  border-bottom: 1px solid color-mix(in srgb, var(--bpmn-border) 28%, transparent);
  background: color-mix(in srgb, var(--bpmn-header) 55%, transparent);
  border-radius: 8px 8px 0 0;
}

.bpmn-activity-title {
  font-size: 12.5px;
  font-weight: 700;
  color: var(--text-primary);
  line-height: 1.25;
  word-break: break-word;
}

.bpmn-alias {
  font-family: var(--font-mono);
  font-size: 9.5px;
  font-weight: 600;
  padding: 1px 4px;
  border-radius: 3px;
  background: rgba(15, 23, 42, 0.08);
  color: var(--text-secondary);
}

.bpmn-activity-markers {
  position: absolute;
  bottom: 4px;
  left: 50%;
  transform: translateX(-50%);
  display: inline-flex;
  align-items: center;
  gap: 4px;
}

/* Pools & Lanes */
.bpmn-pool {
  width: 100%;
  height: 100%;
  box-sizing: border-box;
  display: flex;
  border: 2px solid #334155;
  border-radius: 4px;
  background: rgba(255, 255, 255, 0.78);
  box-shadow: 0 2px 8px rgba(15, 23, 42, 0.06);
  overflow: hidden;
}

.bpmn-pool.is-blackbox {
  background: linear-gradient(180deg, #f8fafc 0%, #e2e8f0 100%);
  align-items: center;
  justify-content: center;
}

.bpmn-blackbox-inner {
  position: relative;
  width: 100%;
  height: 100%;
  display: flex;
  align-items: center;
  justify-content: center;
  padding: 8px 16px;
}

.bpmn-blackbox-title {
  font-size: 14px;
  font-weight: 700;
  color: #0f172a;
}

.bpmn-swimlane-header {
  width: 36px;
  flex-shrink: 0;
  background: #e2e8f0;
  border-right: 1.8px solid #334155;
  display: flex;
  align-items: center;
  justify-content: center;
  padding: 8px 2px;
}

.bpmn-lane {
  width: 100%;
  height: 100%;
  box-sizing: border-box;
  display: flex;
  border: 1.4px solid #64748b;
  background: rgba(248, 250, 252, 0.55);
  overflow: hidden;
}

.bpmn-lane-header {
  width: 30px;
  flex-shrink: 0;
  background: rgba(226, 232, 240, 0.68);
  border-right: 1.2px solid #94a3b8;
  display: flex;
  align-items: center;
  justify-content: center;
  padding: 6px 2px;
}

.bpmn-vertical-title {
  writing-mode: vertical-rl;
  transform: rotate(180deg);
  font-size: 12px;
  font-weight: 700;
  color: #1e293b;
  text-align: center;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
  max-height: 100%;
}

.bpmn-swimlane-body {
  position: relative;
  flex: 1;
  min-width: 0;
}

.bpmn-pool.is-selected,
.bpmn-lane.is-selected {
  box-shadow: 0 0 0 3px rgba(37, 99, 235, 0.28);
}

.bpmn-pool.is-drop-target,
.bpmn-lane.is-drop-target {
  border-color: var(--accent);
  background: rgba(216, 233, 243, 0.55);
  box-shadow: 0 0 0 3px rgba(39, 100, 134, 0.28);
}

/* Text Annotation */
.bpmn-annotation {
  width: 100%;
  height: 100%;
  box-sizing: border-box;
  position: relative;
  padding: 8px 10px 8px 14px;
  background: rgba(255, 255, 255, 0.85);
  border-left: 2.2px solid #475569;
  display: flex;
  align-items: center;
}

.bpmn-annotation::before,
.bpmn-annotation::after {
  content: '';
  position: absolute;
  left: 0;
  width: 16px;
  height: 2px;
  background: #475569;
}

.bpmn-annotation::before {
  top: 0;
}

.bpmn-annotation::after {
  bottom: 0;
}

.bpmn-annotation.is-selected {
  box-shadow: 0 0 0 2px rgba(71, 85, 105, 0.28);
}

.bpmn-annotation-text {
  font-size: 11.5px;
  color: var(--text-primary);
  line-height: 1.35;
  word-break: break-word;
}

/* Group */
.bpmn-group {
  width: 100%;
  height: 100%;
  box-sizing: border-box;
  border-radius: 12px;
  border: 2px dashed #64748b;
  background: rgba(248, 250, 252, 0.28);
  position: relative;
}

.bpmn-group.is-selected {
  box-shadow: 0 0 0 3px rgba(100, 116, 139, 0.25);
}

.bpmn-group.is-drop-target {
  border-color: var(--accent);
  background: rgba(216, 233, 243, 0.35);
}

.bpmn-group-label {
  display: inline-block;
  margin: 5px 10px;
  padding: 1px 7px;
  border-radius: 4px;
  background: rgba(255, 255, 255, 0.9);
  font-size: 11px;
  font-weight: 700;
  color: #334155;
}

/* Resize Handles */
.bpmn-resize-handle {
  position: absolute;
  z-index: 25;
  background: #ffffff;
  border: 1.8px solid var(--accent);
  border-radius: 2px;
}

.bpmn-resize-handle.handle-se {
  right: -5px;
  bottom: -5px;
  width: 10px;
  height: 10px;
  cursor: nwse-resize;
}

.bpmn-resize-handle.handle-e {
  right: -4px;
  top: 50%;
  transform: translateY(-50%);
  width: 8px;
  height: 22px;
  cursor: ew-resize;
}

.bpmn-resize-handle.handle-s {
  bottom: -4px;
  left: 50%;
  transform: translateX(-50%);
  width: 22px;
  height: 8px;
  cursor: ns-resize;
}
</style>
